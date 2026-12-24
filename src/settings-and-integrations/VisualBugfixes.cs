using System;
using System.IO;
using System.Runtime.InteropServices;
using Koe.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class VisualBugfixes : MonoBehaviour
    {
        private const string WetRecipe = "WetSurfaceSlopeFix.koepatch";
        private const string HorizonRecipe = "AtmosphereHorizonFix.koepatch";
        private static readonly string Directory = Path.Combine(StartupOptions.DataDirectory, "VisualBugfixes");
#if KOE_RETOOLED_CLOUD_VISUAL
        private static readonly string NativePath = Path.Combine(Directory, "SoeVisualBugfixes.koepayload");
#else
        private static readonly string NativePath = Path.Combine(Directory, "SoeVisualBugfixes.bin");
#endif
        private static string wetUnavailable, horizonUnavailable, initializationError;

        [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern IntPtr LoadLibraryExW(string path, IntPtr reserved, uint flags);
        [DllImport("kernel32", CharSet = CharSet.Ansi, ExactSpelling = true)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);
        [DllImport("kernel32", ExactSpelling = true)]
        private static extern bool FreeLibrary(IntPtr module);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        private delegate int Install(string wet, string horizon);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void ReadCounters([Out] long[] values);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate void SetGlWetSlope(int enabled);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate ulong CountGlReplacements();

        private ReadCounters counters;
        private UnixNativeLibrary glModule;
        private CountGlReplacements glWetReplacements, glHorizonReplacements;

        internal static string UnavailableReason(string key)
        {
            return (key == StartupOptions.WetTrees ? wetUnavailable : horizonUnavailable) ?? initializationError;
        }

        private static string Check(string assembly, string mod, string recipe)
        {
            if (!StartupOptions.AssemblyInstalled(assembly)) return "Requires " + mod + ".";
            if (Application.platform != RuntimePlatform.WindowsPlayer || IntPtr.Size != 8 ||
                SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
                return "Requires Windows x64 and Direct3D 11.";
            if (!File.Exists(NativePath) || !File.Exists(Path.Combine(Directory, recipe)))
                return "The SOE shader patch is missing.";
            return null;
        }

        private void Awake()
        {
#if KOE_RETOOLED_CLOUD_VISUAL
            if (!StartupOptions.IsSupported)
            {
                StartupOptions.Disarm(this);
                return;
            }
#endif
            if ((Application.platform == RuntimePlatform.LinuxPlayer || Application.platform == RuntimePlatform.OSXPlayer) &&
                SystemInfo.graphicsDeviceType == GraphicsDeviceType.OpenGLCore)
            {
                OpenGlAwake();
                return;
            }
            wetUnavailable = Check("EVEManager", "Environmental Visual Enhancements", WetRecipe);
            if (wetUnavailable == null && !StartupOptions.AssemblyInstalled("Deferred"))
                wetUnavailable = "Requires Deferred for EVE wet surfaces.";
            horizonUnavailable = Check("Scatterer", "Scatterer", HorizonRecipe);
            bool wet = wetUnavailable == null && StartupOptions.Enabled(StartupOptions.WetTrees);
            bool horizon = horizonUnavailable == null && StartupOptions.Enabled(StartupOptions.HorizonSeam);
            if (!wet && !horizon)
            {
                StartupOptions.Disarm(this);
                return;
            }

            IntPtr module = IntPtr.Zero;
            bool installed = false;
            try
            {
                const uint LoadLibrarySearchFlags = 0x00000100 | 0x00001000;
                module = LoadLibraryExW(NativePath, IntPtr.Zero, LoadLibrarySearchFlags);
                if (module == IntPtr.Zero)
                    throw new InvalidOperationException("Native loader error " + Marshal.GetLastWin32Error());

                var install = (Install)Marshal.GetDelegateForFunctionPointer(
                    GetProcAddress(module, "InstallSoeVisualBugfixes"), typeof(Install));
                var read = (ReadCounters)Marshal.GetDelegateForFunctionPointer(
                    GetProcAddress(module, "ReadSoeVisualBugfixes"), typeof(ReadCounters));
                int result = install(wet ? Path.Combine(Directory, WetRecipe) : null,
                    horizon ? Path.Combine(Directory, HorizonRecipe) : null);
                if (result != 0) throw new InvalidOperationException("Shader patch setup returned " + result);

                installed = true;
                counters = read;
                DontDestroyOnLoad(this);
                Debug.Log("[SOE Bugfixes] Installed shader checks. Wet Trees=" + wet + ", Horizon Seam=" + horizon);
            }
            catch (Exception error)
            {
                initializationError = "Could not initialize the SOE shader patch.";
                Debug.LogWarning("[SOE Bugfixes] " + error.Message);
                StartupOptions.Disarm(this);
            }
            finally
            {
                if (!installed && module != IntPtr.Zero) FreeLibrary(module);
            }
        }

        private void OpenGlAwake()
        {
            if (!StartupOptions.AssemblyInstalled("EVEManager") || !StartupOptions.AssemblyInstalled("Deferred"))
                wetUnavailable = "Requires Environmental Visual Enhancements and Deferred.";
            if (!StartupOptions.AssemblyInstalled("Scatterer"))
                horizonUnavailable = "Requires Scatterer.";
            if (wetUnavailable != null && horizonUnavailable != null)
            {
                StartupOptions.Disarm(this);
                return;
            }
            try
            {
                glModule = UnixNativeLibrary.OpenLoaded(Environment.GetEnvironmentVariable("KOE_GL_ADAPTER"),
                    Application.platform == RuntimePlatform.OSXPlayer);
                if (glModule == null) throw new NotSupportedException("Launch through the KOE OpenGL adapter.");
                var wetToggle = glModule.Export<SetGlWetSlope>("KoeEnableGlWetSlope");
                var horizonToggle = glModule.Export<SetGlWetSlope>("KoeEnableGlHorizonSeam");
                glWetReplacements = glModule.Export<CountGlReplacements>("KoeGlWetSlopeReplacements");
                glHorizonReplacements = glModule.Export<CountGlReplacements>("KoeGlHorizonReplacements");
                bool wet = wetUnavailable == null && StartupOptions.Enabled(StartupOptions.WetTrees);
                bool horizon = horizonUnavailable == null && StartupOptions.Enabled(StartupOptions.HorizonSeam);
                wetToggle(wet ? 1 : 0);
                horizonToggle(horizon ? 1 : 0);
                DontDestroyOnLoad(this);
                Debug.Log("[KOE Bugfixes] OpenGL adapter attached. Wet Trees=" + wet + ", Horizon Seam=" + horizon);
            }
            catch (Exception error)
            {
                if (glModule != null) glModule.Dispose();
                glWetReplacements = null;
                glHorizonReplacements = null;
                glModule = null;
                initializationError = error.Message;
                StartupOptions.Disarm(this);
            }
        }

        private void OnApplicationQuit()
        {
            if (glModule != null)
            {
                Debug.Log("[KOE Bugfixes] OpenGL shader replacements. Wet Trees=" + glWetReplacements() +
                    ", Horizon Seam=" + glHorizonReplacements());
                glModule.Dispose();
                glModule = null;
            }
            if (counters == null) return;
            var values = new long[4];
            counters(values);
            Debug.Log("[SOE Bugfixes] Replacements: Wet Trees=" + values[0] + ", Horizon Seam=" + values[1] +
                "; rejected: Wet Trees=" + values[2] + ", Horizon Seam=" + values[3]);
        }
    }
}
