using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace StockOverEngineering
{
    internal static class FlightModRetirement
    {
        private const BindingFlags StaticFields = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        internal sealed class FarWorkerFence
        {
            private readonly WeakReference worker;
            private readonly FieldInfo gate, running, retiring;

            internal FarWorkerFence(VesselModule module)
            {
                var field = AccessTools.DeclaredField(module.GetType(), "_vehicleAero");
                var target = field == null ? null : field.GetValue(module);
                if (target == null) return;
                worker = new WeakReference(target);
                var type = target.GetType();
                gate = AccessTools.DeclaredField(type, "voxelLifetime");
                running = AccessTools.DeclaredField(type, "voxelizing");
                retiring = AccessTools.DeclaredField(type, "retiring");
            }

            internal bool HasFinished()
            {
                if (worker == null || gate == null || running == null || retiring == null ||
                    running.FieldType != typeof(bool) || retiring.FieldType != typeof(bool)) return false;
                var target = worker.Target;
                if (target == null) return true;
                var sync = gate.GetValue(target);
                if (sync == null || !Monitor.TryEnter(sync)) return false;
                try { return (bool)retiring.GetValue(target) && !(bool)running.GetValue(target); }
                finally { Monitor.Exit(sync); }
            }
        }

        internal static FarWorkerFence CaptureFarWorker(Vessel vessel)
        {
            if (vessel.vesselModules == null) return null;
            foreach (var module in vessel.vesselModules)
                if (module != null && module.GetType().FullName == "FerramAerospaceResearch.FARAeroComponents.FARVesselAero")
                    return new FarWorkerFence(module);
            return null;
        }

        internal static void AfterFlightUnload()
        {
            RetireFarGui();
            RetireFireflyCameras();
        }

        internal static IEnumerator RetireWaterfallWindow()
        {
            var ui = AccessTools.TypeByName("Waterfall.UI.WaterfallUI");
            var instance = ui == null ? null : ui.GetField("<Instance>k__BackingField", StaticFields);
            if (instance == null || instance.IsInitOnly || instance.FieldType != ui) yield break;
            var editor = instance.GetValue(null) as UnityEngine.Object;
            if (ReferenceEquals(editor, null)) yield break;
            // Unity can destroy the editor after its sceneUnloaded notification.
            float deadline = Time.realtimeSinceStartup + 2;
            while (ReferenceEquals(instance.GetValue(null), editor))
            {
                if (editor == null)
                {
                    instance.SetValue(null, null);
                    Debug.Log("[SOE Flight Retirement] Waterfall editor owner retired");
                    yield break;
                }
                if (Time.realtimeSinceStartup >= deadline) yield break;
                yield return null;
            }
        }

        private static void RetireFarGui()
        {
            var flightGui = AccessTools.TypeByName("FerramAerospaceResearch.FARGUI.FARFlightGUI.FlightGUI");
            var field = flightGui == null ? null : flightGui.GetField("vesselFlightGUI", StaticFields);
            var registry = field == null ? null : field.GetValue(null) as IDictionary;
            int removed = RemoveDestroyedEntries(registry);
            if (removed != 0) Debug.Log("[SOE Flight Retirement] FAR GUI entries=" + removed);
        }

        private static void RetireFireflyCameras()
        {
            var depth = AccessTools.TypeByName("FireflyIdleFix.DepthLighting");
            var field = depth == null ? null : depth.GetField("cameras", StaticFields);
            var registry = field == null ? null : field.GetValue(null) as IDictionary;
            int removed = RemoveDestroyedEntries(registry);
            if (removed != 0) Debug.Log("[SOE Flight Retirement] Firefly cameras=" + removed);
        }

        private static int RemoveDestroyedEntries(IDictionary registry)
        {
            if (registry == null || registry.IsReadOnly) return 0;
            List<object> doomed = null;
            foreach (DictionaryEntry entry in registry)
            {
                if (!Destroyed(entry.Key) && !Destroyed(entry.Value)) continue;
                if (doomed == null) doomed = new List<object>();
                doomed.Add(entry.Key);
            }
            if (doomed == null) return 0;
            foreach (var key in doomed) registry.Remove(key);
            return doomed.Count;
        }

        private static bool Destroyed(object item)
        {
            var wrapper = item as UnityEngine.Object;
            return !ReferenceEquals(wrapper, null) && wrapper == null;
        }
    }

    internal static class ParallaxSkyboxLifetime
    {
        internal static void Install()
        {
            var type = AccessTools.TypeByName("Parallax.Scaled_System.SkyboxControl");
            if (type == null || type.BaseType != typeof(MonoBehaviour)) return;
            const BindingFlags declared = BindingFlags.Instance | BindingFlags.Public |
                BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            var methods = type.GetMethods(declared);
            if (type.GetFields(declared).Length != 0 || methods.Length != 1 || methods[0].Name != "Awake" ||
                methods[0].ReturnType != typeof(void) || methods[0].GetParameters().Length != 0) return;
            var harmony = new Harmony("StockOverEngineering.Parallax.SkyboxLifetime");
            harmony.Patch(methods[0], postfix: new HarmonyMethod(typeof(ParallaxSkyboxLifetime), "RetireHelper"));
            Debug.Log("[SOE Flight Retirement] Parallax skybox lifetime installed");
        }

        private static void RetireHelper(MonoBehaviour __instance)
        {
            var helper = __instance.gameObject;
            if (helper.scene.name != "DontDestroyOnLoad" || helper.transform.parent != null ||
                helper.transform.childCount != 0 || helper.GetComponents<Component>().Length != 2) return;
            // Awake has finished. Reflective textures are stored in separate static assets.
            UnityEngine.Object.Destroy(helper);
        }
    }
}
