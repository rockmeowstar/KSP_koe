using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Parallax;
using UnityEngine;
using UnityEngine.Experimental.Rendering;

internal static class ParallaxStockTextureIntegration
{
    internal static void Register()
    {
        var type = typeof(PQSMod_Parallax);
        var terrainShader = AccessTools.DeclaredField(type, "hasTerrainShader");
        if (terrainShader == null || terrainShader.FieldType != typeof(bool))
            throw new MissingFieldException(type.FullName, "hasTerrainShader");
        new KoeTextureReplacement(AccessTools.DeclaredMethod(type, "OnQuadBuilt"),
            pqs => pqs.GetComponentsInChildren<PQSMod_Parallax>(true).FirstOrDefault(item =>
                item.sphere == pqs && item.modEnabled && item.enabled && (bool)terrainShader.GetValue(item)),
            ReplacesScaledSlot, ProtectedMaterials,
            () => ParallaxSettings.JoolRgba, InitialSpaceCenterReady,
            RequestGas, SoeScatterResidency.CueFromStock).Register();
    }

    static bool InitialSpaceCenterReady()
    {
#if KOE_RETOOLED
        if (ParallaxSettings.Get("SOE_PARALLAX_STOCK_SKYBOX") == "0") return true;
#endif
        return StockGalaxyCubemap.PreparedPack != null;
    }

    static bool ReplacesScaledSlot(string binding)
    {
        int boundary = binding.LastIndexOf('.');
        if (boundary <= 0)
            return false;
        string name = binding.Substring(0, boundary);
        ParallaxScaledBody definition;
        var bodies = ConfigLoader.parallaxScaledBodies;
        if (bodies == null || !bodies.TryGetValue(name, out definition) || definition.scaledMaterial == null)
            return false;
        var body = FlightGlobals.GetBodyByName(name);
        var renderer = body == null || body.scaledBody == null ? null : body.scaledBody.GetComponent<MeshRenderer>();
        return renderer != null && renderer.sharedMaterials.Contains(definition.scaledMaterial);
    }

    static HashSet<Material> ProtectedMaterials()
    {
        var materials = new HashSet<Material>();
        var scaled = ConfigLoader.parallaxScaledBodies;
        if (scaled != null)
            foreach (var body in scaled.Values)
            {
                materials.Add(body.scaledMaterial);
                materials.Add(body.shadowCasterMaterial);
            }
        var terrain = ConfigLoader.parallaxTerrainBodies;
        if (terrain != null)
            foreach (var body in terrain.Values)
            {
                var variants = body.parallaxMaterials;
                materials.Add(variants.parallaxLow);
                materials.Add(variants.parallaxMid);
                materials.Add(variants.parallaxHigh);
                materials.Add(variants.parallaxLowMid);
                materials.Add(variants.parallaxMidHigh);
                materials.Add(variants.parallaxFull);
            }
        return materials;
    }

    static KoeTextureUpload RequestGas(string source, int width, int height, int mips, int formatCode,
        long offset, int length, GraphicsFormat format, string packedRgba)
    {
        GraphicsFormat expected;
        var upload = StockScaledTextureDefinition.RequestGpuOnly(source, width, height, mips,
            formatCode, offset, length, format, packedRgba, out expected);
        return new KoeTextureUpload(() => upload.IsComplete, () => upload.GetTexture(), expected);
    }
}
