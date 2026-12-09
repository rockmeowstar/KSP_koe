using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using Debug = UnityEngine.Debug;

// Stock static fallback glyph tables can remain usable while their atlas is dormant.
internal sealed class StockFallbackAtlasResidency
{
    const string Log = "[SOE Fallback Atlas] ";
    static StockFallbackAtlasResidency current;
    static readonly int MainTex = Shader.PropertyToID("_MainTex");
    readonly Dictionary<TMP_FontAsset, FontAtlas> dormant = new Dictionary<TMP_FontAsset, FontAtlas>();
    readonly MethodInfo forceLoad;
    readonly MethodInfo persistent;
    readonly Coroutine check;
    readonly MonoBehaviour host;

    internal StockFallbackAtlasResidency(MonoBehaviour host, Harmony harmony)
    {
        this.host = host;
        forceLoad = AccessTools.DeclaredMethod(typeof(UnityEngine.Object), "ForceLoadFromInstanceID");
        persistent = AccessTools.DeclaredMethod(typeof(UnityEngine.Object), "IsPersistent");
        if (forceLoad == null || persistent == null)
            throw new MissingMethodException("Stock fallback atlas identity");
        foreach (var source in new[] { typeof(TMP_FontAsset), typeof(List<TMP_FontAsset>) })
        {
            var search = AccessTools.DeclaredMethod(typeof(TMP_FontUtilities), "SearchForGlyph",
                new[] { source, typeof(int), typeof(TMP_Glyph).MakeByRefType() });
            harmony.Patch(search, postfix: Hook("AfterGlyph"));
        }
        harmony.Patch(AccessTools.PropertySetter(typeof(TMP_Text), "font"), prefix: Hook("BeforeSetFont"));
        foreach (var view in new[] { typeof(TextMeshPro), typeof(TextMeshProUGUI) })
        {
            harmony.Patch(AccessTools.DeclaredMethod(view, "LoadFontAsset"), prefix: Hook("BeforeLoadFont"));
            harmony.Patch(AccessTools.DeclaredMethod(view, "OnEnable"), prefix: Hook("BeforeLoadFont"));
        }
        current = this;
        check = host.StartCoroutine(RetireUnused());
    }

    static HarmonyMethod Hook(string name)
    {
        return new HarmonyMethod(typeof(StockFallbackAtlasResidency), name);
    }

    static void AfterGlyph(TMP_FontAsset __result)
    {
        if (current != null)
            current.Restore(__result);
    }

    static void BeforeSetFont(TMP_FontAsset __0)
    {
        if (current != null)
            current.Restore(__0);
    }

    static void BeforeLoadFont(TMP_Text __instance)
    {
        if (current != null)
            current.Restore(__instance.font);
    }

    internal void Dispose()
    {
        current = null;
        if (check != null)
            host.StopCoroutine(check);
        dormant.Clear();
    }

    IEnumerator RetireUnused()
    {
        yield return new WaitUntil(() => HighLogic.LoadedSceneIsFlight && FlightGlobals.ready);
        yield return new WaitForSecondsRealtime(4);
        if (!HighLogic.LoadedSceneIsFlight || TMP_Settings.fallbackFontAssets == null)
            yield break;
        var direct = new HashSet<TMP_FontAsset> { TMP_Settings.defaultFontAsset };
        foreach (var view in Resources.FindObjectsOfTypeAll<TMP_Text>())
        {
            if (view == null)
                continue;
            var type = view.GetType();
            // Stock text restores its original atlas before it next becomes active.
            if (view.isActiveAndEnabled || type != typeof(TextMeshPro) && type != typeof(TextMeshProUGUI))
                direct.Add(view.font);
        }
        var fonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
        var fallback = new HashSet<TMP_FontAsset>(TMP_Settings.fallbackFontAssets);
        foreach (var font in fonts)
            if (font != null && font.fallbackFontAssets != null)
                fallback.UnionWith(font.fallbackFontAssets);
        foreach (var font in fallback)
        {
            if (font == null || direct.Contains(font) || font.fontAssetType != TMP_FontAsset.FontAssetTypes.SDF)
                continue;
            var atlas = font.atlas;
            if (atlas == null || atlas.format != TextureFormat.Alpha8 || atlas.mipmapCount != 1 ||
                Math.Min(atlas.width, atlas.height) < 2048 || font.material == null ||
                font.material.mainTexture != atlas || !(bool)persistent.Invoke(null, new object[] { atlas }))
                continue;
            dormant.Add(font, new FontAtlas(atlas));
        }
        if (dormant.Count == 0)
        {
            Debug.Log(Log + "retired=0");
            yield break;
        }
        var known = new Dictionary<Texture, TMP_FontAsset>();
        var excluded = new HashSet<TMP_FontAsset>();
        foreach (var font in fonts)
        {
            if (font == null || font.atlas == null)
                continue;
            TMP_FontAsset prior;
            if (known.TryGetValue(font.atlas, out prior))
            {
                excluded.Add(prior);
                excluded.Add(font);
            }
            else
                known.Add(font.atlas, font);
        }
        var parallaxMaterials = StockScaledTextureResidency.GetParallaxMaterials();
        var properties = new List<int>();
        foreach (var material in Resources.FindObjectsOfTypeAll<Material>())
        {
            if (material == null || parallaxMaterials.Contains(material) || material.shader == null)
                continue;
            material.GetTexturePropertyNameIDs(properties);
            foreach (int property in properties)
            {
                var texture = material.GetTexture(property);
                TMP_FontAsset owner;
                if (texture != null && known.TryGetValue(texture, out owner) &&
                    (owner.material != material || property != MainTex))
                    excluded.Add(owner);
            }
        }
        foreach (var font in excluded)
            dormant.Remove(font);
        long bytes = 0;
        foreach (var entry in dormant)
        {
            var font = entry.Key;
            var atlas = font.atlas;
            font.atlas = null;
            font.material.SetTexture(MainTex, null);
#if KOE_STOCK_RESIDENCY
            StockTextureSlotOwnership.Mark(font.material, MainTex, entry.Value);
#endif
            try
            {
                Resources.UnloadAsset(atlas);
            }
            catch
            {
                font.atlas = atlas;
#if KOE_STOCK_RESIDENCY
                if (StockTextureSlotOwnership.Owns(font.material, MainTex, entry.Value))
#endif
                    font.material.SetTexture(MainTex, atlas);
                throw;
            }
            bytes += (long)entry.Value.Width * entry.Value.Height;
        }
        Debug.Log(Log + "retired=" + dormant.Count + " bytes=" + bytes);
    }

