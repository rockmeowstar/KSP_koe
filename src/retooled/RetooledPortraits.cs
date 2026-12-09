using HarmonyLib;
using StockOverEngineering.CrewPause;
using UnityEngine;

namespace Koe.Retooled
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class RetooledPortraits : MonoBehaviour
    {
        private void Awake()
        {
            if (!RetooledRuntime.IsReviewedManagedAssembly(typeof(GameSettings).Assembly) ||
                !RetooledOptions.Enabled("portraits"))
            {
                Destroy(this);
                return;
            }

            // Retooled already exposes frame cadence through its portrait scheduler.
            GameSettings.PORTRAIT_UPDATE_INTERVAL_MS = 0;
            var harmony = new Harmony("koe.retooled.portraits");
            try
            {
                bool firstFrame = PortraitFirstFrame.Attach(harmony);
                Debug.Log("[KOE Retooled] Portrait cadence set to every frame | first render: " + firstFrame);
            }
            catch (System.Exception error)
            {
                harmony.UnpatchAll(harmony.Id);
                Debug.LogError("[KOE Retooled] Portrait first-render hook failed: " + error);
            }
            Destroy(this);
        }
    }
}
