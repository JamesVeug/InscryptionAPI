# Other Features
Listed here are various miscellaneous features that the API adds that aren't covered in other articles, or aren't covered in much detail.

## Negative and Self-Damage
With the API, it is now possible to make cards deal damage to their owner.
This is done by reducing the value of CombatPhaseManager.DamageDealtThisPhase so it becomes negative.

## Vanilla Shield Stacking
With the introduction of the ShieldManager, the Nano Armour (Armoured) sigil can now stack, providing multiple shields.

To minimise inteference with the vanilla game, some interactions have been altered as well;
certain vanilla items and sigils that reset shields will now add an additional shield instead, provided a given card doesn't already have a shield.

## Line Numbers in Exceptions
Exceptions in the log say which file and line they come from, for the API, the game's own code and every mod that has its `.pdb` next to its `.dll`.

BepInEx leaves exceptions that no mod catches out of `BepInEx/LogOutput.log` by default. To have them in there too, set this in `BepInEx/config/BepInEx.cfg`, under `[Logging.Disk]`:
```
WriteUnityLog = true
```

If you make a mod, put the `.pdb` of your build next to its `.dll`, in the package or only for the person who has the problem:
* It has to be from the same build as the `.dll`. If it is not, the log has a warning and the exceptions stay without line numbers.
* It has to be a portable `.pdb`, which is what `dotnet build` makes unless `DebugType` is `full` or `pdbonly`.
* In optimized code (a Release build) the line can be a few lines too early, and small methods can be missing. A Debug build, or `<Optimize>false</Optimize>` in the `.csproj`, does not have this.
* The `.pdb` has the full paths of your source files, which show up in the log. `PathMap` in `InscryptionAPI.csproj` shows how to shorten them.

Methods that a Harmony patch changes have no line numbers.

The lines of the game's own code are those of `Assembly-CSharp.dll` decompiled to a project with ILSpy 11 (`ilspycmd -p`). The API has them for Steam on Windows (`Assembly-CSharp.pdb`) and for Game Pass (`Assembly-CSharp.GamePass.pdb`). Where the code of the two differs, the line numbers are those of each version's own decompiled code. Other versions, and the game after an update, have no lines for its own code.
