using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using Expansions;
using HarmonyLib;
using UnityEngine;
using Debug = UnityEngine.Debug;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class StockDlcFileLoad : MonoBehaviour
{
    private const string Owner = "stockoverengineering.dlc-file-load";
    private const string LogPrefix = "[SOE DLC File] ";
    private const double CacheWaitSeconds = 1.25;
    private static readonly Guid ReviewedBuild = new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba");
    private static readonly HashSet<string> ReviewedStockBundles = new HashSet<string>(StringComparer.Ordinal)
    {
        "3ff5fe590f6bc5c0baef26e251cedcd5",
        "641943d8d20d73e7f3690311bf3a2fd0",
        "1d11b347256d4635a9cb2e4a8c12fe3a"
    };
    private static readonly Dictionary<string, DlcCacheFix.CacheStore> CompatibleStores =
        new Dictionary<string, DlcCacheFix.CacheStore>(StringComparer.Ordinal);
    [ThreadStatic]
    private static bool checkingCompatibleCache;
    private static string expansionRoot;
    private static string cacheRoot;
    private static string enginePrefix;

    private void Awake()
    {
        var harmony = new Harmony(Owner);
        try
        {
            if (Environment.GetEnvironmentVariable("SOE_DLC_FILE_LOAD") == "0") return;
            if (!SoeCommunityOwnership.Available("Stock.DlcFileLoad")) return;
            if (typeof(BundleLoader).Module.ModuleVersionId != ReviewedBuild)
                throw new NotSupportedException("Unreviewed DLC loader build");
            var loader = AccessTools.DeclaredMethod(typeof(BundleLoader), "LoadAssetBundle",
                new[] { typeof(string), typeof(string) });
            if (loader == null || loader.ReturnType != typeof(IEnumerator) || Harmony.GetPatchInfo(loader) != null)
                throw new NotSupportedException("DLC enumerator is unavailable or already patched");
            var resolve = AccessTools.DeclaredMethod(typeof(DlcCacheFix.CacheStore), "Resolve",
                new[] { typeof(string), typeof(string).MakeByRefType() });
            if (resolve == null || resolve.ReturnType != typeof(bool) || Harmony.GetPatchInfo(resolve) != null)
                throw new NotSupportedException("DLC cache lookup is unavailable or already patched");
            expansionRoot = Path.GetFullPath(Path.Combine(KSPUtil.ApplicationRootPath, "GameData/SquadExpansion"));
            cacheRoot = Path.GetFullPath(Path.Combine(KSPUtil.ApplicationRootPath, "KerbalOverEngineering-cache/DLC-LZ4-v2"));
            enginePrefix = Application.unityVersion + "|mods=";
            harmony.Patch(resolve, postfix: new HarmonyMethod(typeof(StockDlcFileLoad), "ReuseExactCache"));
            harmony.Patch(loader,
                postfix: new HarmonyMethod(typeof(StockDlcFileLoad), "WrapLocalBundle"));
            Debug.Log(LogPrefix + "installed");
        }
        catch (Exception e)
        {
            harmony.UnpatchAll(Owner);
            Debug.LogWarning(LogPrefix + e.Message);
        }
        finally { Destroy(this); }
    }

    private static void ReuseExactCache(DlcCacheFix.CacheStore __instance, string __0, ref string __1, ref bool __result)
    {
        if (__result || checkingCompatibleCache || !ReviewedStockBundles.Contains(__0) ||
            !String.Equals(__instance.Root, cacheRoot, StringComparison.OrdinalIgnoreCase)) return;
        checkingCompatibleCache = true;
        try
        {
            var manifest = new FileInfo(__instance.BundlePath(__0) + ".manifest");
            if (!manifest.Exists || manifest.Length > 4096) return;
            var lines = File.ReadAllLines(manifest.FullName);
            if (lines.Length != 5 || lines[1] == __instance.Engine || lines[2] != __0 ||
                !lines[1].StartsWith(enginePrefix, StringComparison.Ordinal) ||
                lines[1].Length != enginePrefix.Length + 64) return;
            DlcCacheFix.CacheStore compatible;
            lock (CompatibleStores)
            {
                if (!CompatibleStores.TryGetValue(lines[1], out compatible))
                {
                    compatible = new DlcCacheFix.CacheStore(cacheRoot, lines[1]);
                    CompatibleStores.Add(lines[1], compatible);
                }
            }
            // The existing resolver still verifies the original key and cached file SHA-256.
            string path;
            if (compatible.TryResolve(__0, out path))
            {
                __1 = path;
                __result = true;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        finally { checkingCompatibleCache = false; }
    }

    internal static void WrapLocalBundle(string __0, string __1, ref IEnumerator __result)
    {
        var source = FindSource(__0, __1);
        if (source != null && !BundleLoader.IsBundleLoaded(__0))
            __result = LoadLocalBundle(__result, __0, __1 + __0, source);
    }

    private static string FindSource(string bundleName, string folder)
    {
        string expansion;
        switch (bundleName)
        {
            case "makinghistory_assets":
            case "makinghistory_scene": expansion = "MakingHistory"; break;
            case "serenity_assets": expansion = "Serenity"; break;
            default: return null;
        }
        var expected = Path.Combine(expansionRoot, expansion, "AssetBundles", bundleName);
        Uri url;
        if (!Uri.TryCreate(folder + bundleName, UriKind.Absolute, out url) || !url.IsFile ||
            url.IsUnc || url.Query.Length != 0 || url.Fragment.Length != 0) return null;
        return String.Equals(Path.GetFullPath(url.LocalPath), expected, StringComparison.OrdinalIgnoreCase)
            && File.Exists(expected) ? expected : null;
    }

    private static FileStream VerifySource(string path, out byte[] hash)
    {
        hash = null;
        FileStream file = null;
        try
        {
            file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 256 * 1024,
                FileOptions.SequentialScan);
            using (var md5 = MD5.Create()) hash = md5.ComputeHash(file);
            return file;
        }
        catch (Exception error)
        {
            if (file != null) file.Dispose();
            if (!(error is IOException || error is UnauthorizedAccessException || error is CryptographicException))
                throw;
            Debug.LogWarning(LogPrefix + Path.GetFileName(path) + " source unavailable. " + error.Message);
            return null;
        }
    }

    private static AssetBundleCreateRequest OpenBundle(string file)
    {
        try { return AssetBundle.LoadFromFileAsync(file); }
        catch (UnityException error)
        {
            Debug.LogWarning(LogPrefix + Path.GetFileName(file) + " file open failed. " + error.Message);
            return null;
        }
    }

    private static FileStream OpenPreparedCache(byte[] hash)
    {
        var preparation = DlcCacheFix.Patch.Preparation;
        if (preparation == null || !preparation.IsCompleted || preparation.IsFaulted) return null;
        var store = DlcCacheFix.Patch.Store;
        if (store == null) return null;
        var key = DlcCacheFix.CacheStore.Hex(hash);
        string path;
        if (!store.TryResolve(key, out path)) return null;
        FileStream cache;
        try { cache = File.OpenRead(path); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        string resolved;
        try
        {
            if (store.TryResolve(key, out resolved) && String.Equals(path, resolved, StringComparison.OrdinalIgnoreCase))
                return cache;
        }
        catch (Exception)
        {
            cache.Dispose();
            throw;
        }
        cache.Dispose();
        return null;
    }

    private static IEnumerator LoadLocalBundle(IEnumerator original, string name, string originalUrl, string source)
    {
        if (BundleLoader.IsBundleLoaded(name))
        {
            Debug.Log(name + " already loaded - skipping...");
            yield break;
        }
        var started = Stopwatch.GetTimestamp();
        byte[] hash;
        AssetBundle bundle = null;
        long fileBytes = 0;
        bool fromCache = false;
        using (var file = VerifySource(source, out hash))
        {
            if (file != null)
            {
                fileBytes = file.Length;
                var prepared = OpenPreparedCache(hash);
                var waitStart = Stopwatch.GetTimestamp();
                var cacheDeadline = waitStart + (long)(CacheWaitSeconds * Stopwatch.Frequency);
                while (prepared == null && DlcCacheFix.CacheBuilder.Running &&
                    Stopwatch.GetTimestamp() < cacheDeadline)
                {
                    yield return null;
                    prepared = OpenPreparedCache(hash);
                }
                using (var cache = prepared)
                {
                    if (cache != null)
                    {
                        var request = OpenBundle(cache.Name);
                        if (request != null)
                        {
                            yield return request;
                            bundle = request.assetBundle;
                            fromCache = bundle != null;
                        }
                    }
                }
                if (!fromCache)
                {
                    Debug.Log(LogPrefix + name + " opening source after " +
                        ((Stopwatch.GetTimestamp() - waitStart) * 1000d / Stopwatch.Frequency).ToString("F1") +
                        " ms, builder_running=" + DlcCacheFix.CacheBuilder.Running);
                    var request = OpenBundle(source);
                    if (request != null)
                    {
                        yield return request;
                        bundle = request.assetBundle;
                    }
                }
            }
        }
        if (bundle == null)
        {
            Debug.LogWarning(LogPrefix + name + " falling back to the original loader");
            yield return original;
            yield break;
        }

        string[] assets = bundle.GetAllAssetNames();
        string[] scenes = bundle.GetAllScenePaths();
        Register(assets, name, false);
        Register(scenes, name, true);
        BundleLoader.loadedBundles.Add(bundle.name, new BundleLoader.ABInfo(bundle, originalUrl, hash));
        Debug.Log(LogPrefix + name + " bytes=" + fileBytes + " assets=" + assets.Length + " scenes=" + scenes.Length +
            " mode=" + (fromCache ? "lz4" : "source") + " md5=" + DlcCacheFix.CacheStore.Hex(hash) +
            " ms=" + ((Stopwatch.GetTimestamp() - started) * 1000d / Stopwatch.Frequency).ToString("F1"));
    }

    private static void Register(string[] entries, string name, bool scenes)
    {
        if (entries.Length != 0) Debug.Log(scenes ? "Scenes:" : "Assets:");
        foreach (var entry in entries)
        {
            Debug.Log(Path.GetFileName(entry));
            BundleLoader.loadedAssets.Add(entry, new BundleLoader.ABAssetInfo(entry, name, scenes));
        }
    }
}
