using System;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class ParallaxStartup : MonoBehaviour
    {
        internal const string Payload = "StockOverEngineering.ParallaxResidency.dll.bin";
        static string unavailableReason;
        internal static bool Available { get { return UnavailableReason == null; } }
        internal static string UnavailableReason
        {
            get
            {
                if (unavailableReason != null) return unavailableReason;
                if (!File.Exists(PayloadPath)) return "Requires the KOE Parallax integration.";
                if (Application.platform != RuntimePlatform.WindowsPlayer || IntPtr.Size != 8 ||
                    SystemInfo.graphicsDeviceType != GraphicsDeviceType.Direct3D11)
                    return "Requires Windows x64 with Direct3D 11.";
                if (Versioning.version_major != 1 || Versioning.version_minor != 12 || Versioning.Revision != 5)
                    return "Requires KSP 1.12.5.";
                return StartupOptions.AssemblyInstalled("ParallaxContinued") &&
                    StartupOptions.AssemblyInstalled("KSPTextureLoader") ? null :
                    "Requires Parallax Continued and KSPTextureLoader.";
            }
        }

        static string PayloadPath { get { return Path.Combine(StartupOptions.DataDirectory, "Payloads", Payload); } }
        internal static string ProfilePath { get { return Path.Combine(StartupOptions.DataDirectory, "Parallax"); } }

        void Awake()
        {
            if (StartupOptions.ParallaxInstalled)
            {
                var reason = UnavailableReason;
                if (reason != null)
                {
                    Debug.LogWarning("[KOE Parallax] Memory profile unavailable: " + reason);
                    Destroy(this);
                    return;
                }
                try
                {
                    var module = Assembly.LoadFrom(PayloadPath);
                    var profile = module.GetType("SoeParallaxRelease", true);
                    profile.GetMethod("CheckCompatibility").Invoke(null, null);
                    if (StartupOptions.Enabled(StartupOptions.ParallaxMemory))
                        profile.GetMethod("Start").Invoke(null, new object[] { ProfilePath });
                }
                catch (Exception error)
                {
                    unavailableReason = "KOE could not bind the Parallax integration. See KSP.log.";
                    Debug.LogException(error);
                }
            }
            Destroy(this);
        }
    }
}
