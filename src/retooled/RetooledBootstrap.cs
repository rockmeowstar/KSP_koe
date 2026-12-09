using System;
using System.IO;
using UnityEngine;

[assembly: KSPAssembly("KOE.Retooled", 0, 17, 3)]

namespace Koe.Retooled
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class RetooledBootstrap : MonoBehaviour
    {
        private void Awake()
        {
            int major = Versioning.version_major;
            int minor = Versioning.version_minor;
            string unity = Application.unityVersion;
            bool supported = RetooledRuntime.IsSupported(
                major, minor, unity, AppDomain.CurrentDomain.GetAssemblies());
            string build = Versioning.GetVersionStringWithPrerelease();
            string state = supported ? "Retooled runtime confirmed" : "Unsupported runtime";
            Debug.Log("[KOE Retooled] " + state + " | KSP " + build + " | Unity " + unity);
            if (supported)
            {
                string root = Path.GetDirectoryName(Path.GetDirectoryName(typeof(RetooledBootstrap).Assembly.Location));
                string data = Path.Combine(root, "PluginData");
                RetooledStockModules.Install(data);
                RetooledOptionalModules.Install(data);
            }
        }
    }
}