    void Restore(TMP_FontAsset font)
    {
        FontAtlas entry;
        if (font == null || !dormant.TryGetValue(font, out entry))
            return;
#if KOE_STOCK_RESIDENCY
        if (font.atlas != null || !StockTextureSlotOwnership.Owns(font.material, MainTex, entry) ||
            font.material.GetTexture(MainTex) != null)
        {
            StockTextureSlotOwnership.Forget(font.material, MainTex, entry);
            dormant.Remove(font);
            return;
        }
#endif
        var timer = Stopwatch.StartNew();
        var atlas = forceLoad.Invoke(null, new object[] { entry.Id }) as Texture2D;
        if (atlas == null || atlas.width != entry.Width || atlas.height != entry.Height || atlas.name != entry.Name)
            throw new InvalidOperationException("Unable to restore font atlas " + entry.Name);
        font.atlas = atlas;
        font.material.SetTexture(MainTex, atlas);
        dormant.Remove(font);
        Debug.Log(Log + "restored " + font.name + " ms=" + timer.Elapsed.TotalMilliseconds.ToString("F1"));
    }

    // Invoked by the isolated observer after performance sampling.
    internal static string AuditFallback()
    {
        if (current == null || current.dormant.Count == 0)
            return "No dormant fallback atlas qualified.";
        foreach (var entry in current.dormant)
        {
            foreach (int character in entry.Key.characterDictionary.Keys)
            {
                if (character < 0x3000 || character > char.MaxValue || char.IsSurrogate((char)character))
                    continue;
                var expected = entry.Value;
                var timer = Stopwatch.StartNew();
                TMP_Glyph glyph;
                var font = TMP_FontUtilities.SearchForGlyph(entry.Key, character, out glyph);
                var atlas = font == null ? null : font.atlas;
                if (font != entry.Key || glyph == null || atlas == null ||
#if KOE_RETOOLED
                    atlas.GetEntityId() != expected.Id ||
#else
                    atlas.GetInstanceID() != expected.Id ||
#endif
                    font.material.mainTexture != atlas)
                    throw new InvalidOperationException("Fallback glyph did not restore its original atlas");
                return font.name + " U+" + character.ToString("X4") + " " + (char)character + " " +
                       timer.Elapsed.TotalMilliseconds.ToString("F1") + "ms";
            }
        }
        return "Dormant atlas list has no CJK probe glyph.";
    }

    sealed class FontAtlas
    {
#if KOE_RETOOLED
        internal readonly EntityId Id;
#else
        internal readonly int Id;
#endif
        internal readonly int Width, Height;
        internal readonly string Name;

        internal FontAtlas(Texture2D atlas)
        {
#if KOE_RETOOLED
            Id = atlas.GetEntityId();
#else
            Id = atlas.GetInstanceID();
#endif
            Width = atlas.width;
            Height = atlas.height;
            Name = atlas.name;
        }
    }
}
