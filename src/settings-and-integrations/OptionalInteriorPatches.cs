using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using KSP.UI.Screens;
using UnityEngine;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class OptionalInteriorPatches : MonoBehaviour
    {
        private const string Prefix = "StockOverEngineering.Optional.";
        private static readonly Lazy<bool> rendererSupported = new Lazy<bool>(() => CheckFreeIva(
            "FreeIva.InternalModuleFreeIva", "SetIsCurrentModule", new[] { typeof(bool) },
            "AD90300A3F03D3018FE1EB47C54D0DFA31FE794DA7C86FBED8F21E903C5B5F29"));
        private static readonly Lazy<bool> hatchSupported = new Lazy<bool>(() => CheckFreeIva(
            "FreeIva.FreeIvaHatch", "RefreshConnection", Type.EmptyTypes,
            "0F284191F1A74B4EA87DF046E0259F5C88D94E3DCB8FC3E7EB142604D19386A0"));

        internal static bool FreeIvaSupported(string key)
        {
            return key == StartupOptions.FreeIvaHatches ? hatchSupported.Value : rendererSupported.Value;
        }

        private static bool CheckFreeIva(string owner, string method, Type[] parameters, string fingerprint)
        {
            var type = AccessTools.TypeByName(owner);
            return type != null && MethodContract.Matches(AccessTools.DeclaredMethod(type, method, parameters), fingerprint);
        }

        public void Awake()
        {
#if KOE_RETOOLED
            if (!Koe.Retooled.RetooledRuntime.IsReviewedManagedAssembly(typeof(Versioning).Assembly))
            {
                Destroy(this);
                return;
            }
#endif
            if (StartupOptions.Enabled(StartupOptions.FreeIvaRenderers) && FreeIvaSupported(StartupOptions.FreeIvaRenderers))
            {
                Install("FreeIVA renderer visits", FreeIvaVisits.Install);
                Install("FreeIVA connected interiors", FreeIvaInteriorBlock.Install);
                Install("FreeIVA hidden displays", FreeIvaInteriorBlock.InstallGauges);
                if (StartupOptions.Enabled(StartupOptions.FreeIvaSpeed))
                    Install("FreeIVA speed readout", FreeIvaSpeedReadout.Install);
            }
            if (StartupOptions.Enabled(StartupOptions.FreeIvaHatches) && FreeIvaSupported(StartupOptions.FreeIvaHatches))
                Install("FreeIVA hatch refresh", FreeIvaHatchRefresh.Install);
            if (StartupOptions.Enabled(StartupOptions.CameraToolbar) && CameraToolsToolbar.Supported)
                Install("CameraTools toolbar", CameraToolsToolbar.Install);
            Destroy(this);
        }

        private static void Install(string name, Action<Harmony> install)
        {
            var harmony = new Harmony(Prefix + name.Replace(" ", "."));
            try
            {
                install(harmony);
                Debug.Log("[SOE Optional] Installed " + name);
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(harmony.Id);
                Debug.LogWarning("[SOE Optional] Stock path retained for " + name + ": " + error.Message);
            }
        }

        internal static MethodInfo Target(Type type, string name, params Type[] parameters)
        {
            var method = AccessTools.DeclaredMethod(type, name, parameters);
            if (method == null || Harmony.GetPatchInfo(method) != null)
                throw new NotSupportedException("Missing or already patched method: " + name);
            return method;
        }
    }

    internal static class FreeIvaVisits
    {
        [ThreadStatic] private static List<Renderer> available;

        internal static void Install(Harmony harmony)
        {
            var owner = AccessTools.TypeByName("FreeIva.InternalModuleFreeIva");
            var method = OptionalInteriorPatches.Target(owner, "SetIsCurrentModule", typeof(bool));
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(FreeIvaVisits), "Visit"));
        }

        private static bool Visit(InternalModule __instance, bool __0)
        {
            var internalModel = __instance.internalModel;
            if (internalModel == null) return false;
            var model = internalModel.transform.Find("model");
            if (model == null) return false;
            var renderers = available ?? new List<Renderer>();
            available = null;
            try
            {
                model.GetComponentsInChildren<Renderer>(false, renderers);
                int oldQueue = __0 ? 2000 : 999;
                int newQueue = __0 ? 999 : 2000;
                foreach (var renderer in renderers)
                {
                    // Reading .material clones the asset, even for an unrelated queue.
                    var material = renderer.sharedMaterial;
                    if (material != null && material.renderQueue == oldQueue)
                        renderer.material.renderQueue = newQueue;
                }
            }
            finally
            {
                renderers.Clear();
                if (renderers.Capacity <= 512 && available == null) available = renderers;
            }
            return false;
        }
    }

    public sealed class FreeIvaHatchEpoch : MonoBehaviour
    {
        internal MonoBehaviour Owner;
        internal int Frame = -1;

        private void OnDisable() { Frame = -1; }
    }

    internal static class FreeIvaHatchRefresh
    {
        internal static void Install(Harmony harmony)
        {
            var target = OptionalInteriorPatches.Target(AccessTools.TypeByName("FreeIva.FreeIvaHatch"), "RefreshConnection");
            harmony.Patch(target, transpiler: new HarmonyMethod(typeof(FreeIvaHatchRefresh), "Rewrite"));
        }

        internal static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions)
        {
            var start = AccessTools.Method(typeof(MonoBehaviour), "StartCoroutine", new[] { typeof(IEnumerator) });
            var coalesce = AccessTools.Method(typeof(FreeIvaHatchRefresh), "Start");
            int calls = 0;
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(start))
                {
                    calls++;
                    yield return new CodeInstruction(instruction) { opcode = OpCodes.Call, operand = coalesce };
                }
                else yield return instruction;
            }
            if (calls != 1) throw new NotSupportedException("FreeIVA hatch coroutine call changed");
        }

        private static Coroutine Start(MonoBehaviour owner, IEnumerator routine)
        {
            if (!owner.gameObject.activeInHierarchy) return owner.StartCoroutine(routine);
            var epoch = owner.GetComponent<FreeIvaHatchEpoch>();
            if (epoch == null)
            {
                epoch = owner.gameObject.AddComponent<FreeIvaHatchEpoch>();
                epoch.Owner = owner;
            }
            if (!ReferenceEquals(epoch.Owner, owner)) return owner.StartCoroutine(routine);
            int frame = Time.frameCount;
            if (epoch.Frame == frame) return null;
            var result = owner.StartCoroutine(routine);
            if (result != null) epoch.Frame = frame;
            return result;
        }
    }
}
