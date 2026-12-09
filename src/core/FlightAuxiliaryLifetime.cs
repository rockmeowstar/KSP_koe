using System;
using System.Collections.Generic;
using System.Reflection;
#if !KOE_RETOOLED
using System.Reflection.Emit;
#endif
using System.Runtime.CompilerServices;
using HarmonyLib;
#if KOE_RETOOLED
using KSP.Retooled.Rendering.OrbitLines;
#else
using KSP.UI.TooltipTypes;
#endif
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
#if KOE_RETOOLED
        static FieldInfo batchMaterials;
        static int orbitReleased, alarmReleased;
#else
        static readonly ConditionalWeakTable<CrewHatchController, Tooltip_Text> HatchTooltips =
            new ConditionalWeakTable<CrewHatchController, Tooltip_Text>();
        static int orbitReleased, tooltipReleased, alarmReleased;
#endif
        static FieldInfo audioSource;

        internal static void Install()
        {
            var harmony = new Harmony(Owner);
            try
            {
                var mapAwake = Target(typeof(MapView), "Awake", MapCallbacks);
                var mapDestroy = Target(typeof(MapView), "OnDestroy", MapCallbacks);
#if KOE_RETOOLED
                batchMaterials = AccessTools.DeclaredField(typeof(OrbitLineBatch), "materials");
                if (batchMaterials == null || batchMaterials.FieldType != typeof(Material[]))
                    throw new InvalidOperationException("Retooled orbit batch materials are unavailable");
#else
                var tooltip = Target(typeof(CrewHatchController), "get_CrewHatchTooltip");
                var hatchDestroy = Target(typeof(CrewHatchController), "OnDestroy");
#endif
                var alarmDestroy = Target(typeof(AlarmClockScenario), "OnDestroy", AlarmCallbacks);
                audioSource = AccessTools.DeclaredField(typeof(AlarmClockScenarioAudio), "audioSource");
                if (audioSource == null || audioSource.FieldType != typeof(AudioSource))
                    throw new InvalidOperationException("Stock alarm audio source is unavailable");
                var patch = typeof(FlightAuxiliaryLifetime);
                harmony.Patch(mapAwake, prefix: new HarmonyMethod(patch, "BeforeMapAwake"),
                    postfix: new HarmonyMethod(patch, "AfterMapAwake"));
                harmony.Patch(mapDestroy, finalizer: new HarmonyMethod(patch, "MapDestroyed"));
#if !KOE_RETOOLED
                harmony.Patch(tooltip, transpiler: new HarmonyMethod(patch, "TrackTooltip"));
                harmony.Patch(hatchDestroy, finalizer: new HarmonyMethod(patch, "HatchDestroyed"));
#endif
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
            var target = AccessTools.DeclaredMethod(type, name, Type.EmptyTypes);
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
            {
#if KOE_RETOOLED
                OrbitMaterials.Remove(__instance);
#endif
                OrbitMaterials.Add(__instance, owned);
            }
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
                    FlightResourceLifetime.RetireOrbitMaterial(owned);
                    orbitReleased++;
                }
            }
            return __exception;
        }

#if KOE_RETOOLED
        internal static void PreserveLiveOrbitMaterials(HashSet<Material> unused)
        {
            // The Retooled batch uses command buffers as well as renderers.
            foreach (var batch in Resources.FindObjectsOfTypeAll<OrbitLineBatch>())
            {
                if (batch == null) continue;
                var materials = (Material[])batchMaterials.GetValue(batch);
                if (materials != null) unused.ExceptWith(materials);
            }
        }
#else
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
#endif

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
#if KOE_RETOOLED
                " tooltip=stock" +
#else
                " tooltip=" + tooltipReleased +
#endif
                " alarms=" + alarmReleased);
        }
    }
}
