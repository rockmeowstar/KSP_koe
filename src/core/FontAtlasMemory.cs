using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using HarmonyLib;
using TMPro;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;

public static class FontAtlasMemory
{
    private const string Owner = "stockoverengineering.static-font-atlas";
    private static Harmony harmony;
    private static bool enabled;
    private static bool verify;
    private static long textures;
    private static long releasedBytes;

    public static string Install()
    {
        var gameData = Path.Combine(KSPUtil.ApplicationRootPath, "GameData");
        var stockDirectories = new[] { "Squad", "SquadExpansion", "000_Harmony", "StockOverEngineering" };
        if (Directory.EnumerateDirectories(gameData).Select(Path.GetFileName)
                .Any(name => !stockDirectories.Contains(name, StringComparer.OrdinalIgnoreCase)) ||
            Directory.EnumerateFiles(gameData, "*.dll").Any())
            return "Stock font atlas ownership is not exclusive";
        var original = AccessTools.DeclaredMethod(typeof(KSPFontAsset), "GetFontAsset");
        if (original == null || Harmony.GetPatchInfo(original) != null)
            return "Stock font atlas creation unavailable";
        harmony = new Harmony(Owner);
        verify = Environment.GetEnvironmentVariable("SOE_VERIFY_FONT_ATLAS") == "1";
        return "Installed";
    }

    public static void SetEnabled(bool value)
    {
        if (enabled == value || harmony == null) return;
        if (!value)
        {
            enabled = false;
            harmony.UnpatchAll(Owner);
            return;
        }
        harmony.Patch(AccessTools.DeclaredMethod(typeof(KSPFontAsset), "GetFontAsset"),
            postfix: new HarmonyMethod(typeof(FontAtlasMemory), "OnFontLoaded"));
        enabled = true;
        foreach (var font in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
            OnFontLoaded(font);
        Debug.Log("[SOE FontAtlasMemory] atlases=" + textures + " released_bytes=" + releasedBytes);
    }

    private static void OnFontLoaded(TMP_FontAsset __result)
    {
        if (!enabled || __result == null || __result.fontAssetType != TMP_FontAsset.FontAssetTypes.SDF)
            return;
        var atlas = __result.atlas;
        if (atlas == null || !atlas.isReadable || atlas.format != TextureFormat.Alpha8 ||
            atlas.width < 2048 || atlas.height < 2048 || atlas.mipmapCount != 1 ||
            __result.material == null || __result.material.mainTexture != atlas)
            return;

        bool converted = false;
        byte[] before = null;
        if (verify)
        {
            before = Hash(atlas, false);
            if (before == null)
            {
                converted = true;
                before = Hash(atlas, true);
            }
            if (before == null)
            {
                Debug.LogError("[SOE FontAtlasMemory] GPU readback unavailable for " + atlas.name);
                return;
            }
        }
        long allocated = Profiler.GetRuntimeMemorySizeLong(atlas);
        atlas.Apply(false, true);
        if (atlas.isReadable)
            throw new InvalidOperationException("Static atlas remained readable: " + atlas.name);
        long saved = allocated - Profiler.GetRuntimeMemorySizeLong(atlas);
        if (verify)
        {
            var after = Hash(atlas, converted);
            if (after == null || !before.SequenceEqual(after))
                throw new InvalidOperationException("GPU atlas bytes differed: " + atlas.name);
            Debug.Log("[SOE FontAtlasMemory] exact GPU bytes: " + atlas.name + " saved=" + saved);
        }
        ++textures;
        releasedBytes += saved;
    }

    private static unsafe byte[] Hash(Texture2D texture, bool converted)
    {
        if (!SystemInfo.supportsAsyncGPUReadback) return null;
        var read = converted
            ? AsyncGPUReadback.Request(texture, 0, TextureFormat.RGBA32)
            : AsyncGPUReadback.Request(texture, 0);
        read.WaitForCompletion();
        if (read.hasError) return null;
        var data = read.GetData<byte>();
        using (var bytes = new UnmanagedMemoryStream((byte*)NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(data), data.Length))
        using (var hash = SHA256.Create())
            return hash.ComputeHash(bytes);
    }
}
