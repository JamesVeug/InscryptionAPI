using InscryptionAPI.Helpers;
using UnityEngine;

namespace InscryptionAPI.Masks;

/// <summary>
/// Class for implementinglogic for a custom mask and modifying its textures, emissions, etc..
/// </summary>
public class MaskBehaviour : MonoBehaviour
{
    /// <summary>
    /// The <see cref="CustomMask"/> tied to this behaviour.
    /// </summary>
    protected CustomMask maskData = null;

    /// <summary>
    /// From here on a pixel of a flat mask counts as opaque.
    /// </summary>
    private const float SolidAlpha = 0.9f;

    // Made for this object only, so they have to go with it
    private Material fadedMaterial = null;
    private Material depthMaterial = null;
    private Texture2D fadedTexture = null;

    /// <summary>
    /// Initialises the behaviour using the given <see cref="CustomMask"/>.
    /// </summary>
    /// <param name="mask">The <see cref="CustomMask"/> this behaviour will use.</param>
    public virtual void Initialize(CustomMask mask)
    {
        maskData = mask;
        OverrideTexture(mask);
    }

    /// <summary>
    /// Overrides the mask model's materials, if any overrides are present.
    /// </summary>
    /// <param name="mask">The <see cref="CustomMask"/> to reference for material overrides.</param>
    protected virtual void OverrideTexture(CustomMask mask)
    {
        if (mask.MaterialOverrides == null || mask.MaterialOverrides.Count == 0)
        {
            return;
        }

        MeshRenderer renderer = gameObject.GetComponentInChildren<MeshRenderer>();
        Material[] originals = renderer.sharedMaterials;
        Material[] materials = renderer.materials;
        if (mask.MaterialOverrides.Count > materials.Length)
        {
            InscryptionAPIPlugin.Logger.LogWarning($"{maskData.Name} has been given {mask.MaterialOverrides.Count} Textures to override with but the model only has {materials.Length}!");
        }

        for (int i = 0; i < Mathf.Min(materials.Length, mask.MaterialOverrides.Count); i++)
        {
            MaterialOverride materialOverride = mask.MaterialOverrides[i];
            if (materialOverride == null)
            {
                continue;
            }

            Material material = materials[i];
            if (materialOverride.OverrideMainTexture)
            {
                OverrideMainTexture(materialOverride, material);
            }

            if (materialOverride.OverrideEmission)
            {
                OverrideEmission(materialOverride, material);
            }

            if (materialOverride.OverrideMetallicMap)
            {
                OverrideMetallicMap(materialOverride, material);
            }

            if (materialOverride.OverrideHeightMap)
            {
                OverrideHeightMap(materialOverride, material);
            }

            if (materialOverride.OverrideDetailMask)
            {
                OverrideDetailMask(materialOverride, material);
            }

            if (materialOverride.OverrideOcclusionMap)
            {
                OverrideOcclusionMap(materialOverride, material);
            }

            if (materialOverride.OverrideNormalMap)
            {
                OverrideNormalMap(materialOverride, material);
            }

            if (materialOverride.Metallic.HasValue)
            {
                OverrideMetallic(materialOverride, material);
            }

            if (materialOverride.Smoothness.HasValue)
            {
                OverrideSmoothnessValue(materialOverride, material);
            }

            if (materialOverride.Height.HasValue)
            {
                OverrideHeightValue(materialOverride, material);
            }
        }
        renderer.materials = materials;
        ReplaceInOtherParts(renderer, originals, materials);
        if (mask.ModelType == MaskManager.ModelType.FlatMask)
        {
            AddFadedParts(renderer, materials[0]);
        }
    }

