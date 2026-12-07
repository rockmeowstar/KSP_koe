using System.Collections.Generic;
using HarmonyLib;
using KSPTextureLoader;
using Parallax;
using UnityEngine;

internal static class ParallaxReleasedTextureBindings
{
    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ParallaxTerrainBody), "Unload"),
            prefix: new HarmonyMethod(typeof(ParallaxReleasedTextureBindings), "BeforeTerrainUnload"));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ParallaxScaledBody), "Unload"),
            prefix: new HarmonyMethod(typeof(ParallaxReleasedTextureBindings), "BeforeScaledUnload"));
    }

    // Clear the exact slots written by Parallax before its handles release the asset.
    // Unity material references can otherwise bring an unloaded persistent texture back.
    static void BeforeTerrainUnload(ParallaxTerrainBody __instance)
    {
        if (!__instance.Loaded || __instance.IsLoading)
            return;
        var materials = __instance.parallaxMaterials;
        Clear(__instance.planetName, "terrain", __instance.loadedTextures, new[] {
            materials.parallaxLow, materials.parallaxMid, materials.parallaxHigh,
            materials.parallaxLowMid, materials.parallaxMidHigh, materials.parallaxFull
        }, null);
    }

    static void BeforeScaledUnload(ParallaxScaledBody __instance)
    {
        if (!__instance.Loaded || __instance.IsLoading || ParallaxScaledLoadState.IsReloading(__instance))
            return;
        Clear(__instance.planetName, "scaled", __instance.loadedTextures,
              new[] { __instance.scaledMaterial }, __instance.shadowCasterMaterial);
    }

    static void Clear(string body, string stage, Dictionary<string, TextureHandle> handles,
                      Material[] materials, Material shadowCaster)
    {
        int slots = 0;
        foreach (var entry in handles)
        {
            var handle = entry.Value;
            if (handle == null || !handle.IsComplete || handle.IsError ||
                string.IsNullOrEmpty(handle.AssetBundle))
                continue;
            var texture = handle.GetTexture();
            if (texture == null)
                continue;
            int property = Shader.PropertyToID(entry.Key);
            foreach (var material in materials)
                slots += ClearSlot(material, property, texture);
            if (entry.Key == "_HeightMap")
                slots += ClearSlot(shadowCaster, property, texture);
        }
        if (slots > 0)
            Debug.Log("[SOE Released Parallax Bindings] " + body + " " + stage + " slots=" + slots);
    }

    static int ClearSlot(Material material, int property, Texture expected)
    {
        if (material == null || !material.HasProperty(property) || material.GetTexture(property) != expected)
            return 0;
        material.SetTexture(property, null);
        return 1;
    }
}
