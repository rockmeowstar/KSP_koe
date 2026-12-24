using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;
using HarmonyLib;
using KSP.UI.Screens;
using KSPTextureLoader;
using UnityEngine;

public sealed class SoeParallaxRelease : MonoBehaviour
{
    const string Owner = "soe.parallax.texture-residency";
    static Dictionary<string, Task<string>> bundleFiles;
    static ParallaxBundleSource[] ordered;
    static string[] mipRanges;
    static MethodInfo toolbarStart;
    Task<string> jool;
    Task<string> stockGalaxy;
#if KOE_RETOOLED_STABLE_SKYBOX
    Task<string> stockGalaxyHdr;
#endif
    internal static string DistantProfileDirectory { get; private set; }

    public static void CheckCompatibility()
    {
        ParallaxScaledLoadState.Check();
        if (AccessTools.DeclaredMethod(typeof(Parallax.Scaled_System.ScaledOnDemandComponent),
                "UpdateVisibility", Type.EmptyTypes) == null)
            throw new MissingMethodException("Parallax ScaledOnDemandComponent.UpdateVisibility");
    }

#if KOE_RETOOLED
    public static void Start(string directory, bool renderOnlyBundles)
#else
    public static void Start(string directory)
#endif
    {
#if KOE_RETOOLED
        var preflight = System.Diagnostics.Stopwatch.StartNew();
#endif
        var gameData = Path.GetFullPath(Path.Combine(KSPUtil.ApplicationRootPath, "GameData"));
        var warnings = new List<string>();
        var profile = directory;
        // Unix reads verified texture ranges directly. The edit block checks belong to the bundle rewrite.
        bool verifyEdits = Application.platform == RuntimePlatform.WindowsPlayer;
        var input = ReadBundles(profile, gameData, warnings, verifyEdits);
        var alternates = Path.Combine(directory, "Profiles");
        if (warnings.Count != 0 && Directory.Exists(alternates))
        {
            foreach (var alternate in Directory.GetDirectories(alternates).OrderBy(path => path, StringComparer.Ordinal))
            {
                var errors = new List<string>();
                var candidate = ReadBundles(alternate, gameData, errors, verifyEdits);
                if (candidate.Length != input.Length || errors.Count != 0 ||
                    !File.Exists(Path.Combine(alternate, "mip-ranges.tsv")) ||
                    !File.Exists(Path.Combine(alternate, "distant-mips.tsv"))) continue;
                input = candidate;
                profile = alternate;
                warnings.Clear();
                Debug.Log("[KOE Parallax] Matched an alternate stock texture profile.");
                break;
            }
        }
        foreach (var warning in warnings) Debug.LogWarning(warning);
        ordered = input;
        var ranges = ReadIndex(profile, "mip-ranges.tsv");
        var entries = ReadIndex(profile, "distant-mips.tsv");
        if (ranges != null && entries != null && ranges.Length == entries.Length)
        {
            mipRanges = ranges;
            DistantProfileDirectory = profile;
        }
        else
            Debug.LogWarning("[SOE Parallax] Distant mip indexes incomplete; using original distant textures");
        bundleFiles = new Dictionary<string, Task<string>>(StringComparer.OrdinalIgnoreCase);
#if KOE_RETOOLED
        int verified = input.Count(source => source != null);
        Debug.Log("[KOE Parallax] Bundle preflight verified " + verified + "/" + input.Length +
            " in " + preflight.ElapsedMilliseconds + " ms | route=" +
            (renderOnlyBundles && verified != 0 ? "render-only cache requested" : "original archives"));
        if (renderOnlyBundles && verified != 0)
#else
        if (Application.platform == RuntimePlatform.WindowsPlayer && input.Any(source => source != null))
#endif
            InstallBundleRoute(directory, input);

        var harmony = new Harmony(Owner + ".toolbar");
        try
        {
            toolbarStart = AccessTools.DeclaredMethod(typeof(Parallax.ToolbarMenu), "Start", Type.EmptyTypes);
            if (toolbarStart != null && Harmony.GetPatchInfo(toolbarStart) == null)
                harmony.Patch(toolbarStart, prefix: new HarmonyMethod(typeof(SoeParallaxRelease), "WaitForToolbar"));
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(harmony.Id);
            Debug.LogWarning("[SOE Parallax] Toolbar integration unavailable: " + error.Message);
        }
        ParallaxSettings.Directory = directory;
        var data = StockScaledTextureDefinition.DataRoot;
        var host = new GameObject("SOE Parallax");
        DontDestroyOnLoad(host);
        var release = host.AddComponent<SoeParallaxRelease>();
        bool prepareJool = File.Exists(Path.Combine(directory, "jool.tsv"));
        var galaxyManifest = Path.Combine(directory, "stock-galaxy.tsv");
        bool prepareGalaxy = File.Exists(galaxyManifest);
#if KOE_RETOOLED
        prepareJool &= ParallaxSettings.Get("SOE_PARALLAX_JOOL_PREPARE") == "1";
        prepareGalaxy &= ParallaxSettings.Get("SOE_PARALLAX_STOCK_SKYBOX") == "1";
        bool stockReplacement = ParallaxSettings.Get("SOE_PARALLAX_STOCK_REPLACEMENT") == "1";
        Debug.Log("[KOE Parallax] Retooled profile | distantMips=" +
            (ParallaxSettings.Get("SOE_PARALLAX_DISTANT_MIPS") != null) +
            " scatterResidency=" + ParallaxSettings.Get("SOE_PARALLAX_SCATTER_RESIDENCY") +
            " shaderPrewarm=" + ParallaxSettings.Get("SOE_PARALLAX_SCATTER_SHADER_PREWARM") +
            " biomePrewarm=" + ParallaxSettings.Get("SOE_PARALLAX_SCATTER_BIOME_PREWARM") +
            " sharedMeshes=" + ParallaxSettings.Get("SOE_PARALLAX_SHARED_SCATTER_MESHES") +
            " uvPool=" + ParallaxSettings.Get("SOE_PARALLAX_UV_POOL_LIMIT") +
            " skybox=" + prepareGalaxy + " jool=" + prepareJool + " stockReplacement=" + stockReplacement);
#endif
        if (prepareJool)
            release.jool = Task.Run(() => PrepareJool(directory, data));
        if (prepareGalaxy)
            release.stockGalaxy = Task.Run(() => StockGalaxyCubemap.PrepareStockPack(data, directory, galaxyManifest));
#if KOE_RETOOLED_STABLE_SKYBOX
        var hdrManifest = Path.Combine(directory, "stock-galaxy-hdr.tsv");
        if (prepareGalaxy && File.Exists(hdrManifest))
            release.stockGalaxyHdr = release.stockGalaxy.ContinueWith(_ =>
                StockGalaxyCubemap.PrepareStockPack(data, directory, hdrManifest, true), TaskScheduler.Default);
#endif
        host.AddComponent<SoeSharedScatterMeshesBootstrap>();
        host.AddComponent<SoeStockGasGiantMaterialSlots>();
        release.StartCoroutine(release.WaitForMainMenu());
#if KOE_SHARED_STOCK
#if KOE_RETOOLED
        if (stockReplacement)
#endif
        {
            try { ParallaxStockTextureIntegration.Register(); }
            catch (Exception error) { Debug.LogError("[KOE Parallax Stock Adapter] " + error); }
        }
#endif
        Debug.Log("[SOE Parallax] Texture and scatter memory enabled");
    }

