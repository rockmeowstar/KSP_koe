using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace StockOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class FlightManagedLifetime : MonoBehaviour
    {
        const string Owner = "StockOverEngineering.Stock.FlightManagedLifetime";
        static readonly List<WeakReference> Inventories = new List<WeakReference>();
        static readonly List<Func<FlightIntegrator, bool>> DropScratch =
            new List<Func<FlightIntegrator, bool>>();
        static int inventoriesReleased, cacheReleased;

        void Start()
        {
            var harmony = new Harmony(Owner);
            try
            {
#if KOE_RETOOLED
                if (!Koe.Retooled.RetooledRuntime.IsReviewedAssembly(typeof(ModuleInventoryPart).Assembly))
#else
                if (typeof(ModuleInventoryPart).Module.ModuleVersionId !=
                    new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba"))
#endif
                    throw new NotSupportedException("Managed flight lifecycle has not been reviewed for this assembly");
                var inventory = AccessTools.DeclaredMethod(typeof(ModuleInventoryPart), "OnStart",
                    new[] { typeof(PartModule.StartState) });
                var integrator = AccessTools.DeclaredMethod(typeof(FlightIntegrator), "OnDestroy", Type.EmptyTypes);
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var name = assembly.GetName().Name;
                    if (name == "ThermalOcclusionFeature")
                        BindScratch(assembly.GetType("ThermalOcclusionFeature", true), "Work");
                    if (name == "ShockBatchPlanFeature")
                        BindScratch(assembly.GetType("ShockBatchFeature", true), "Sessions");
                }
                var patch = typeof(FlightManagedLifetime);
                if (DropScratch.Count != 0 && FlightPatchOwnership.Available(integrator, "integrator scratch"))
                    harmony.Patch(integrator, finalizer: new HarmonyMethod(patch, "ForgetIntegrator"));
                else DropScratch.Clear();
                if (FlightPatchOwnership.Available(inventory, "crew inventory"))
                {
                    harmony.Patch(inventory, postfix: new HarmonyMethod(patch, "RememberInventory"));
                    SceneManager.sceneUnloaded += SceneUnloaded;
                }
                Application.quitting += Report;
                Debug.Log("[StockOverEngineering] flight-managed-lifetime Installed; caches=" + DropScratch.Count);
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                DropScratch.Clear();
                Debug.LogWarning("[StockOverEngineering] flight-managed-lifetime unavailable: " + error);
            }
            Destroy(this);
        }

        static void BindScratch(Type owner, string name)
        {
            var field = owner.GetField(name, BindingFlags.Static | BindingFlags.NonPublic);
            var table = field == null ? null : field.GetValue(null);
            if (table == null) throw new NotSupportedException(owner.Name + " scratch table unavailable");
            var remove = table.GetType().GetMethod("Remove", new[] { typeof(FlightIntegrator) });
            if (remove == null || remove.ReturnType != typeof(bool))
                throw new NotSupportedException(owner.Name + " scratch table changed");
            DropScratch.Add((Func<FlightIntegrator, bool>)Delegate.CreateDelegate(
                typeof(Func<FlightIntegrator, bool>), table, remove));
        }

        static void RememberInventory(ModuleInventoryPart __instance)
        {
            if (__instance.kerbalReference != null && __instance.GetType() == typeof(ModuleInventoryPart))
                Inventories.Add(new WeakReference(__instance));
        }

        static void SceneUnloaded(Scene scene)
        {
            for (int i = Inventories.Count - 1; i >= 0; i--)
            {
                var inventory = Inventories[i].Target as ModuleInventoryPart;
                if (inventory != null) continue;
                Inventories.RemoveAt(i);
                if (ReferenceEquals(inventory, null)) continue;
                // Stock OnDestroy only unsubscribes; inactive inventory clones can miss it.
                inventory.OnDestroy();
                inventoriesReleased++;
            }
        }

        static Exception ForgetIntegrator(FlightIntegrator __instance, Exception __exception)
        {
            foreach (var remove in DropScratch)
                if (remove(__instance)) cacheReleased++;
            return __exception;
        }

        static void Report()
        {
            Debug.Log("[StockOverEngineering] flight-managed-lifetime inventories=" + inventoriesReleased +
                " caches=" + cacheReleased);
        }
    }
}
