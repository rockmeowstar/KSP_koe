using System;
using System.IO;
using System.Text;
using HarmonyLib;
using KSP.Localization;
#if !KOE_RETOOLED
using Soe.Menu;
#endif
using UnityEngine;

namespace StockOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class SaveLoad : MonoBehaviour
    {
        private const string Owner = "StockOverEngineering.SaveLoad";
        private static int streamed, delegated;

        private void Awake()
        {
#if KOE_RETOOLED
            if (Koe.Retooled.RetooledOptions.Enabled("save-load"))
#else
            if (StartupOptions.Enabled("save-load"))
#endif
            {
                var harmony = new Harmony(Owner);
                try
                {
#if KOE_RETOOLED
                    if (!Koe.Retooled.RetooledRuntime.IsReviewedAssembly(typeof(ConfigNode).Assembly))
#else
                    if (typeof(ConfigNode).Module.ModuleVersionId != new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba"))
#endif
                        throw new NotSupportedException("The stock reader has not been checked on this game build.");
                    var loader = AccessTools.DeclaredMethod(typeof(ConfigNode), "Load", new[] { typeof(string), typeof(bool) });
                    // Claim supported SFS files before KSPCF's general loader. The original
                    // priority chain still handles every unsupported input.
                    harmony.Patch(loader, prefix: new HarmonyMethod(typeof(SaveLoad), "TryLoad") { priority = Priority.First });
                    Application.quitting += Report;
                    Debug.Log("[SOE Save & Load] Installed.");
                }
                catch (Exception error)
                {
                    harmony.UnpatchAll(Owner);
                    Debug.LogWarning("[SOE Save & Load] " + error.Message);
                }
            }
            Destroy(this);
        }

        private static bool TryLoad(string __0, bool __1, ref ConfigNode __result)
        {
            if (__0 == null || !__0.EndsWith(".sfs", StringComparison.OrdinalIgnoreCase)) return true;
            ConfigNode config;
            try
            {
                using (var reader = new StreamReader(__0, Encoding.UTF8, true, 16384))
                    if (!SaveText.TryRead(reader, out config))
                    {
                        delegated++;
                        return true;
                    }
            }
            catch (IOException) { delegated++; return true; }
            catch (UnauthorizedAccessException) { delegated++; return true; }
            catch (ArgumentException) { delegated++; return true; }

            if (!__1 && Localizer.Instance != null) Localizer.TranslateBranch(config);
            __result = config;
            streamed++;
            return false;
        }

        private static void Report()
        {
            Debug.Log("[SOE Save & Load] streamed=" + streamed + " fallback=" + delegated);
        }
    }
}
