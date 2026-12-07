using System.Collections;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Parallax;
using Parallax.Scaled_System;
using UnityEngine;
using UnityEngine.Profiling;

// Read-only probe. IDs and metadata survive the wait without pinning Unity assets.
internal static class ParallaxStockTextureAudit
{
    internal static void Install(Harmony harmony)
    {
        harmony.Patch(AccessTools.DeclaredMethod(typeof(ScaledManager), "Start"),
            new HarmonyMethod(typeof(ParallaxStockTextureAudit), "BeforeReplace"),
            new HarmonyMethod(typeof(ParallaxStockTextureAudit), "AfterReplace"));
    }

    static void BeforeReplace(ScaledManager __instance, out List<Replacement> __state)
    {
        __state = null;
        if (!HighLogic.LoadedSceneIsFlight)
            return;
        __state = new List<Replacement>();
        foreach (var scaled in ConfigLoader.parallaxScaledBodies.Values)
        {
            var body = FlightGlobals.GetBodyByName(scaled.planetName);
            if (body == null || body.scaledBody == null)
                continue;
            var renderer = body.scaledBody.GetComponent<MeshRenderer>();
            if (renderer == null)
                continue;
            var materials = renderer.sharedMaterials;
            if (materials.Length == 0)
                continue;
            var stock = materials[__instance.GetScaledMaterialIndex(materials)];
            if (stock == null || scaled.scaledMaterial == null || stock == scaled.scaledMaterial)
                continue;
            var replacement = new Replacement(body.bodyName, stock.GetInstanceID(), scaled.scaledMaterial.GetInstanceID());
            foreach (var property in stock.GetTexturePropertyNames())
            {
                var texture = stock.GetTexture(property) as Texture2D;
                if (texture != null && texture.width >= 512)
                    replacement.Textures.Add(new TextureSlot(property, texture));
            }
            if (replacement.Textures.Count != 0)
                __state.Add(replacement);
        }
    }

    static void AfterReplace(ScaledManager __instance, List<Replacement> __state)
    {
        if (__state != null && __state.Count != 0)
            __instance.StartCoroutine(Inspect(__state));
    }