    /// <summary>
    /// The material of a flat mask can only show a pixel or a hole. What is half see-through is drawn once more over it, with a material that fades.
    /// </summary>
    private void AddFadedParts(MeshRenderer renderer, Material solid)
    {
        if (MaskManager.FadedFlatMaterial == null || solid.mainTexture is not Texture2D texture || !texture.isReadable)
        {
            return;
        }

        fadedTexture = CopyFadedParts(texture);
        if (fadedTexture == null)
        {
            return;
        }

        solid.SetFloat("_Cutoff", SolidAlpha);
        fadedMaterial = new Material(MaskManager.FadedFlatMaterial) { mainTexture = fadedTexture };

        // Without this the fog takes what fades for something as far away as what is behind it, and makes it as dark. It is only in the depth of the picture, not in its colors
        depthMaterial = new Material(solid) { mainTexture = fadedTexture };
        depthMaterial.SetFloat("_Cutoff", 0.01f);
        depthMaterial.SetShaderPassEnabled("ForwardBase", false);
        depthMaterial.SetShaderPassEnabled("ForwardAdd", false);

        // The model has one part, which is drawn again for every other material
        renderer.sharedMaterials = renderer.sharedMaterials.Append(depthMaterial).Append(fadedMaterial).ToArray();
    }

    /// <returns>The texture with only the pixels that are half see-through, or null if there are none.</returns>
    private static Texture2D CopyFadedParts(Texture2D texture)
    {
        Color32[] pixels = texture.GetPixels32();
        bool[] faded = pixels.Select(a => a.a > 0 && a.a < SolidAlpha * 255f).ToArray();
        if (!faded.Contains(true))
        {
            return null;
        }

        int width = texture.width;
        for (int i = 0; i < pixels.Length; i++)
        {
            // The pixels around them stay too. Otherwise a texture that is smoothed gets a thin gap there
            if (!HasFadedNeighbour(faded, i, width))
            {
                pixels[i].a = 0;
            }
        }

        Texture2D copy = new Texture2D(width, texture.height, TextureFormat.RGBA32, false) { filterMode = texture.filterMode, wrapMode = texture.wrapMode };
        copy.SetPixels32(pixels);
        copy.Apply();
        return copy;
    }

    /// <summary>
    /// Whether a pixel or one next to it is half see-through.
    /// </summary>
    private static bool HasFadedNeighbour(bool[] faded, int index, int width)
    {
        int x = index % width;
        int y = index / width;
        for (int otherY = Math.Max(0, y - 1); otherY <= y + 1 && otherY * width < faded.Length; otherY++)
        {
            for (int otherX = Math.Max(0, x - 1); otherX <= x + 1 && otherX < width; otherX++)
            {
                if (faded[otherY * width + otherX])
                {
                    return true;
                }
            }
        }
        return false;
    }

    private void OnDestroy()
    {
        Destroy(fadedMaterial);
        Destroy(depthMaterial);
        Destroy(fadedTexture);
    }

    /// <summary>
    /// Gives the overridden materials to every other part of the model that uses the same ones. Most vanilla masks have separate parts for things like hair and hooks.
    /// </summary>
    private void ReplaceInOtherParts(MeshRenderer renderer, Material[] originals, Material[] materials)
    {
        foreach (MeshRenderer part in gameObject.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (part == renderer || !part.sharedMaterials.Any(a => a != null && originals.Contains(a)))
            {
                continue;
            }

            part.sharedMaterials = part.sharedMaterials.Select(a =>
            {
                int index = a == null ? -1 : Array.IndexOf(originals, a);
                return index < 0 ? a : materials[index];
            }).ToArray();
        }
    }

    /// <summary>
    /// Overrides the given <see cref="Material"/>'s parallax value using data the height value from the override object.
    /// </summary>
    /// <param name="materialOverride">The <see cref="MaterialOverride"/> containing the height value to override the material with.</param>
    /// <param name="material">The <see cref="Material"/> to override.</param>
    protected virtual void OverrideHeightValue(MaterialOverride materialOverride, Material material)
    {
        material.SetFloat("_Parallax", materialOverride.Height.Value);
    }

    /// <summary>
    /// Overrides the given <see cref="Material"/>'s glossiness value using the smoothness value from the override object.
    /// </summary>
    /// <param name="materialOverride">The <see cref="MaterialOverride"/> containing the smoothness value to override the material with.</param>
    /// <param name="material">The <see cref="Material"/> to override.</param>
    protected virtual void OverrideSmoothnessValue(MaterialOverride materialOverride, Material material)
    {
        material.SetFloat("_Glossiness", materialOverride.Smoothness.Value);
    }

