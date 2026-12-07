using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using KSP.UI.TooltipTypes;
using UnityEngine;
using Object = UnityEngine.Object;

namespace StockOverEngineering
{
    internal static class FlightAuxiliaryLifetime
    {
        const string Owner = "StockOverEngineering.Stock.FlightAuxiliaryLifetime";
        const string MapCallbacks = "koe.research.scene-callback-lifetime";
        const string AlarmCallbacks = "StockOverEngineering.FlightCallbackLifetime";
        static readonly ConditionalWeakTable<MapView, Material> OrbitMaterials =
            new ConditionalWeakTable<MapView, Material>();
        static readonly ConditionalWeakTable<CrewHatchController, Tooltip_Text> HatchTooltips =
            new ConditionalWeakTable<CrewHatchController, Tooltip_Text>();
        static FieldInfo audioSource;
        static int orbitReleased, tooltipReleased, alarmReleased;

        internal static void Install()
        {
            var harmony = new Harmony(Owner);
            try
            {
                var mapAwake = Target(typeof(MapView), "Awake", MapCallbacks);
                var mapDestroy = Target(typeof(MapView), "OnDestroy", MapCallbacks);
                var tooltip = Target(typeof(CrewHatchController), "get_CrewHatchTooltip");
                var hatchDestroy = Target(typeof(CrewHatchController), "OnDestroy");
                var alarmDestroy = Target(typeof(AlarmClockScenario), "OnDestroy", AlarmCallbacks);
                audioSource = AccessTools.DeclaredField(typeof(AlarmClockScenarioAudio), "audioSource");
                if (audioSource == null || audioSource.FieldType != typeof(AudioSource))
                    throw new InvalidOperationException("Stock alarm audio source is unavailable");
                var patch = typeof(FlightAuxiliaryLifetime);
                harmony.Patch(mapAwake, prefix: new HarmonyMethod(patch, "BeforeMapAwake"),
                    postfix: new HarmonyMethod(patch, "AfterMapAwake"));
                harmony.Patch(mapDestroy, finalizer: new HarmonyMethod(patch, "MapDestroyed"));
                harmony.Patch(tooltip, transpiler: new HarmonyMethod(patch, "TrackTooltip"));
                harmony.Patch(hatchDestroy, finalizer: new HarmonyMethod(patch, "HatchDestroyed"));
                harmony.Patch(alarmDestroy, finalizer: new HarmonyMethod(patch, "AlarmDestroyed"));
                Application.quitting += Report;
                Debug.Log("[StockOverEngineering] flight-auxiliary-lifetime Installed");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                Debug.LogWarning("[StockOverEngineering] flight-auxiliary-lifetime unavailable: " + error);
            }
        }

        static MethodInfo Target(Type type, string name, string compatibleOwner = null)
        {
            var target = AccessTools.DeclaredMethod(type, name);
            if (target == null) throw new NotSupportedException(type.Name + "." + name + " unavailable");
            var patches = Harmony.GetPatchInfo(target);
            if (patches != null)
                foreach (var owner in patches.Owners)
                    if (owner != compatibleOwner) throw new NotSupportedException(type.Name + "." + name + " already patched");
            return target;
        }

        static void BeforeMapAwake(MapView __instance, out Material __state)
        {
            __state = __instance.orbitLinesMaterial;
        }

        static void AfterMapAwake(MapView __instance, Material __state)
        {
            var owned = __instance.orbitLinesMaterial;
            if (owned != null && owned != __state && owned != MapView.OrbitLinesMaterialStatic)
                OrbitMaterials.Add(__instance, owned);
        }

        static Exception MapDestroyed(MapView __instance, Exception __exception)
        {
            Material owned;
            if (OrbitMaterials.TryGetValue(__instance, out owned))
            {
                OrbitMaterials.Remove(__instance);
                if (owned != MapView.OrbitLinesMaterialStatic &&
                    (MapView.fetch == null || MapView.fetch.orbitLinesMaterial != owned))
                {
                    FlightResourceLifetime.RetireMaterial(owned);
                    orbitReleased++;
                }
            }
            return __exception;
        }

        static IEnumerable<CodeInstruction> TrackTooltip(IEnumerable<CodeInstruction> source)
        {
            var field = AccessTools.DeclaredField(typeof(CrewHatchController), "crewHatchTooltip");
            var record = AccessTools.DeclaredMethod(typeof(FlightAuxiliaryLifetime), "RememberTooltip");
            var code = new List<CodeInstruction>();
            int stores = 0;
            foreach (var instruction in source)
            {
                code.Add(instruction);
                if (instruction.opcode != OpCodes.Stfld || !Equals(instruction.operand, field)) continue;
                code.Add(new CodeInstruction(OpCodes.Ldarg_0));
                code.Add(new CodeInstruction(OpCodes.Ldarg_0));
                code.Add(new CodeInstruction(OpCodes.Ldfld, field));
                code.Add(new CodeInstruction(OpCodes.Call, record));
                stores++;
            }
            if (stores != 1) throw new NotSupportedException("Unexpected stock hatch tooltip allocation");
            return code;
        }

        static void RememberTooltip(CrewHatchController owner, Tooltip_Text tooltip)
        {
            if (tooltip == null) return;
            HatchTooltips.Remove(owner);
            HatchTooltips.Add(owner, tooltip);
        }

        static Exception HatchDestroyed(CrewHatchController __instance, Exception __exception)
        {
            Tooltip_Text tooltip;
            if (HatchTooltips.TryGetValue(__instance, out tooltip))
            {
                HatchTooltips.Remove(__instance);
                if (tooltip != null)
                {
                    Object.Destroy(tooltip.gameObject);
                    tooltipReleased++;
                }
            }
            return __exception;
        }

        static Exception AlarmDestroyed(AlarmClockScenario __instance, AlarmClockScenarioAudio ___audioController,
            Exception __exception)
        {
            if (___audioController != null &&
                (AlarmClockScenario.Instance == __instance || AlarmClockScenario.AudioController != ___audioController))
            {
                var source = (AudioSource)audioSource.GetValue(___audioController);
                if (source != null) Object.Destroy(source);
                Object.Destroy(___audioController);
                alarmReleased++;
            }
            return __exception;
        }

        static void Report()
        {
            Debug.Log("[StockOverEngineering] flight-auxiliary-lifetime orbit=" + orbitReleased +
                " tooltip=" + tooltipReleased + " alarms=" + alarmReleased);
        }
    }
}
