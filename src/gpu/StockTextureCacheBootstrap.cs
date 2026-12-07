using System;
using System.Collections;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed partial class StockTextureCacheBootstrap : MonoBehaviour
{
    private const int Pending = unchecked((int)0x8000000A);
    private const int StatsLength = 27;
    private const string LogPrefix = "[SOE TextureCache] ";
    private IntPtr renderEvent;
    private ReadStats readStats;
    private bool trimming;
    private bool prepareAtMenu;
    private bool rehomeFonts;
    private bool trimDriver;
    private bool trimAtFirstFlight;
    private bool trimRestoredTextures;

    [Flags]
    private enum AssetProfiles
    {
        Stock = 0,
        Community = 1,
        Waterfall = 2,
        ExactParallax = 4
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr LoadLibraryW(string path);
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private delegate int Prepare(IntPtr texture, string catalog, string archive);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private delegate int PrepareWorkers(IntPtr texture, string catalog, string archive, string workerCatalog);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int VerifyBoot(IntPtr texture);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr RenderCallback();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ReadStats([Out, MarshalAs(UnmanagedType.LPArray, SizeConst = StatsLength)] int[] stats, uint count);

    private static T Export<T>(IntPtr module, string name) where T : class
    {
        var symbol = GetProcAddress(module, name);
        if (symbol == IntPtr.Zero) throw new MissingMethodException(name);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(symbol, typeof(T));
    }

    private static bool Enabled(string variable, bool defaultValue)
    {
        var value = Environment.GetEnvironmentVariable(variable);
        return value == null ? defaultValue : value == "1";
    }

    private static string FindBlacklistedMod(string gameData, string blacklist)
    {
        if (!File.Exists(blacklist)) return null;
        var invalid = Path.GetInvalidFileNameChars();
        foreach (string line in File.ReadLines(blacklist))
        {
            string name = line.Trim();
            if (name.Length == 0 || name[0] == '#' || name == "." || name == ".." ||
                name.EndsWith(".", StringComparison.Ordinal) || name.IndexOfAny(invalid) >= 0 ||
                name.IndexOf('/') >= 0 || name.IndexOf('\\') >= 0)
                continue;
            string path = Path.Combine(gameData, name);
            if (Directory.Exists(path) || File.Exists(path)) return name;
        }
        return null;
    }

    private static AssetProfiles SelectAssetProfiles(string gameData, bool allowParallax)
    {
        var profiles = AssetProfiles.Stock;
        if (Directory.Exists(Path.Combine(gameData, "KSPCommunityFixes")))
            profiles |= AssetProfiles.Community;
        if (allowParallax && Directory.Exists(Path.Combine(gameData, "ParallaxContinued")))
            profiles |= AssetProfiles.ExactParallax;
#if SOE_WATERFALL_CATALOG
        if (Directory.Exists(Path.Combine(gameData, "Waterfall")))
            profiles |= AssetProfiles.Waterfall;
#endif
        return profiles;
    }

    private void Awake()
    {
        var library = Environment.GetEnvironmentVariable("SOE_NATIVE_TEXTURE_CACHE_LIBRARY");
        bool standardLaunch = String.IsNullOrEmpty(library);
        if (standardLaunch)
            library = Path.Combine(KSPUtil.ApplicationRootPath,
                "GameData/StockOverEngineering/PluginData/SoeTextureCacheD3D11.dll");
        try
        {
            prepareAtMenu = Enabled("SOE_CACHE_PREPARE_AT_MENU", standardLaunch);
            rehomeFonts = Enabled("SOE_CACHE_REHOME_FONTS", standardLaunch);
            trimDriver = prepareAtMenu && Enabled("SOE_CACHE_TRIM_DRIVER", standardLaunch);
            trimAtFirstFlight = trimDriver && Enabled("SOE_CACHE_TRIM_FIRST_FLIGHT", standardLaunch);
            trimRestoredTextures = trimAtFirstFlight && Enabled("SOE_CACHE_RETRIM_TEXTURES", standardLaunch);
            if (Application.platform != RuntimePlatform.WindowsPlayer || IntPtr.Size != 8 ||
                SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
            {
                Debug.Log(LogPrefix + "The texture cache requires Windows x64 and Direct3D 11.");
                Destroy(this);
                return;
            }
            var gameData = Path.Combine(KSPUtil.ApplicationRootPath, "GameData");
            var blacklist = Path.Combine(gameData, "StockOverEngineering", "PluginData", "texture-cache-blacklist.txt");
            string blocked = null;
            try { blocked = FindBlacklistedMod(gameData, blacklist); }
            catch (IOException error) { Debug.LogWarning(LogPrefix + "Blacklist read failed: " + error.Message); }
            catch (UnauthorizedAccessException error) { Debug.LogWarning(LogPrefix + "Blacklist read failed: " + error.Message); }
            if (blocked != null)
            {
                Debug.Log(LogPrefix + "Cache disabled by blacklist entry: " + blocked);
                Destroy(this);
                return;
            }
            var profiles = SelectAssetProfiles(gameData, Enabled("SOE_CACHE_PARALLAX_EXACT", false));
            bool community = (profiles & AssetProfiles.Community) != 0;
            bool exactParallax = (profiles & AssetProfiles.ExactParallax) != 0;
            bool reviewedWaterfall = (profiles & AssetProfiles.Waterfall) != 0;
            bool exactWaterfall = false;
            bool exactStockAudit = false;
#if SOE_VRAM_ATTRIBUTION
            exactStockAudit = !community && !exactParallax && Enabled("SOE_VRAM_EXACT_STOCK_CONTROL", false);
            if (exactStockAudit) rehomeFonts = false;
#endif
#if SOE_WATERFALL_CATALOG
#if !SOE_WATERFALL_STANDARD
            if (reviewedWaterfall)
            {
                exactWaterfall = true;
                rehomeFonts = false;
            }
#endif
#endif
            if (community)
            {
                // Keep this compatibility path limited to the native texture cache.
                rehomeFonts = false;
            }
            if (exactParallax)
            {
                rehomeFonts = trimDriver = trimAtFirstFlight = trimRestoredTextures = false;
            }
            if (community)
                Debug.Log(LogPrefix + "KSPCF detected; using the native texture cache.");
            if (exactParallax)
                Debug.Log(LogPrefix + "Parallax stack detected; exact stock catalog admission enabled.");
            if (reviewedWaterfall)
                Debug.Log(LogPrefix + (exactWaterfall
                    ? "Waterfall detected; exact stock texture catalog enabled."
                    : "Waterfall detected; standard stock texture cache enabled."));
            if (exactStockAudit)
                Debug.Log(LogPrefix + "Stock diagnostic; exact stock texture catalog enabled.");
            var module = LoadLibraryW(Path.GetFullPath(library));
            if (module == IntPtr.Zero) throw new DllNotFoundException(library);
            var catalog = Path.Combine(Path.GetDirectoryName(library), "stock-render-texture-catalog.tsv");
            var archive = Path.Combine(Path.GetTempPath(), "soe-mips-" + Guid.NewGuid().ToString("N") + ".tmp");
            bool workers = Enabled("SOE_CACHE_WORKER_ASSETS", standardLaunch);
            bool boot = Environment.GetEnvironmentVariable("SOE_CACHE_BOOT_ASSETS") == "1";
            readStats = Export<ReadStats>(module, "SoeReadStockTextureCache");
            renderEvent = Export<RenderCallback>(module, "SoeStockTextureCacheEvent")();
            if (renderEvent == IntPtr.Zero) throw new InvalidOperationException("Missing texture-cache render event.");
            var sentinel = new Texture2D(4, 4, TextureFormat.RGBA32, false, true);
            try
            {
                sentinel.Apply(false, true);
                var texture = sentinel.GetNativeTexturePtr();
                if (exactParallax || exactWaterfall || exactStockAudit)
                {
                    var workerCatalog = Path.Combine(Path.GetDirectoryName(library), "stock-worker-texture-catalog.tsv");
                    var prepare = Export<PrepareWorkers>(module, "SoePrepareExactStockTextureCache");
                    Marshal.ThrowExceptionForHR(prepare(texture, catalog, archive, workerCatalog));
                }
                else if (boot)
                {
                    var verify = Export<VerifyBoot>(module, "SoeVerifyBootTextureCache");
                    Marshal.ThrowExceptionForHR(verify(texture));
                }
                else if (workers)
                {
                    var workerCatalog = Path.Combine(Path.GetDirectoryName(library), "stock-worker-texture-catalog.tsv");
                    var prepare = Export<PrepareWorkers>(module, "SoePrepareStockTextureCacheWithWorkerCatalog");
                    Marshal.ThrowExceptionForHR(prepare(texture, catalog, archive, workerCatalog));
                }
                else
                {
                    var prepare = Export<Prepare>(module, "SoePrepareStockTextureCache");
                    Marshal.ThrowExceptionForHR(prepare(texture, catalog, archive));
                }
                GL.IssuePluginEvent(renderEvent, 0);
            }
            finally { Object.Destroy(sentinel); }
            DontDestroyOnLoad(gameObject);
            GameEvents.onGameSceneLoadRequested.Add(EnterScene);
            if (trimAtFirstFlight) GameEvents.onFlightReady.Add(FirstFlight);
            if (Enabled("SOE_ORBIT_TEXTURE_RETRIM", standardLaunch))
                StartOrbitTextureCache(module);
            StartCoroutine(Report(false));
        }
        catch (Exception error)
        {
            Debug.LogWarning(LogPrefix + error.Message);
            Destroy(this);
        }
    }

    private void EnterScene(GameScenes scene)
    {
        if (orbitCache == this && trimming) GL.IssuePluginEvent(renderEvent, 6);
        if (scene != (prepareAtMenu ? GameScenes.MAINMENU : GameScenes.FLIGHT) || trimming) return;
        trimming = true;
        if (rehomeFonts)
        {
            try { StockFontTextureRehome.Apply(); }
            catch (Exception error) { Debug.LogWarning(LogPrefix + "Font storage: " + error.Message); }
        }
        GL.IssuePluginEvent(renderEvent, trimDriver ? 2 : 1);
        StartCoroutine(Report(true));
    }

    private IEnumerator Report(bool trimmed)
    {
        var stats = new int[StatsLength];
        var retryDelay = trimmed ? new WaitForSecondsRealtime(0.1f) : null;
        while (readStats(stats, StatsLength) >= 0)
        {
            if (stats[trimmed ? 1 : 0] != Pending)
            {
                Debug.Log(LogPrefix + "install=" + stats[0] + " trim=" + stats[1] + " admitted=" + stats[2] +
                    " released=" + stats[3] + " deferred=" + stats[4] + " calls=" + stats[5] +
                    " supported=" + stats[6] + " renderer=" + stats[7] + " shapes=" + stats[8] +
                    " digests=" + stats[9] + " unknown_routes=" + stats[10] + " create_error=" + stats[11] +
                    " route_tables=" + stats[12] + " snapshot_ms=" + stats[13] +
                    " worker_matches=" + stats[14] + " worker_admitted=" + stats[15] +
                    " alpha_released=" + stats[16] + " driver_trim=" + stats[17] +
                    " driver_trim_before_mib=" + stats[18] + " driver_trim_after_mib=" + stats[19] +
                    " boot_matches=" + stats[24] + " boot_admitted=" + stats[25] +
                    " blocked_thread_uses=" + stats[26]);
                yield break;
            }
            if (!trimmed)
            {
                yield return null;
                continue;
            }
            if (stats[0] < 0 && stats[0] != Pending) yield break;
            yield return retryDelay;
            if (readStats(stats, StatsLength) < 0) yield break;
            if (stats[0] == 0 && stats[1] == Pending)
                GL.IssuePluginEvent(renderEvent, trimDriver ? 2 : 1);
        }
    }

    private void FirstFlight()
    {
        GameEvents.onFlightReady.Remove(FirstFlight);
        StartCoroutine(TrimAfterFirstFrame());
    }

    private IEnumerator TrimAfterFirstFrame()
    {
        yield return new WaitForEndOfFrame();
        var stats = new int[StatsLength];
        bool requested = false;
        while (readStats(stats, StatsLength) >= 0)
        {
            if (stats[0] < 0 && stats[0] != Pending) yield break;
            if (stats[1] == Pending)
            {
                yield return null;
                continue;
            }
            if (stats[1] != 0) yield break;
            if (!requested)
            {
                GL.IssuePluginEvent(renderEvent, trimRestoredTextures ? 4 : 3);
                requested = true;
            }
            else if (stats[20] != Pending)
            {
                Debug.Log(LogPrefix + "flight_driver_trim=" + stats[20] +
                    " trim_before_mib=" + stats[21] + " trim_after_mib=" + stats[22] +
                    " reevicted=" + stats[23]);
                yield break;
            }
            yield return null;
        }
    }

    private void OnDestroy()
    {
        if (renderEvent != IntPtr.Zero) GameEvents.onGameSceneLoadRequested.Remove(EnterScene);
        if (trimAtFirstFlight) GameEvents.onFlightReady.Remove(FirstFlight);
        StopOrbitTextureCache();
    }
}