    /// <summary>
    /// Overrides the given <see cref="Material"/>'s metallic value using data from the override object.
    /// </summary>
    /// <param name="materialOverride">The <see cref="MaterialOverride"/> containing the metallic value to override the material with.</param>
    /// <param name="material">The <see cref="Material"/> to override.</param>
    protected virtual void OverrideMetallic(MaterialOverride materialOverride, Material material)
    {
        material.SetFloat("_Metallic", materialOverride.Metallic.Value);
    }

    /// <summary>
    /// Overrides the given <see cref="Material"/>'s bump map using the emission texture from the override object.
    /// </summary>
    /// <param name="materialOverride">The <see cref="MaterialOverride"/> containing the emission texture to override the material with.</param>
    /// <param name="material">The <see cref="Material"/> to override.</param>
    protected virtual void OverrideNormalMap(MaterialOverride materialOverride, Material material)
    {
        material.SetTexture("_BumpMap", materialOverride.Emission);
    }

    /// <summary>
    /// Overrides the given <see cref="Material"/>'s occlusion map value using the emission texture from the override object.
    /// </summary>
    /// <param name="materialOverride">The <see cref="MaterialOverride"/> containing the emission texture to override the material with.</param>
    /// <param name="material">The <see cref="Material"/> to override.</param>
    protected virtual void OverrideOcclusionMap(MaterialOverride materialOverride, Material material)
    {
        material.SetTexture("_OcclusionMap", materialOverride.Emission);
    }

    /// <summary>
    /// Overrides the given <see cref="Material"/>'s detail mask using the emission texture from the override object.
    /// </summary>
    /// <param name="materialOverride">The <see cref="MaterialOverride"/> containing the emission texture to override the material with.</param>
    /// <param name="material">The <see cref="Material"/> to override.</param>
    protected virtual void OverrideDetailMask(MaterialOverride materialOverride, Material material)
    {
        material.SetTexture("_DetailMask", materialOverride.Emission);
    }

    /// <summary>
    /// Overrides the given <see cref="Material"/>'s parallax map using the emission texture from the override object.
    /// </summary>
    /// <param name="materialOverride">The <see cref="MaterialOverride"/> containing the emission texture to override the material with.</param>
    /// <param name="material">The <see cref="Material"/> to override.</param>
    protected virtual void OverrideHeightMap(MaterialOverride materialOverride, Material material)
    {
        material.SetTexture("_ParallaxMap", materialOverride.Emission);
    }

    /// <summary>
    /// Overrides the given <see cref="Material"/>'s metallic map using the emission texture from the override object.
    /// </summary>
    /// <param name="materialOverride">The <see cref="MaterialOverride"/> containing the emission texture to override the material with.</param>
    /// <param name="material">The <see cref="Material"/> to override.</param>
    protected virtual void OverrideMetallicMap(MaterialOverride materialOverride, Material material)
    {
        material.SetTexture("_MetallicGlossMap", materialOverride.Emission);
    }

    /// <summary>
    /// Overrides the given <see cref="Material"/>'s emission map using the emission texture from the override object.
    /// </summary>
    /// <param name="materialOverride">The <see cref="MaterialOverride"/> containing the emission texture to override the material with.</param>
    /// <param name="material">The <see cref="Material"/> to override.</param>
    protected virtual void OverrideEmission(MaterialOverride materialOverride, Material material)
    {
        material.SetTexture("_EmissionMap", materialOverride.Emission);
    }

    /// <summary>
    /// Overrides the given <see cref="Material"/>'s main texture using the main texture from the override object.
    /// </summary>
    /// <param name="materialOverride">The <see cref="MaterialOverride"/> containing the main texture to override the material with.</param>
    /// <param name="material">The <see cref="Material"/> to override.</param>
    protected virtual void OverrideMainTexture(MaterialOverride materialOverride, Material material)
    {
        material.mainTexture = materialOverride.MainTexture;
    }
}