    static ParallaxBundleSource[] ReadBundles(string directory, string gameData, List<string> warnings, bool verifyEdits)
    {
        var paths = ReadIndex(directory, "bundles.tsv") ?? new string[0];
        var input = new ParallaxBundleSource[paths.Length];
        for (int i = 0; i < paths.Length; i++)
        {
            try
            {
                var path = Path.GetFullPath(Path.Combine(gameData, paths[i]));
                if (!path.StartsWith(gameData + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Bundle is outside GameData");
#if KOE_RETOOLED
                const string recipeExtension = ".koedata";
#else
                const string recipeExtension = ".bin";
#endif
                var source = new ParallaxBundleSource(path, Path.Combine(directory, "bundle-" + i + recipeExtension));
                source.Verify(verifyEdits);
                input[i] = source;
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is InvalidDataException ||
                      error is UnauthorizedAccessException || error is ArgumentException)) throw;
                warnings.Add("[SOE Parallax] Original bundle: " + paths[i] + " (" + error.Message + ")");
            }
        }
        return input;
    }

    static string[] ReadIndex(string directory, string name)
    {
        try { return File.ReadAllLines(Path.Combine(directory, name)); }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException)) throw;
            Debug.LogWarning("[SOE Parallax] " + name + " unavailable: " + error.Message);
            return null;
        }
    }

    internal static string CacheDirectory(string directory)
    {
#if KOE_RETOOLED
        return Path.Combine(KSPUtil.ApplicationRootPath, "PluginData", "KerbalOverEngineering", "Retooled-Parallax");
#else
        return Path.Combine(directory, "Cache");
#endif
    }

    static void InstallBundleRoute(string directory, ParallaxBundleSource[] input)
    {
        var harmony = new Harmony(Owner);
        try
        {
            var iterate = AccessTools.EnumeratorMoveNext(AccessTools.DeclaredMethod(typeof(TextureLoader),
                "DoLoadAssetBundleInner"));
            if (iterate == null)
                throw new MissingMethodException("TextureLoader.DoLoadAssetBundleInner");
            var existing = Harmony.GetPatchInfo(iterate);
            if (existing != null && existing.Transpilers.Count != 0)
                throw new InvalidOperationException("Another mod changes the texture-loader route");
            var cache = CacheDirectory(directory);
            Directory.CreateDirectory(cache);
            harmony.Patch(iterate, transpiler: new HarmonyMethod(typeof(SoeParallaxRelease), "RouteBundle"));
            foreach (var source in input)
                if (source != null && !bundleFiles.ContainsKey(source.Path))
                    bundleFiles.Add(source.Path, Task.Run(() => source.PrepareFile(cache)));
#if KOE_RETOOLED
            Debug.Log("[KOE Parallax] Render-only cache route active for " + bundleFiles.Count + " archives");
#endif
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(Owner);
            bundleFiles.Clear();
            Debug.LogWarning("[SOE Parallax] Render-only route unavailable: " + error.Message);
        }
    }

    static bool ToolbarReady()
    {
        return HighLogic.Skin != null && GameDatabase.Instance != null && ApplicationLauncher.Instance != null;
    }

    static bool WaitForToolbar(Parallax.ToolbarMenu __instance)
    {
        if (ToolbarReady()) return true;
        __instance.StartCoroutine(StartToolbarWhenReady(__instance));
        return false;
    }

    static IEnumerator StartToolbarWhenReady(Parallax.ToolbarMenu toolbar)
    {
        while (toolbar != null && !ToolbarReady()) yield return null;
        if (toolbar != null) toolbarStart.Invoke(toolbar, null);
    }

    IEnumerator WaitForMainMenu()
    {
        while (HighLogic.LoadedScene < GameScenes.MAINMENU || jool != null && !jool.IsCompleted)
            yield return null;
        if (jool != null)
        {
            if (jool.IsFaulted) Debug.LogException(jool.Exception);
            else ParallaxSettings.JoolRgba = jool.Result;
            jool = null;
        }
        if (stockGalaxy != null)
        {
            while (!stockGalaxy.IsCompleted)
                yield return null;
            if (stockGalaxy.IsFaulted) Debug.LogException(stockGalaxy.Exception);
            else StockGalaxyCubemap.PreparedPack = stockGalaxy.Result;
            stockGalaxy = null;
        }
#if KOE_RETOOLED_STABLE_SKYBOX
        if (stockGalaxyHdr != null)
        {
            while (!stockGalaxyHdr.IsCompleted)
                yield return null;
            if (stockGalaxyHdr.IsFaulted) Debug.LogException(stockGalaxyHdr.Exception);
            else StockGalaxyCubemap.PreparedHdrPack = stockGalaxyHdr.Result;
            stockGalaxyHdr = null;
        }
#endif
        gameObject.AddComponent<SoeScatterResidency>();
    }

    static IEnumerable<CodeInstruction> RouteBundle(IEnumerable<CodeInstruction> instructions)
    {
        var originalLoad = AccessTools.DeclaredMethod(typeof(AssetBundle), "LoadFromFileAsync", new[] { typeof(string) });
        var replacement = AccessTools.DeclaredMethod(typeof(SoeParallaxRelease), "LoadBundle");
        var code = instructions.ToList();
        int at = code.FindIndex(item => item.Calls(originalLoad));
        if (at < 0 || code.Count(item => item.Calls(originalLoad)) != 1)
            throw new InvalidOperationException("Unexpected texture loader bundle call");
        code[at].operand = replacement;
        return code;
    }

    static AssetBundleCreateRequest LoadBundle(string path)
    {
        Task<string> cache;
        if (!bundleFiles.TryGetValue(Path.GetFullPath(path), out cache))
            return AssetBundle.LoadFromFileAsync(path);
        try
        {
            string cached = cache.GetAwaiter().GetResult();
            Debug.Log("[SOE Parallax] Render-only bundle from file: " + Path.GetFileName(path));
            return AssetBundle.LoadFromFileAsync(cached);
        }
        catch (Exception error)
        {
            Debug.LogWarning("[SOE Parallax] Original bundle: " + Path.GetFileName(path) + " (" + error.Message + ")");
            return AssetBundle.LoadFromFileAsync(path);
        }
    }

    internal static byte[][] ReadMips(int start, int count)
    {
        var payloads = new byte[count][];
        var inputs = new FileStream[ordered.Length];
        var buffers = new ParallaxBundleSource.BlockBuffers();
        try
        {
            for (int i = 0; i < count; i++)
            {
                string[] row = mipRanges[start + i].Split('\t');
                int bundle = int.Parse(row[0], CultureInfo.InvariantCulture);
                long offset = long.Parse(row[1], CultureInfo.InvariantCulture);
                int size = int.Parse(row[2], CultureInfo.InvariantCulture);
                if (bundle < 0 || bundle >= ordered.Length || offset < 0 || size < 1 || size > 32 * 1024 * 1024)
                    throw new InvalidDataException("Invalid Parallax mip source range");
                var source = ordered[bundle];
                if (source == null) continue;
                try
                {
                    if (inputs[bundle] == null) inputs[bundle] = File.OpenRead(source.Path);
                    var bytes = new byte[size];
                    source.CopyRange(inputs[bundle], offset, bytes, buffers);
                    payloads[i] = bytes;
                }
                catch (Exception error)
                {
                    if (!(error is IOException || error is InvalidDataException ||
                          error is UnauthorizedAccessException)) throw;
                    Debug.LogWarning("[SOE Parallax] Original mip in " + Path.GetFileName(source.Path) +
                        " at " + offset + ": " + error.Message);
                }
            }
        }
        finally
        {
            foreach (var input in inputs)
                if (input != null) input.Dispose();
        }
        return payloads;
    }

    static string PrepareJool(string directory, string stockData)
    {
        string[] row = File.ReadAllText(Path.Combine(directory, "jool.tsv")).Split('\t');
        string cache = CacheDirectory(directory);
        Directory.CreateDirectory(cache);
        var output = Path.Combine(cache, "jool-" + row[4] + ".rgba");
        var temporary = Path.Combine(cache, "jool-" + Guid.NewGuid().ToString("N") + ".tmp");
        long offset = long.Parse(row[1], CultureInfo.InvariantCulture);
        int length = int.Parse(row[2], CultureInfo.InvariantCulture);
        if (length <= 0 || length % 3 != 0 || offset < 0 || Path.GetFileName(row[0]) != row[0])
            throw new InvalidDataException("Invalid Jool texture range");
        if (File.Exists(output) && new FileInfo(output).Length == (long)length / 3 * 4)
            return output;

        try
        {
            var rgb = new byte[3 * 64 * 1024];
            var rgba = new byte[4 * 64 * 1024];
            using (var input = File.OpenRead(Path.Combine(stockData, row[0])))
            using (var target = File.Open(temporary, FileMode.CreateNew, FileAccess.Write))
            using (var originalHash = SHA256.Create())
            using (var expandedHash = SHA256.Create())
            {
                for (int remaining = length; remaining != 0;)
                {
                    int bytes = Math.Min(remaining, rgb.Length);
                    ParallaxBundleSource.ReadAt(input, offset, rgb, bytes);
                    originalHash.TransformBlock(rgb, 0, bytes, rgb, 0);
                    for (int i = 0, n = 0; i < bytes; i += 3)
                    {
                        rgba[n++] = rgb[i];
                        rgba[n++] = rgb[i + 1];
                        rgba[n++] = rgb[i + 2];
                        rgba[n++] = 255;
                    }
                    int expanded = bytes / 3 * 4;
                    expandedHash.TransformBlock(rgba, 0, expanded, rgba, 0);
                    target.Write(rgba, 0, expanded);
                    offset += bytes;
                    remaining -= bytes;
                }
                originalHash.TransformFinalBlock(rgb, 0, 0);
                expandedHash.TransformFinalBlock(rgba, 0, 0);
                if (Hex(originalHash.Hash) != row[3] || Hex(expandedHash.Hash) != row[4])
                    throw new InvalidDataException("Jool texture differs from the verified source");
            }
            if (File.Exists(output)) File.Replace(temporary, output, null);
            else File.Move(temporary, output);
            return output;
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    static string Hex(byte[] hash)
    {
        return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
    }
}
