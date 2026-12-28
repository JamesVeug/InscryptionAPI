using System.Diagnostics;
using System.Reflection;
using BepInEx;
using HarmonyLib;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Code = Mono.Cecil.Cil.Code;

namespace InscryptionAPI.Helpers;

/// <summary>
/// Puts the file and line in the stack traces of exceptions, for every mod that has its .pdb next to its .dll.
/// The game's Mono does not read those files, but it does know which instruction each frame is at, so the line is looked up here.
/// The game's own code gets lines too when a .pdb for it is in the plugins folder, made from the .dll in the game's folder:
/// Assembly-CSharp.pdb is for Steam on Windows, Assembly-CSharp.GamePass.pdb for Game Pass.
/// </summary>
internal static class LineNumbers
{
    // These and Codes are set in Enable. Set here, an error would be thrown before the try in Enable, and the API would not start.
    // Not GetMethod(): Harmony makes that return the original of a patched method, whose lines do not fit the patched instructions
    private static AccessTools.FieldRef<StackFrame, MethodBase> Method;
    private static AccessTools.FieldRef<StackFrame, string> FileName;
    private static AccessTools.FieldRef<StackFrame, int> Line;
    private static AccessTools.FieldRef<StackFrame, int> Column;

    // By the path of the .pdb. Null for one that is not there or does not fit. Exceptions can be written on any thread, so it is locked
    private static readonly Dictionary<string, ModuleDefinition> Modules = new Dictionary<string, ModuleDefinition>();

    // A .dll of the game with the .pdb in the plugins folder that fits it, by its name. Null for one without
    private static readonly Dictionary<string, ModuleDefinition> GameModules = new Dictionary<string, ModuleDefinition>();

    // The first part of their names
    private static readonly HashSet<string> Throwing = new HashSet<string>
    {
        "ldfld", "ldflda", "stfld", "ldlen", "ldelem", "ldelema", "stelem", "newarr", "ldobj", "stobj", "ldind", "stind", "castclass", "unbox", "div", "rem", "throw", "rethrow"
    };

    private static Dictionary<short, OpCode> Codes;

    public static void Enable(Harmony harmony)
    {
        try
        {
            Method = AccessTools.FieldRefAccess<StackFrame, MethodBase>("methodBase");
            FileName = AccessTools.FieldRefAccess<StackFrame, string>("fileName");
            Line = AccessTools.FieldRefAccess<StackFrame, int>("lineNumber");
            Column = AccessTools.FieldRefAccess<StackFrame, int>("columnNumber");
            Codes = typeof(OpCodes).GetFields().Select(a => (OpCode)a.GetValue(null)).ToDictionary(a => a.Value);

            harmony.Patch(AccessTools.Method(typeof(StackTrace), "AddFrames"), prefix: new HarmonyMethod(typeof(LineNumbers), nameof(AddLines)));
        }
        catch (Exception e)
        {
            InscryptionAPIPlugin.Logger.LogWarning($"Exceptions will have no line numbers: {e.Message}");
        }
    }

    private static void AddLines(StackFrame[] ___frames)
    {
        for (int i = 0; i < (___frames?.Length ?? 0); i++)
        {
            StackFrame frame = ___frames[i];
            try
            {
                SequencePoint point = frame.GetFileName() == null ? FindLine(Method(frame), frame.GetILOffset(), i == 0 ? null : ___frames[i - 1]) : null;
                if (point != null)
                {
                    FileName(frame) = point.Document.Url;
                    Line(frame) = point.StartLine;
                    Column(frame) = point.StartColumn;
                }
            }
            catch (Exception)
            {
                // Methods made at runtime have no file. The frame stays as it was: this must never hide the exception that is being written
            }
        }
    }

    // called: the frame that this one called. Null for the one that the exception was thrown in
    private static SequencePoint FindLine(MethodBase method, int offset, StackFrame called)
    {
        if (method == null || offset < 0)
        {
            return null;
        }

        lock (Modules)
        {
            string dll = method.Module.FullyQualifiedName;
            MethodDefinition definition = GetModule(dll, Path.ChangeExtension(dll, ".pdb"), false)?.LookupToken(method.MetadataToken) as MethodDefinition;
            bool isGame = definition == null;
            if (isGame)
            {
                definition = FindInGame(method, ref offset);
            }

            Instruction instruction = definition == null ? null : FindInstruction(definition, offset, called);
            if (instruction == null)
            {
                return null;
            }

            // A compiler hides only what it added itself. The decompiler that made the game's lines also hides code that it could not place, so there no line is known
            SequencePoint point = definition.DebugInformation.SequencePoints.LastOrDefault(a => a.Offset <= instruction.Offset && (isGame || !a.IsHidden));
            return point == null || point.IsHidden ? null : point;
        }
    }

    /// <summary>
    /// The offset is only that of the last statement the runtime kept track of. The instruction is the first one from there that can be the one
    /// </summary>
    private static Instruction FindInstruction(MethodDefinition method, int offset, StackFrame called)
    {
        List<Instruction> rest = method.Body.Instructions.Where(a => a.Offset >= offset).ToList();
        if (called == null)
        {
            return rest.FirstOrDefault(a => IsCall(a) || CanThrow(a, method));
        }

        // A List<T> throws through this from code that was inlined and moved to the end of the method, so the offset says nothing
        MethodBase target = Method(called);
        if (target?.DeclaringType?.Name == "ThrowHelper")
        {
            return null;
        }

        return rest.FirstOrDefault(a => IsCall(a) && (a.Operand as MethodReference)?.Name == target?.Name) ?? rest.FirstOrDefault(IsCall);
    }

