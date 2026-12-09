#if KOE_RETOOLED
extern alias retooledTmp;
#endif
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Stopwatch = System.Diagnostics.Stopwatch;
#if !KOE_RETOOLED
using Soe.Menu;
#endif
#if KOE_RETOOLED
using TMP_FontAsset = retooledTmp::TMPro.TMP_FontAsset;
using AtlasPopulationMode = retooledTmp::TMPro.AtlasPopulationMode;
#else
using TMPro;
#endif
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;

[KSPAddon(KSPAddon.Startup.MainMenu, true)]
public sealed class VerifiedFontAtlasMemory : MonoBehaviour
{
    private const string Log = "[KOE Fonts] ";
    // BCRYPT_SHA256_ALG_HANDLE from bcrypt.h, available on Windows 10 and later.
    private static readonly IntPtr Sha256Provider = new IntPtr(0x41);

    [DllImport("bcrypt.dll", ExactSpelling = true)]
    private static extern unsafe int BCryptHash(IntPtr provider, IntPtr secret, int secretLength,
        void* input, int inputLength, byte[] output, int outputLength);

    private IEnumerator Start()
    {
#if KOE_RETOOLED
        if (!Koe.Retooled.RetooledOptions.Enabled("loading") ||
            !Koe.Retooled.RetooledRuntime.IsSupported(Versioning.version_major, Versioning.version_minor,
                Application.unityVersion, AppDomain.CurrentDomain.GetAssemblies()) ||
            Application.platform != RuntimePlatform.WindowsPlayer)
#else
        if (!StartupOptions.Enabled("loading") || Application.platform != RuntimePlatform.WindowsPlayer)
#endif
            yield break;
        string root = Path.GetDirectoryName(Path.GetDirectoryName(typeof(VerifiedFontAtlasMemory).Assembly.Location));
        string catalog = Path.Combine(root, "PluginData", "font-atlases.tsv");
        if (!File.Exists(catalog)) yield break;
        var reference = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var line in File.ReadAllLines(catalog))
        {
            var row = line.Split('\t');
            if (row.Length == 4) reference[row[0]] = row;
        }
        var textures = Resources.FindObjectsOfTypeAll<TMP_FontAsset>().Where(font => font != null &&
#if KOE_RETOOLED
            font.atlasPopulationMode == AtlasPopulationMode.Static && font.atlasTexture != null && font.material != null &&
            font.material.mainTexture == font.atlasTexture).Select(font => font.atlasTexture).Distinct().ToArray();
#else
            font.fontAssetType == TMP_FontAsset.FontAssetTypes.SDF && font.atlas != null && font.material != null &&
            font.material.mainTexture == font.atlas).Select(font => font.atlas).Distinct().ToArray();
#endif
        bool verify = Environment.GetEnvironmentVariable("KOE_VERIFY_STOCK_FONT") == "1";
        bool measure = verify || Environment.GetEnvironmentVariable("KOE_MEASURE_STOCK_FONT") == "1";
        long totalBytes = 0;
        foreach (var atlas in textures)
        {
            string[] row;
            if (atlas == null || !atlas.isReadable || atlas.format != TextureFormat.Alpha8 || atlas.mipmapCount != 1 ||
                !reference.TryGetValue(atlas.name, out row) || row[1] != atlas.width.ToString() ||
                row[2] != atlas.height.ToString()) continue;
            totalBytes += ReleaseBacking(atlas, row[3], verify, measure);
            yield return null;
        }
        if (totalBytes > 0) Debug.Log(Log + "Released " + totalBytes + " bytes from verified stock font atlases.");
    }

    private static unsafe long ReleaseBacking(Texture2D atlas, string signature, bool verify, bool measure)
    {
        try
        {
            var data = atlas.GetRawTextureData<byte>();
            long begin = Stopwatch.GetTimestamp();
            var digest = Hash(NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(data), data.Length);
            long hashed = Stopwatch.GetTimestamp();
            if (digest == null || !string.Equals(signature, BitConverter.ToString(digest).Replace("-", ""),
                StringComparison.OrdinalIgnoreCase)) return 0;
            byte[] before = null;
            if (verify)
            {
                before = ReadGpu(atlas);
                if (before == null) throw new InvalidOperationException("The atlas GPU bytes are unavailable.");
            }
            long original = Profiler.GetRuntimeMemorySizeLong(atlas);
            long applying = Stopwatch.GetTimestamp();
            atlas.Apply(false, true);
            long applied = Stopwatch.GetTimestamp();
            if (atlas.isReadable) throw new InvalidOperationException("The CPU backing remains readable.");
            if (verify)
            {
                var after = ReadGpu(atlas);
                if (after == null || !before.SequenceEqual(after))
                    throw new InvalidOperationException("The GPU atlas content differs.");
            }
            long released = original - Profiler.GetRuntimeMemorySizeLong(atlas);
            if (measure)
                Debug.Log(Log + atlas.name + " released " + released + " bytes. GPU parity checked=" + verify +
                    " hashMs=" + ElapsedMs(begin, hashed).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) +
                    " applyMs=" + ElapsedMs(applying, applied).ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
            return released;
        }
        catch (EntryPointNotFoundException) { return 0; }
        catch (Exception error) { Debug.LogWarning(Log + atlas.name + ": " + error); return 0; }
    }

    private static unsafe byte[] ReadGpu(Texture2D atlas)
    {
        if (!SystemInfo.supportsAsyncGPUReadback) return null;
        var read = AsyncGPUReadback.Request(atlas, 0, TextureFormat.RGBA32);
        read.WaitForCompletion();
        if (read.hasError) return null;
        var data = read.GetData<byte>();
        return Hash(NativeArrayUnsafeUtility.GetUnsafeReadOnlyPtr(data), data.Length);
    }

    private static unsafe byte[] Hash(void* input, int length)
    {
        var output = new byte[32];
        return BCryptHash(Sha256Provider, IntPtr.Zero, 0, input, length, output, output.Length) == 0 ? output : null;
    }

    private static double ElapsedMs(long start, long end)
    {
        return (end - start) * 1000d / Stopwatch.Frequency;
    }
}
