using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Soe.Menu;
using UnityEngine;

namespace StockOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class FireflyPortLoader : MonoBehaviour
    {
        private void Awake()
        {
            try
            {
                if (!StartupOptions.Enabled(StartupOptions.FireflyEffects) &&
                    !StartupOptions.Enabled("Firefly.ZeroStrengthGate") &&
                    !StartupOptions.Enabled("Firefly.DepthLighting") &&
                    !StartupOptions.Enabled("Firefly.GlobalCommandDedup") &&
                    !StartupOptions.Enabled("Firefly.AtomicCalls") &&
                    !StartupOptions.Enabled("Firefly.DepthBudget") &&
                    !StartupOptions.Enabled("Firefly.NativeDepth"))
                    return;
                var assemblies = AppDomain.CurrentDomain.GetAssemblies();
                if (!assemblies.Any(assembly => assembly.GetName().Name == "Firefly") ||
                    assemblies.Any(assembly => assembly.GetType("FireflyIdleFix.Bootstrap", false) != null))
                    return;
                using (var payload = typeof(FireflyPortLoader).Assembly.GetManifestResourceStream("FireflyRuntime"))
                using (var buffer = new MemoryStream())
                {
                    payload.CopyTo(buffer);
                    var runtime = Assembly.Load(buffer.ToArray());
                    gameObject.AddComponent(runtime.GetType("FireflyIdleFix.Bootstrap", true));
                }
            }
            catch (Exception error)
            {
                Debug.LogError("[SOE Firefly] Could not load the port: " + error);
            }
            finally { Destroy(this); }
        }
    }
}
