using System;
#if KOE_RETOOLED_CLOUD_VISUAL
using System.IO;
#endif
using System.Linq;
using Koe.Retooled;
using UnityEngine;

#if KOE_RETOOLED_CLOUD_VISUAL
[assembly: KSPAssembly("KOE.Retooled.CloudVisual", 0, 17, 3)]
#else
[assembly: KSPAssembly("KOE.Retooled.Cloud", 0, 17, 3)]
#endif

namespace Soe.Menu
{
    internal static class StartupOptions
    {
#if KOE_RETOOLED_CLOUD_VISUAL
        internal const string WetTrees = "eve-wet-trees";
        internal const string HorizonSeam = "scatterer-horizon-seam";
        internal static readonly string DataDirectory = Path.Combine(
            Path.GetDirectoryName(Path.GetDirectoryName(typeof(StartupOptions).Assembly.Location)), "PluginData");
#else
        internal const string DeferredSsrCleanup = "deferred-ssr-cleanup";
        internal const string EveMappedDds = "eve-mapped-dds";
        internal const string EveCurveBake = "eve-curve-bake";
        internal const string ScattererMotionMatrices = "scatterer-motion-matrices";
        internal const string EveTargetLifetime = "eve-target-lifetime";
        internal const string EveAlphaNames = "eve-alpha-names";
        internal const string EveRenderTextureBacking = "eve-render-texture-backing";
#endif

        private static readonly Lazy<bool> Supported = new Lazy<bool>(IsReviewedRuntime);

        internal static bool Enabled(string key)
        {
            return Supported.Value && RetooledOptions.Enabled(key);
        }

        internal static bool IsSupported { get { return Supported.Value; } }

        internal static bool AssemblyInstalled(string name)
        {
            return AppDomain.CurrentDomain.GetAssemblies().Any(
                assembly => string.Equals(assembly.GetName().Name, name, StringComparison.OrdinalIgnoreCase));
        }

        internal static void Disarm(MonoBehaviour addon)
        {
            addon.enabled = false;
            UnityEngine.Object.Destroy(addon);
        }

        private static bool IsReviewedRuntime()
        {
            var supported = RetooledRuntime.IsSupportedVersion(Versioning.version_major,
                Versioning.version_minor, Application.unityVersion) &&
                Application.unityVersion == "6000.7.0b11" &&
                RetooledRuntime.IsReviewedManagedAssembly(typeof(Versioning).Assembly);
#if !KOE_RETOOLED_CLOUD_VISUAL
            if (supported) Debug.Log("[KOE Retooled Cloud] Managed patches enabled for compatible dependencies.");
#endif
            return supported;
        }
    }
}