    private static bool IsCall(Instruction instruction)
    {
        // Not that of a new delegate, which every lambda has and which never fails
        return instruction.OpCode.FlowControl == FlowControl.Call && instruction.Previous?.OpCode.Code != Code.Ldftn;
    }

    private static bool CanThrow(Instruction instruction, MethodDefinition method)
    {
        // A field of "this" is always there
        bool ofThis = method.HasThis && instruction.Previous?.OpCode.Code == Code.Ldarg_0 && instruction.OpCode.Code != Code.Stfld;
        return !ofThis && (Throwing.Contains(instruction.OpCode.Name.Split('.')[0]) || instruction.OpCode.Name.Contains(".ovf"));
    }

    /// <summary>
    /// The method in the game's .dll as it is on disk, which is what its .pdb is made from. The one that runs was patched on boot (MonoMod) and loaded
    /// from memory: its tokens are others, and some offsets. So it is found by name, and only counts when its instructions are still the same.
    /// </summary>
    private static MethodDefinition FindInGame(MethodBase method, ref int offset)
    {
        string name = method.Module.ScopeName;
        if (!GameModules.TryGetValue(name, out ModuleDefinition module))
        {
            // There is one for each version of the game. Only the one made from this .dll is accepted
            string dll = Path.Combine(Paths.ManagedPath, name);
            string[] pdbs = !File.Exists(dll) ? new string[0] : new[] { ".pdb", ".GamePass.pdb" }
                .SelectMany(a => Directory.GetFiles(Paths.PluginPath, Path.ChangeExtension(name, a), SearchOption.AllDirectories)).ToArray();
            module = pdbs.Select(a => GetModule(dll, a, true)).FirstOrDefault(a => a != null);
            GameModules[name] = module;
            if (module == null && pdbs.Length > 0)
            {
                // Not a warning: the API brings these files for everyone, and each only fits one version of the game
                InscryptionAPIPlugin.Logger.LogInfo($"The game's own code has no line numbers here: {Path.ChangeExtension(name, ".pdb")} was made for another version of the game");
            }
        }

        if (module == null)
        {
            return null;
        }

        // Without the types that a generic one was made with
        MethodBase running = method.Module.ResolveMethod(method.MetadataToken);
        string[] parameters = running.GetParameters().Select(a => a.ParameterType.Name).ToArray();
        byte[] il = running.GetMethodBody().GetILAsByteArray();

        MethodDefinition found = null;
        int foundOffset = -1;
        foreach (MethodDefinition candidate in module.GetType(running.DeclaringType.FullName.Replace('+', '/')).Methods)
        {
            if (candidate.HasBody && candidate.Name == running.Name && candidate.Parameters.Select(a => a.ParameterType.Name).SequenceEqual(parameters))
            {
                int candidateOffset = FindOffset(il, offset, candidate);
                if (candidateOffset >= 0)
                {
                    if (found != null)
                    {
                        return null;
                    }

                    found = candidate;
                    foundOffset = candidateOffset;
                }
            }
        }

        offset = foundOffset;
        return found;
    }

    /// <summary>
    /// Where the instruction at this offset is in the original. -1 if the two do not have the same instructions
    /// </summary>
    private static int FindOffset(byte[] il, int offset, MethodDefinition original)
    {
        int position = 0;
        int found = -1;
        foreach (Instruction instruction in original.Body.Instructions)
        {
            if (position >= il.Length)
            {
                return -1;
            }

            if (position <= offset)
            {
                found = instruction.Offset;
            }

            OpCode code = Codes[(short)(il[position] == 0xfe ? 0xfe00 | il[position + 1] : il[position])];
            if (WithoutForm(code) != WithoutForm(instruction.OpCode))
            {
                return -1;
            }

            position += code.Size;
            switch (code.OperandType)
            {
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineArg:
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    position += 1;
                    break;
                case OperandType.InlineArg:
                case OperandType.InlineVar:
                    position += 2;
                    break;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    position += 8;
                    break;
                case OperandType.InlineSwitch:
                    position += 4 + 4 * BitConverter.ToInt32(il, position);
                    break;
                default:
                    position += 4;
                    break;
            }
        }

        return position == il.Length ? found : -1;
    }

    // MonoMod writes some branches in their long form, and some calls as callvirt
    private static string WithoutForm(OpCode code)
    {
        return code.Code == Code.Callvirt ? OpCodes.Call.Name : code.Name.EndsWith(".s") ? code.Name.Substring(0, code.Name.Length - 2) : code.Name;
    }

    private static ModuleDefinition GetModule(string dll, string pdb, bool isGame)
    {
        if (Modules.TryGetValue(pdb, out ModuleDefinition module))
        {
            return module;
        }

        if (File.Exists(pdb))
        {
            try
            {
                // From memory, so that neither file is locked while the game runs
                module = ModuleDefinition.ReadModule(dll, new ReaderParameters
                {
                    InMemory = true,
                    ReadSymbols = true,
                    SymbolReaderProvider = new PortablePdbReaderProvider(),
                    SymbolStream = new MemoryStream(File.ReadAllBytes(pdb))
                });
            }
            catch (SymbolsNotMatchingException) when (isGame)
            {
                // Another one can still fit. FindInGame writes it when none does
            }
            catch (Exception e)
            {
                InscryptionAPIPlugin.Logger.LogWarning($"No line numbers from {pdb}. Is it from the same build as the .dll? {e.Message}");
            }
        }

        Modules[pdb] = module;
        return module;
    }
}
