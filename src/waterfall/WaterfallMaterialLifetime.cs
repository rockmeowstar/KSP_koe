using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using UnityEngine;
using Waterfall;

namespace WaterfallWork
{
    public static class WaterfallMaterialLifetime
    {
        private static readonly ConditionalWeakTable<WaterfallEffect, HashSet<Material>> Ownership =
            new ConditionalWeakTable<WaterfallEffect, HashSet<Material>>();
        [ThreadStatic] private static WaterfallEffect initializing;
        private static Action<Material> retire;
        private static bool bound;
        private static int queued;

        public static WaterfallEffect BeginInitialization(WaterfallEffect owner)
        {
            if (!MaterialBatchRuntime.EffectsEnabled) return null;
            if (!bound) BindRetirementQueue();
            var previous = initializing;
            initializing = owner;
            return previous;
        }

        public static void EndInitialization(WaterfallEffect previous, bool initialized)
        {
            var owner = initializing;
            initializing = previous;
            if (!initialized && owner != null) ReleaseEffect(owner);
        }

        public static Material GetMaterial(Renderer renderer)
        {
            var owner = initializing;
            if (owner == null || retire == null) return renderer.material;
            var shared = renderer.sharedMaterial;
            var instance = renderer.material;
            if (instance != null && instance != shared)
                Ownership.GetOrCreateValue(owner).Add(instance);
            return instance;
        }

        public static void ReleaseEffect(WaterfallEffect effect)
        {
            HashSet<Material> materials;
            if (!Ownership.TryGetValue(effect, out materials)) return;
            Ownership.Remove(effect);
            foreach (var material in materials)
            {
                if (material == null) continue;
                retire(material);
                queued++;
            }
        }

        public static void ReleaseModule(ModuleWaterfallFX module)
        {
            if (module.FX == null) return;
            foreach (var effect in module.FX) ReleaseEffect(effect);
        }

        private static void BindRetirementQueue()
        {
            bound = true;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var lifetime = assembly.GetType("StockOverEngineering.FlightResourceLifetime", false);
                if (lifetime == null) continue;
                const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
                var instance = lifetime.GetField("instance", flags);
                var method = lifetime.GetMethod("RetireMaterial", flags, null, new[] { typeof(Material) }, null);
                if (instance == null || (instance.GetValue(null) as MonoBehaviour) == null || method == null)
                    continue;
                retire = (Action<Material>)Delegate.CreateDelegate(typeof(Action<Material>), method);
                Application.quitting += Report;
                Debug.Log("[SOE Waterfall Material Lifetime] ownership tracking enabled");
                return;
            }
        }

        private static void Report()
        {
            Application.quitting -= Report;
            Debug.Log("[SOE Waterfall Material Lifetime] queued=" + queued);
        }
    }
}
