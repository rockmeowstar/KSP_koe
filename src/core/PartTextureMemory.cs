using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Profiling;
using Object = UnityEngine.Object;

public static class PartTextureMemory
{
    private const string Owner = "stockoverengineering.part-texture-memory";
    private const long Capacity = 96L * 1024 * 1024;
    private static readonly ConditionalWeakTable<Texture2D, TextureBytes> cold =
        new ConditionalWeakTable<Texture2D, TextureBytes>();

    private sealed class TextureBytes
    {
        internal long Offset;
        internal int Length;
        internal bool Linear;
    }

    private struct NormalConversion
    {
        internal Texture2D Original, Copy;
    }

    private static Harmony harmony;
    private static FileStream archive;
    private static int archived;
    private static long saved;

    public static string Install()
    {
        var gameData = Path.Combine(KSPUtil.ApplicationRootPath, "GameData");
        string ownRoot = Directory.Exists(Path.Combine(gameData, "KerbalOverEngineering"))
            ? "KerbalOverEngineering" : "StockOverEngineering";
        var stock = new[] { "Squad", "SquadExpansion", "000_Harmony", ownRoot };
        const string probe = "KoeCompatibilityProbe";
        string probeDir = Path.Combine(gameData, probe);
        bool measuring = !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KOE_COMPATIBILITY_REPORT")) &&
            File.Exists(Path.Combine(probeDir, probe + ".dll")) &&
            !Directory.EnumerateFileSystemEntries(probeDir).Skip(1).Any();
        // ModuleManager edits the config database. It does not consume the PNG pixel buffers.
        if (Directory.EnumerateDirectories(gameData).Select(Path.GetFileName)
                .Any(name => !stock.Contains(name, StringComparer.OrdinalIgnoreCase) &&
                    !(measuring && string.Equals(name, probe, StringComparison.OrdinalIgnoreCase))) ||
            Directory.EnumerateFiles(gameData, "*.dll").Select(Path.GetFileName)
                .Any(name => !string.Equals(name, "ModuleManager.4.2.3.dll", StringComparison.OrdinalIgnoreCase)))
            return "Stock part texture ownership is not exclusive";
        var normal = AccessTools.DeclaredMethod(typeof(GameDatabase), "BitmapToUnityNormalMap",
            new[] { typeof(Texture2D) });
        if (normal == null || Harmony.GetPatchInfo(normal) != null || GameDatabase.Instance == null)
            return "Normal conversion is unavailable or already patched";
        harmony = new Harmony(Owner);
        return "Installed";
    }

    public static void SetEnabled(bool enabled)
    {
        if (!enabled || harmony == null || archive != null) return;
        string path = Path.Combine(Path.GetTempPath(), "soe-part-tex-" + Guid.NewGuid().ToString("N") + ".raw");
        archive = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            65536, FileOptions.DeleteOnClose);
        var normal = AccessTools.DeclaredMethod(typeof(GameDatabase), "BitmapToUnityNormalMap",
            new[] { typeof(Texture2D) });
        var own = typeof(PartTextureMemory);
        harmony.Patch(normal, prefix: new HarmonyMethod(own, "ReadForConversion"),
            finalizer: new HarmonyMethod(own, "FinishConversion"));
        var buffer = new byte[65536];
        foreach (var entry in GameDatabase.Instance.databaseTexture)
        {
            if (!Eligible(entry)) continue;
            try { Archive(entry.texture, buffer); }
            catch (IOException e)
            {
                Debug.LogWarning("[SOE PartTextureMemory] Stopped archiving: " + e.Message);
                break;
            }
        }
        Debug.Log("[SOE PartTextureMemory] textures=" + archived + " saved_bytes=" + saved);
    }

    private static bool Eligible(GameDatabase.TextureInfo entry)
    {
        if (entry == null || entry.file == null || entry.texture == null || entry.isNormalMap ||
            !entry.isReadable || !entry.texture.isReadable || entry.texture.mipmapCount != 1 ||
            entry.texture.format != TextureFormat.DXT5 && entry.texture.format != TextureFormat.ARGB32)
            return false;
        string name = entry.name;
        return name != null && name.IndexOf('@') < 0 &&
            (name.StartsWith("Squad/Parts/", StringComparison.Ordinal) ||
             name.StartsWith("SquadExpansion/MakingHistory/Parts/", StringComparison.Ordinal) ||
             name.StartsWith("SquadExpansion/Serenity/Parts/", StringComparison.Ordinal)) &&
            Path.GetExtension(entry.file.fullPath).Equals(".png", StringComparison.OrdinalIgnoreCase);
    }

    private static unsafe void Archive(Texture2D texture, byte[] buffer)
    {
        TextureBytes existing;
        if (cold.TryGetValue(texture, out existing)) return;
        var data = texture.GetRawTextureData<byte>();
        if (data.Length == 0 || data.Length > Capacity - archive.Length) return;
        var at = archive.Length;
        archive.Position = at;
        using (var input = new UnmanagedMemoryStream(
            (byte*)NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(data), data.Length))
        {
            int read;
            while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                archive.Write(buffer, 0, read);
        }
        archive.Flush();
        cold.Add(texture, new TextureBytes { Offset = at, Length = data.Length,
            Linear = !GraphicsFormatUtility.IsSRGBFormat(texture.graphicsFormat) });
        long before = Profiler.GetRuntimeMemorySizeLong(texture);
        texture.Apply(false, true);
        if (texture.isReadable) return;
        ++archived;
        saved += before - Profiler.GetRuntimeMemorySizeLong(texture);
    }

    private static void ReadForConversion(ref Texture2D __0, out NormalConversion __state)
    {
        __state = default(NormalConversion);
        TextureBytes source;
        if (__0 == null || __0.isReadable || !cold.TryGetValue(__0, out source)) return;
        var pixels = new byte[source.Length];
        archive.Position = source.Offset;
        int offset = 0;
        while (offset < pixels.Length)
        {
            int count = archive.Read(pixels, offset, pixels.Length - offset);
            if (count == 0) throw new EndOfStreamException("Incomplete SOE texture archive");
            offset += count;
        }
        var copy = new Texture2D(__0.width, __0.height, __0.format, false, source.Linear);
        try { copy.LoadRawTextureData(pixels); }
        catch
        {
            Object.Destroy(copy);
            throw;
        }
        __state.Original = __0;
        __state.Copy = copy;
        __0 = copy;
    }

    private static void FinishConversion(NormalConversion __state, Exception __exception)
    {
        if (__state.Copy == null) return;
        if (__exception == null)
            Object.Destroy(__state.Original);
        else
            Object.Destroy(__state.Copy);
    }
}