    static IEnumerator Inspect(List<Replacement> replacements)
    {
        yield return new WaitForSecondsRealtime(5);
        if (!HighLogic.LoadedSceneIsFlight)
            yield break;

        var candidates = new HashSet<int>();
        foreach (var replacement in replacements)
            foreach (var slot in replacement.Textures)
                candidates.Add(slot.Id);

        var uses = new Dictionary<int, List<MaterialSlot>>();
        var attached = new Dictionary<int, HashSet<string>>();
        var terrain = new HashSet<int>();
        var materialIds = new HashSet<int>();
        foreach (var material in Resources.FindObjectsOfTypeAll<Material>())
        {
            if (material == null || material.shader == null)
                continue;
            int materialId = material.GetInstanceID();
            foreach (var property in material.GetTexturePropertyNames())
            {
                var texture = material.GetTexture(property);
                if (texture == null || !candidates.Contains(texture.GetInstanceID()))
                    continue;
                int textureId = texture.GetInstanceID();
                List<MaterialSlot> owners;
                if (!uses.TryGetValue(textureId, out owners))
                {
                    owners = new List<MaterialSlot>();
                    uses.Add(textureId, owners);
                }
                owners.Add(new MaterialSlot(materialId, material.name + "." + property + "#" + materialId));
                materialIds.Add(materialId);
            }
        }
        foreach (var renderer in Resources.FindObjectsOfTypeAll<Renderer>())
        {
            foreach (var material in renderer.sharedMaterials)
            {
                if (material == null || !materialIds.Contains(material.GetInstanceID()))
                    continue;
                int id = material.GetInstanceID();
                HashSet<string> renderers;
                if (!attached.TryGetValue(id, out renderers))
                {
                    renderers = new HashSet<string>();
                    attached.Add(id, renderers);
                }
                var obj = renderer.gameObject;
                var root = obj.transform.root.gameObject;
                var scene = obj.scene;
                renderers.Add((scene.IsValid() ? scene.name + ":" : "asset:") + root.name +
                    (obj.activeInHierarchy && renderer.enabled ? ":enabled" : ":inactive"));
            }
        }
        foreach (var body in FlightGlobals.Bodies)
        {
            var pqs = body.pqsController;
            if (pqs == null)
                continue;
            foreach (var material in new[] { pqs.surfaceMaterial, pqs.fallbackMaterial,
                pqs.lowQualitySurfaceMaterial, pqs.mediumQualitySurfaceMaterial,
                pqs.highQualitySurfaceMaterial, pqs.ultraQualitySurfaceMaterial })
                if (material != null)
                    terrain.Add(material.GetInstanceID());
        }
        var databasePaths = new Dictionary<int, string>();
        foreach (var entry in GameDatabase.Instance.databaseTexture)
            if (entry != null && entry.texture != null && candidates.Contains(entry.texture.GetInstanceID()))
                databasePaths[entry.texture.GetInstanceID()] = entry.name;
        var resident = new Dictionary<int, Texture2D>();
        foreach (var texture in Resources.FindObjectsOfTypeAll<Texture2D>())
            if (texture != null && candidates.Contains(texture.GetInstanceID()))
                resident.Add(texture.GetInstanceID(), texture);

        foreach (var replacement in replacements)
        {
            var body = FlightGlobals.GetBodyByName(replacement.Body);
            if (body == null || body.scaledBody == null)
                continue;
            var renderer = body.scaledBody.GetComponent<MeshRenderer>();
            if (renderer == null || !IsReplacementInstalled(renderer, replacement))
                continue;
            foreach (var slot in replacement.Textures)
            {
                Texture2D texture;
                List<MaterialSlot> owners;
                bool loaded = resident.TryGetValue(slot.Id, out texture) && texture.name == slot.Name;
                uses.TryGetValue(slot.Id, out owners);
                string databasePath;
                databasePaths.TryGetValue(slot.Id, out databasePath);
                Debug.Log("[SOE Stock Texture Audit] " + replacement.Body + " " + slot.Property +
                          " " + slot.Name + " #" + slot.Id + " resident=" + loaded +
                          " format=" + (loaded ? texture.format.ToString() : "") +
                          " dimensions=" + (loaded ? texture.width + "x" + texture.height : "") +
                          " mips=" + (loaded ? texture.mipmapCount : 0) +
                          " runtimeBytes=" + (loaded ? Profiler.GetRuntimeMemorySizeLong(texture) : 0) +
                          " readable=" + (loaded && texture.isReadable) +
                          " databasePath=" + (databasePath ?? "") +
                          " materialRefs=" + (owners == null ? "" : string.Join("|", owners.Select(owner =>
                          {
                              HashSet<string> renderers;
                              attached.TryGetValue(owner.Id, out renderers);
                              return owner.Name + (renderers == null ? "" : "(" + string.Join(",", renderers) + ")") +
                                  (terrain.Contains(owner.Id) ? "(PQS)" : "");
                          }))));
            }
        }
    }

    static bool IsReplacementInstalled(Renderer renderer, Replacement replacement)
    {
        bool installed = false;
        foreach (var material in renderer.sharedMaterials)
        {
            if (material == null)
                continue;
            if (material.GetInstanceID() == replacement.Stock)
                return false;
            installed |= material.GetInstanceID() == replacement.Parallax;
        }
        return installed;
    }

    sealed class Replacement
    {
        internal readonly string Body;
        internal readonly int Stock;
        internal readonly int Parallax;
        internal readonly List<TextureSlot> Textures = new List<TextureSlot>();

        internal Replacement(string body, int stock, int parallax)
        {
            Body = body;
            Stock = stock;
            Parallax = parallax;
        }
    }

    sealed class TextureSlot
    {
        internal readonly string Property;
        internal readonly string Name;
        internal readonly int Id;

        internal TextureSlot(string property, Texture texture)
        {
            Property = property;
            Name = texture.name;
            Id = texture.GetInstanceID();
        }
    }

    struct MaterialSlot
    {
        internal readonly int Id;
        internal readonly string Name;

        internal MaterialSlot(int id, string name)
        {
            Id = id;
            Name = name;
        }
    }
}
