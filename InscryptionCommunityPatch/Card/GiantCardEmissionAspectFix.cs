using DiskCardGame;
using HarmonyLib;
using UnityEngine;

namespace InscryptionCommunityPatch.Card;

[HarmonyPatch]
internal class GiantCardEmissionAspectFix {
    [HarmonyPrefix, HarmonyPatch(typeof(CardRenderCamera), nameof(CardRenderCamera.TryCreateCameraForLiveRender))]
    private static void RememberIfNew(CardRenderCamera __instance, RenderStatsLayer layer, out bool __state) {
        __state = SaveManager.SaveFile.IsPart1 && layer is RenderLiveStatsLayer { Giant: true } && !__instance.liveRenderCameras.ContainsKey(layer);
    }

    /// <summary>
    /// The game renders the emission of Giant cards at the size of a normal card, and a little higher than the portrait.
    /// Gives it the size and aspect ratio of the card's face, so it doesn't appear stretched or lose pixels, and moves it to where the portrait is.
    /// </summary>
    [HarmonyPostfix, HarmonyPatch(typeof(CardRenderCamera), nameof(CardRenderCamera.TryCreateCameraForLiveRender))]
    private static void FitGiantEmission(CardRenderCamera __instance, RenderStatsLayer layer, bool __state) {
        if (!__state) {
            return;
        }

        Camera camera = __instance.liveRenderCameras[layer];
        Camera emissionCamera = camera.transform.Find("EmissionRenderCamera").GetComponent<Camera>();
        RenderTexture old = emissionCamera.targetTexture;
        RenderTextureDescriptor size = old.descriptor;
        size.width = camera.targetTexture.width;
        size.height = camera.targetTexture.height;
        RenderTexture emission = new(size) { filterMode = old.filterMode };
        emissionCamera.targetTexture = emission;
        UnityObject.Destroy(old);
        ((RenderLiveStatsLayer)layer).EmissionTexture = emission;
        __instance.SetRenderLayerEmissionTexture(layer, emission);

        // Sets the aspect of the camera when it starts
        emissionCamera.GetComponent<SetCameraAspect>().defaultAspect = size.width / (float)size.height;

        CardDisplayer3D displayer = camera.GetComponentInChildren<CardDisplayer3D>(true);
        displayer.emissivePortraitRenderer.transform.localPosition = displayer.portraitRenderer.transform.localPosition;
    }

    /// <summary>
    /// The Giant cards of the game have an animated portrait, and their appearance hides the normal one.
    /// Shows the normal portrait on Giant cards without an animated one, because they would be empty otherwise.
    /// </summary>
    [HarmonyPostfix, HarmonyPatch(typeof(GiantAnimatedPortrait), nameof(GiantAnimatedPortrait.ApplyAppearance))]
    private static void ShowPortraitIfNotAnimated(GiantAnimatedPortrait __instance) {
        if (__instance.Card.Info.AnimatedPortrait == null) {
            __instance.Card.RenderInfo.hidePortrait = false;
        }
    }
}
