using DiskCardGame;
using HarmonyLib;
using UnityEngine;

namespace InscryptionAPI.Regions;

/// <summary>
/// The game looks for a free place for scarce scenery until it finds one, so it freezes when a region asks for more scenery than fits on the map.
/// This picks the same places as the game, but gives up on scenery that there is no space for.
/// </summary>
[HarmonyPatch]
internal static class ScarceSceneryPatches
{
    private const int MaxTries = 1000;

    [HarmonyPrefix, HarmonyPatch(typeof(MapGenerator), nameof(MapGenerator.GenerateScarceScenery))]
    private static bool GiveUpWithoutSpace(int randomSeed, ScarceSceneryEntry sceneryEntry, List<MapGenerator.SceneryAvoidPoint> nodePoints, float mapLength, ref List<SceneryElementData> __result)
    {
        __result = new List<SceneryElementData>();
        int count = SeededRandom.Range(sceneryEntry.minInstances, sceneryEntry.maxInstances + 1, randomSeed);
        while (__result.Count < count && TryFindPlace(ref randomSeed, sceneryEntry.data.radius, __result, nodePoints, mapLength, out Vector2 place))
        {
            __result.Add(MapGenerator.CreateElementAtPosition(place, sceneryEntry.data, Vector2.zero, randomSeed++));
        }
        return false;
    }

    private static bool TryFindPlace(ref int randomSeed, float radius, List<SceneryElementData> placed, List<MapGenerator.SceneryAvoidPoint> nodePoints, float mapLength, out Vector2 place)
    {
        for (int tries = 0; tries < MaxTries; tries++)
        {
            Vector2 position = new(SeededRandom.Value(randomSeed++), SeededRandom.Value(randomSeed++) * mapLength);
            if (!nodePoints.Exists(a => Vector2.Distance(a.position, position) < a.radius) && !placed.Exists(a => Vector2.Distance(a.position, position) < radius))
            {
                place = position;
                return true;
            }
        }

        place = Vector2.zero;
        return false;
    }
}
