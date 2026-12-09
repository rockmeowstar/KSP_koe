using System;
using System.Collections;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace Koe.Retooled
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class RetooledTextureCache : MonoBehaviour
    {
        const string Log = "[KOE Retooled D3D11 Cache] ";
        const int Pending = unchecked((int)0x8000000A);
        const int StatCount = 29;
        internal static bool StartupComplete { get; private set; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern IntPtr LoadLibraryW(string path);

        [DllImport("kernel32.dll", ExactSpelling = true)]
        static extern IntPtr GetProcAddress(IntPtr module, string symbol);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        delegate int Prepare(IntPtr texture, string rendererCatalog, string archive, string workerCatalog);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate IntPtr RenderCallback();

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        delegate int ReadStats([Out, MarshalAs(UnmanagedType.LPArray, SizeConst = StatCount)] int[] stats, uint count);

        IEnumerator Start()
        {
            var startup = StartCache();
            try
            {
                while (startup.MoveNext())
                    yield return startup.Current;
            }
            finally
            {
                var disposable = startup as IDisposable;
                if (disposable != null) disposable.Dispose();
                StartupComplete = true;
            }
        }

        IEnumerator StartCache()
        {
#if KOE_RETOOLED_D3D11_OPT_IN
            if (Environment.GetEnvironmentVariable("KOE_RETOOLED_TILED_TEXTURE_CACHE") != "1")
                yield break;
#endif
            if (Application.platform != RuntimePlatform.WindowsPlayer || IntPtr.Size != 8 ||
                SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11 ||
                !RetooledRuntime.IsSupported(Versioning.version_major, Versioning.version_minor,
                    Application.unityVersion, AppDomain.CurrentDomain.GetAssemblies()) ||
                !RetooledRuntime.IsReviewedAssembly(typeof(Versioning).Assembly) ||
                !RetooledOptions.Enabled("loading"))
                yield break;

            ReadStats read;
            IntPtr callback;
            try { PrepareCache(out read, out callback); }
            catch (Exception error)
            {
                Debug.LogWarning(Log + error.GetBaseException().Message);
                yield break;
            }

            DontDestroyOnLoad(gameObject);
            GL.IssuePluginEvent(callback, 0);
            var stats = new int[StatCount];
            while (read(stats, StatCount) >= 0 && stats[0] == Pending)
                yield return null;
            if (stats[0] != 0)
            {
                Debug.LogWarning(Log + "Install status " + stats[0]);
                yield break;
            }
            Debug.Log(Log + "context protection active, previous=" + (stats[28] != 0));
            while (HighLogic.LoadedScene < GameScenes.MAINMENU)
                yield return null;

            // Trim can return pending while a worker finishes publishing a texture.
            // The render callback ignores any queued retry once trimming completes.
            do
            {
                GL.IssuePluginEvent(callback, 1);
                yield return null;
                if (read(stats, StatCount) < 0)
                    yield break;
            } while (stats[1] == Pending);
            Debug.Log(Log + "trim=" + stats[1] + " admitted=" + stats[2] + " released=" + stats[3] +
                      " workerMatches=" + stats[14] + " workerAdmitted=" + stats[15] +
                      " unknownRoutes=" + stats[10] + " snapshotMs=" + stats[13]);
        }

        static void PrepareCache(out ReadStats read, out IntPtr callback)
        {
            string plugins = Path.GetDirectoryName(typeof(RetooledTextureCache).Assembly.Location);
            string directory = Path.Combine(Path.GetDirectoryName(plugins), "PluginData", "StockD3D11");
            var module = LoadLibraryW(Path.Combine(directory, "SoeTextureCacheD3D11.dll"));
            if (module == IntPtr.Zero)
                throw new DllNotFoundException("SoeTextureCacheD3D11.dll");
            read = Bind<ReadStats>(module, "SoeReadStockTextureCache");
            callback = Bind<RenderCallback>(module, "SoeStockTextureCacheEvent")();
            if (callback == IntPtr.Zero)
                throw new InvalidOperationException("The Direct3D 11 render callback was unavailable.");

            var prepare = Bind<Prepare>(module, "SoePrepareExactStockTextureCache");
            var texture = new Texture2D(4, 4, TextureFormat.RGBA32, false, true);
            try
            {
                texture.Apply(false, true);
                IntPtr native = texture.GetNativeTexturePtr();
                Marshal.ThrowExceptionForHR(prepare(native,
                    Path.Combine(directory, "stock-render-texture-catalog.tsv"),
                    Path.Combine(Path.GetTempPath(), "koe-retooled-mips-" + Guid.NewGuid().ToString("N") + ".tmp"),
                    Path.Combine(directory, "stock-worker-texture-catalog.tsv")));
            }
            finally { Destroy(texture); }
        }

        static T Bind<T>(IntPtr module, string symbol) where T : class
        {
            IntPtr address = GetProcAddress(module, symbol);
            if (address == IntPtr.Zero)
                throw new MissingMethodException(symbol);
            return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
        }
    }
}
