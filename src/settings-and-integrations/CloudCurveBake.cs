using System;
using System.Linq;
using EveCurveBakeFix;
using UnityEngine;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class CloudCurveBake : MonoBehaviour
    {
        internal static string UnavailableReason { get; private set; }
        private bool active;

        private void Awake()
        {
            try
            {
                var atmosphere = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(item =>
                    item.GetName().Name == "Atmosphere" &&
                    item.GetType("Atmosphere.CloudsRaymarchedVolume", false) != null);
                if (atmosphere == null)
                {
                    UnavailableReason = "Requires EVE volumetric clouds.";
                    return;
                }
                if (!StartupOptions.Enabled(StartupOptions.EveCurveBake)) return;
                int mode = 3;
#if !SOE_CLOUD_RELEASE
                if (Environment.GetEnvironmentVariable("SOE_CLOUD_CURVE_VERIFY") == "1") mode = 2;
#endif
                EveCurveKernel.Apply(atmosphere, mode, Report);
                CloudDensityCurveLength.TryInstall(atmosphere);
                active = true;
                DontDestroyOnLoad(this);
                Debug.Log("[SOE EVE Curve Bake] Enabled exact interpolation hoisting.");
            }
            catch (Exception error)
            {
                UnavailableReason = error.Message;
                Debug.LogWarning("[SOE EVE Curve Bake] " + error.Message);
            }
            finally
            {
                if (!active) StartupOptions.Disarm(this);
            }
        }

        private static void Report(string kind, string message)
        {
            if (kind == "EVE_CURVE_COUNTERS") Debug.Log("[SOE EVE Curve Bake] " + message);
        }

        private void OnApplicationQuit()
        {
#if !SOE_CLOUD_RELEASE
            CloudDensityCurveLength.Report();
#endif
            if (active) EveCurveKernel.Report();
        }
    }
}
