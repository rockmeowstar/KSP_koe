using HarmonyLib;
using StockOverEngineering.CrewPause;
using UnityEngine;

namespace Koe.Retooled
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class RetooledPortraits : MonoBehaviour
    {
        private const int FullRateCrewLimit = 4;
        private const int CrowdedIntervalMs = 33;
        private float nextSample;
        private int originalInterval, lastWritten;
        private bool controlsInterval;

        private void Awake()
        {
            bool reviewed = RetooledRuntime.IsReviewedManagedAssembly(typeof(GameSettings).Assembly) ||
                (RetooledStableContract.PortableSupported &&
                 RetooledStableContract.Allows(AccessTools.DeclaredMethod(typeof(Kerbal), "HideHeadAfterPortrait")) &&
                 RetooledStableContract.Allows(AccessTools.DeclaredMethod(typeof(Kerbal), "CameraOverlayUpdate")));
            if (!reviewed ||
                !RetooledOptions.Enabled("portraits"))
            {
                Destroy(this);
                return;
            }

            DontDestroyOnLoad(gameObject);
            var harmony = new Harmony("koe.retooled.portraits");
            try
            {
                bool firstFrame = PortraitFirstFrame.Attach(harmony);
                Debug.Log("[KOE Retooled] Crew-aware portrait cadence enabled | first render: " + firstFrame);
            }
            catch (System.Exception error)
            {
                harmony.UnpatchAll(harmony.Id);
                Debug.LogError("[KOE Retooled] Portrait first-render hook failed: " + error);
            }
        }

        private void Update()
        {
            float now = Time.realtimeSinceStartup;
            if (now < nextSample) return;
            nextSample = now + 0.5f;

            var vessel = HighLogic.LoadedSceneIsFlight && FlightGlobals.ready ? FlightGlobals.ActiveVessel : null;
            if (vessel == null)
            {
                RestoreInterval();
                return;
            }

            int interval = GameSettings.PORTRAIT_UPDATE_INTERVAL_MS;
            if (!controlsInterval || interval != lastWritten) originalInterval = interval;
            controlsInterval = true;
            int crewCount = vessel.GetCrewCount();
            lastWritten = crewCount == 0 ? originalInterval : crewCount <= FullRateCrewLimit
                ? 0 : System.Math.Max(originalInterval, CrowdedIntervalMs);
            if (interval != lastWritten) GameSettings.PORTRAIT_UPDATE_INTERVAL_MS = lastWritten;
        }

        private void RestoreInterval()
        {
            if (controlsInterval && GameSettings.PORTRAIT_UPDATE_INTERVAL_MS == lastWritten)
                GameSettings.PORTRAIT_UPDATE_INTERVAL_MS = originalInterval;
            controlsInterval = false;
        }

        private void OnDestroy() { RestoreInterval(); }
    }
}
