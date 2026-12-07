// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens.Flight;
using UnityEngine;

namespace StockOverEngineering.CrewPause
{
    public static class CrewPauseFeature
    {
        private const string Owner = "stockoverengineering.crew-pause";
        private static Harmony harmony;
        private static GameObject service;
        internal static bool Enabled { get; private set; }
        internal static bool FreeIvaLoaded { get; private set; }

        internal static bool ShineFixPresent(string gameData, Assembly[] assemblies)
        {
            return assemblies.Any(a =>
                String.Equals(a.GetName().Name, "ShineFix.Dynamic", StringComparison.OrdinalIgnoreCase) ||
                String.Equals(a.GetName().Name, "ShineFix", StringComparison.OrdinalIgnoreCase)) ||
                File.Exists(Path.Combine(gameData, "000_ShineFixDynamic/Plugins/ShineFix.Dynamic.dll"));
        }

        internal static bool VerifyStockTargets()
        {
            var begin = AccessTools.DeclaredMethod(typeof(CrewTransfer), "MoveCrewTo");
            var finish = AccessTools.DeclaredMethod(typeof(CrewTransfer), "waitAndCompleteTransfer");
            var spawn = AccessTools.DeclaredMethod(typeof(ProtoCrewMember), "_Spawn");
            var awaken = AccessTools.DeclaredMethod(typeof(Kerbal), "Awake");
            var ready = AccessTools.DeclaredMethod(typeof(Kerbal), "<Start>b__46_0");
            var gallery = AccessTools.DeclaredMethod(typeof(KerbalPortraitGallery), "onCrewTransferred");
            var refresh = AccessTools.DeclaredMethod(typeof(KerbalPortraitGallery), "StartRefresh",
                new[] { typeof(Vessel) });
            var despawnCrew = AccessTools.DeclaredMethod(typeof(Vessel), "DespawnCrew", Type.EmptyTypes);
            var spawnCrew = AccessTools.DeclaredMethod(typeof(Vessel), "SpawnCrew", Type.EmptyTypes);
            if (refresh == null || despawnCrew == null || spawnCrew == null ||
                new[] { begin, finish, spawn, awaken, ready, gallery }
                    .Any(method => method == null || Harmony.GetPatchInfo(method) != null))
                return false;

            return PatchProcessor.GetOriginalInstructions(begin).Count(i => i.Calls(despawnCrew)) == 1 &&
                PatchProcessor.GetOriginalInstructions(finish).Count(i => i.Calls(spawnCrew)) == 1 &&
                PatchProcessor.GetOriginalInstructions(spawn).Count(PreparedCrewInstantiate.IsInstantiate) == 1;
        }

        public static string Install()
        {
            var assemblies = AppDomain.CurrentDomain.GetAssemblies();
            string gameData = Path.Combine(KSPUtil.ApplicationRootPath, "GameData");
            if (ShineFixPresent(gameData, assemblies))
                return "ShineFix owns crew transfer and portrait preparation";
            FreeIvaLoaded = assemblies.Any(a =>
                String.Equals(a.GetName().Name, "FreeIva", StringComparison.OrdinalIgnoreCase));
            if (CrewPreparationEnabled() && !VerifyStockTargets())
                return "Stock crew routines have an unsupported shape or owner";
            harmony = new Harmony(Owner);
            return "Installed";
        }

        public static void SetEnabled(bool enabled)
        {
            if (Enabled == enabled || harmony == null) return;
            if (!enabled)
            {
                Enabled = false;
                harmony.UnpatchAll(Owner);
                if (service != null) UnityEngine.Object.Destroy(service);
                service = null;
                return;
            }

            try
            {
                if (CrewPreparationEnabled())
                {
                    CrewSpawnPreparation.patchReady = false;
                    CrewTransferRefresh.beginPatchReady = false;
                    CrewTransferRefresh.finishPatchReady = false;
                    harmony.PatchAll(typeof(CrewPauseFeature).Assembly);
                    if (!CrewSpawnPreparation.patchReady || !CrewTransferRefresh.beginPatchReady ||
                        !CrewTransferRefresh.finishPatchReady)
                        throw new InvalidOperationException("A stock crew splice failed preflight");
                    service = new GameObject("SOE Crew Preparation");
                    UnityEngine.Object.DontDestroyOnLoad(service);
                    service.AddComponent<CrewTransferRefresh>();
                    service.AddComponent<CrewSpawnPreparation>();
                }
                if (FastPortraitsEnabled())
                {
                    if (PortraitFirstFrame.Attach(harmony))
                        Debug.Log("[SOE CrewPause] First-render portrait overlay release enabled");
                    else
                        Debug.LogWarning("[SOE CrewPause] Stock startup overlay retained");
                }
                Enabled = true;
            }
            catch
            {
                harmony.UnpatchAll(Owner);
                if (service != null) UnityEngine.Object.Destroy(service);
                service = null;
                throw;
            }
        }

        public static string Backend() { return "ShineFix crew transfer and native prefab preparation"; }

        private static bool CrewPreparationEnabled()
        {
#if SOE_SETTINGS_MENU
            return Soe.Menu.StartupOptions.Enabled("loading");
#else
            return true;
#endif
        }

        private static bool FastPortraitsEnabled()
        {
#if SOE_SETTINGS_MENU
            return Soe.Menu.StartupOptions.Enabled("portraits");
#else
            return true;
#endif
        }
        public static long Applications() { return CrewTransferRefresh.Completed; }
    }

    [HarmonyPatch(typeof(Kerbal), "<Start>b__46_0")]
    internal static class CompleteNativePortraitStartup
    {
        private static void Postfix(Kerbal __instance) { CrewTransferRefresh.PortraitReady(__instance); }
    }
}
