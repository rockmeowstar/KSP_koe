using System;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace Koe.Retooled
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class RetooledParallaxStartup : MonoBehaviour
    {
        private void Awake()
        {
            try { StartProfile(); }
            catch (Exception error) { Debug.LogError("[KOE Retooled] Parallax integration failed: " + error); }
            finally { Destroy(this); }
        }

        private static void StartProfile()
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            if (IntPtr.Size != 8 ||
                !DesktopGraphics.SupportsTextureUploads(Application.platform, SystemInfo.graphicsDeviceType) ||
                !RetooledRuntime.IsSupported(Versioning.version_major, Versioning.version_minor,
                    Application.unityVersion, assemblies))
                return;

            string plugins = Path.GetDirectoryName(typeof(RetooledParallaxStartup).Assembly.Location);
            string data = Path.Combine(Path.GetDirectoryName(plugins), "PluginData");
            string payload = Path.Combine(data, "Payloads", "KOE.Retooled.Parallax.dll.koepayload");
            if (!File.Exists(payload) || !RetooledOptions.Enabled("parallax-memory"))
                return;

            if (!Array.Exists(assemblies, assembly => assembly.GetName().Name == "ParallaxContinued"))
                return;
            string directory = Path.Combine(data, "Parallax");
            if (!RetooledRuntime.HasParallaxProfile(typeof(Versioning).Assembly, directory))
            {
                Debug.LogWarning("[KOE Retooled] Parallax memory requires the profile for KSP assembly " +
                    typeof(Versioning).Assembly.ManifestModule.ModuleVersionId + ".");
                return;
            }
            if (!RetooledRuntime.HasRetooledTextureLoader(assemblies))
            {
                Debug.LogWarning("[KOE Retooled] Parallax memory requires the Retooled build of KSPTextureLoader.");
                return;
            }

            var profile = Assembly.LoadFrom(payload).GetType("SoeParallaxRelease", true);
            profile.GetMethod("CheckCompatibility").Invoke(null, null);
            bool renderOnlyBundles = Application.platform == RuntimePlatform.WindowsPlayer &&
                Environment.GetEnvironmentVariable("KOE_RETOOLED_PARALLAX_RENDER_ONLY") == "1";
            profile.GetMethod("Start").Invoke(null, new object[] { directory, renderOnlyBundles });
        }

    }
}
