using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;
using Waterfall;
#if KOE_RETOOLED
using RendererIdentity = UnityEngine.EntityId;
#else
using RendererIdentity = System.Int32;
#endif

namespace WaterfallWork
{
    public static class WaterfallCompatibility
    {
        private const string BatchOwner = "koe.waterfall.material-batch";
        private const string LifetimeOwner = "koe.waterfall.material-lifetime";
        private const string NumericOwner = "koe.waterfall.numeric-loops";
        private const string ShineFixOwner = "koe.waterfall.shinefix-material-ownership";
        private static readonly WeakPlumeIndex PlumeRenderers = new WeakPlumeIndex();
        private static FieldInfo effectRenderers;
        public static bool Available { get; private set; }
        public static bool LifetimeInstalled { get; private set; }

        public static void Initialize()
        {
#if KOE_RETOOLED
            if (IntPtr.Size == 8 && (Application.platform == RuntimePlatform.WindowsPlayer ||
                Application.platform == RuntimePlatform.LinuxPlayer || Application.platform == RuntimePlatform.OSXPlayer) &&
                Environment.GetEnvironmentVariable("KOE_RETOOLED_WATERFALL_NATIVE_BATCH") == "1")
            {
                try { BindBatch(); }
                catch (Exception error)
                {
                    new Harmony(BatchOwner).UnpatchAll(BatchOwner);
                    MaterialBatchRuntime.ReleaseNativeBridge();
                    Debug.LogWarning("[KOE Waterfall] Unity 6 batch unavailable: " + error);
                }
            }
#else
            if (Application.platform == RuntimePlatform.WindowsPlayer && IntPtr.Size == 8)
            {
                try { BindBatch(); }
                catch (Exception error)
                {
                    new Harmony(BatchOwner).UnpatchAll(BatchOwner);
                    Debug.LogWarning("[KOE Waterfall] Batching unavailable: " + error);
                }
            }
            else Debug.Log("[KOE Waterfall] Portable managed integration; native batching is Windows-only.");
#endif
            try { BindLifetime(); }
            catch (Exception error)
            {
                new Harmony(LifetimeOwner).UnpatchAll(LifetimeOwner);
                Debug.LogWarning("[KOE Waterfall] Material cleanup unavailable: " + error);
            }
            try { BindNumericLoops(); }
            catch (Exception error)
            {
                new Harmony(NumericOwner).UnpatchAll(NumericOwner);
                Debug.LogWarning("[KOE Waterfall] Numeric loop optimization unavailable: " + error);
            }
            try { ShieldPlumeMaterialsFromShineFix(); }
            catch (Exception error)
            {
                new Harmony(ShineFixOwner).UnpatchAll(ShineFixOwner);
                Debug.LogWarning("[KOE Waterfall] ShineFix material ownership guard unavailable: " + error);
            }
        }

        private static void ShieldPlumeMaterialsFromShineFix()
        {
            var shineFix = AppDomain.CurrentDomain.GetAssemblies()
                .Select(assembly => assembly.GetType("ShineFix.Runtime", false)).FirstOrDefault(type => type != null);
            if (shineFix == null) return;
            var initialize = Required(typeof(WaterfallEffect), "InitializeEffect",
                new[] { typeof(ModuleWaterfallFX), typeof(bool), typeof(bool) });
            var patchRenderer = Required(shineFix, "PatchRenderer",
                new[] { typeof(string), typeof(Renderer), typeof(bool), typeof(bool) });
            effectRenderers = AccessTools.DeclaredField(typeof(WaterfallEffect), "effectRenderers");
            if (effectRenderers == null || effectRenderers.FieldType != typeof(List<Renderer>) ||
                initialize.ReturnType != typeof(bool) || patchRenderer.ReturnType != typeof(void))
                throw new InvalidOperationException("Unexpected renderer ownership contract.");
            var harmony = new Harmony(ShineFixOwner);
            harmony.Patch(initialize, postfix: Hook("RecordPlumeRenderers"));
            harmony.Patch(patchRenderer, prefix: Hook("AllowShineFixRenderer"));
            SceneManager.sceneUnloaded += RetireDestroyedPlumeRenderers;
            Debug.Log("[KOE Waterfall] ShineFix leaves existing plume materials with Waterfall.");
        }

        private static void RecordPlumeRenderers(WaterfallEffect __instance, bool __result)
        {
            if (!__result) return;
            foreach (var renderer in (List<Renderer>)effectRenderers.GetValue(__instance))
                if (renderer != null) PlumeRenderers.Record(Identity(renderer), renderer);
        }

        private static bool AllowShineFixRenderer(Renderer __1)
        {
            return ReferenceEquals(__1, null) || !PlumeRenderers.Contains(Identity(__1), __1);
        }

        private static RendererIdentity Identity(Renderer renderer)
        {
#if KOE_RETOOLED
            return renderer.GetEntityId();
#else
            return renderer.GetInstanceID();
#endif
        }

        private static void RetireDestroyedPlumeRenderers(Scene scene)
        {
            PlumeRenderers.RemoveDead(renderer => (Renderer)renderer == null);
        }

        internal sealed class WeakPlumeIndex
        {
            private readonly Dictionary<RendererIdentity, WeakReference> renderers =
                new Dictionary<RendererIdentity, WeakReference>();

            internal void Record(RendererIdentity id, object renderer)
            {
                if (!Contains(id, renderer)) renderers[id] = new WeakReference(renderer);
            }

            internal bool Contains(RendererIdentity id, object renderer)
            {
                WeakReference reference;
                if (!renderers.TryGetValue(id, out reference)) return false;
                var owner = reference.Target;
                if (owner == null) renderers.Remove(id);
                return ReferenceEquals(owner, renderer);
            }

            internal void RemoveDead(Predicate<object> dead)
            {
                List<RendererIdentity> retired = null;
                foreach (var renderer in renderers)
                {
                    if (!dead(renderer.Value.Target)) continue;
                    if (retired == null) retired = new List<RendererIdentity>();
                    retired.Add(renderer.Key);
                }
                if (retired != null)
                    foreach (RendererIdentity id in retired) renderers.Remove(id);
            }
        }

        private static MethodInfo Required(Type type, string name, Type[] signature = null)
        {
            var method = AccessTools.DeclaredMethod(type, name, signature);
            if (method == null || method.GetMethodBody() == null)
                throw new MissingMethodException(type.FullName, name);
            return method;
        }

        private static HarmonyMethod Hook(string name)
        {
            return new HarmonyMethod(typeof(WaterfallCompatibility), name);
        }

        private static void BindBatch()
        {
            var effect = typeof(WaterfallEffect);
            var update = Required(effect, "Update", new[] { typeof(ulong).MakeByRefType() });
            var dispatch = Required(effect, "UpdateIntegratorArray");
            if (dispatch.IsGenericMethodDefinition)
                dispatch = dispatch.MakeGenericMethod(typeof(EffectIntegrator));
            var intensity = Required(effect, "UpdateIntegratorArray_TestIntensity");
            var apply = Required(typeof(EffectFloatIntegrator), "Apply", Type.EmptyTypes);
            var originalUpdate = PatchProcessor.GetOriginalInstructions(update);
            if (!originalUpdate.Any(i => i.Calls(dispatch)) || !originalUpdate.Any(i => i.Calls(intensity)))
                throw new InvalidOperationException("Unexpected Waterfall integrator dispatch.");
            RewriteDispatch(PatchProcessor.GetOriginalInstructions(dispatch));
            RewriteDispatch(PatchProcessor.GetOriginalInstructions(intensity));
            RewriteApply(PatchProcessor.GetOriginalInstructions(apply));
            if (MaterialBatchRuntime.EffectsEnabled)
            {
                MaterialBatchRuntime.BindNativeBridge();
                var harmony = new Harmony(BatchOwner);
                harmony.Patch(dispatch, transpiler: Hook("RewriteDispatch"));
                harmony.Patch(intensity, transpiler: Hook("RewriteDispatch"));
                harmony.Patch(apply, transpiler: Hook("RewriteApply"));
                harmony.Patch(update, prefix: Hook("BeginEffect"), finalizer: Hook("EndEffect"));
                MaterialBatchRuntime.BindSceneLifecycle();
                Debug.Log("[KOE Waterfall] Material batch hooks installed.");
            }
            Available = true;
        }

        private static void BindLifetime()
        {
            if (!MaterialBatchRuntime.EffectsEnabled) return;
#if KOE_RETOOLED
            if (!Koe.Retooled.RetooledOptions.Enabled("waterfall-lifetime")) return;
#endif
            var effect = typeof(WaterfallEffect);
            var initialize = Required(effect, "InitializeEffect",
                new[] { typeof(ModuleWaterfallFX), typeof(bool), typeof(bool) });
            if (initialize.ReturnType != typeof(bool))
                throw new InvalidOperationException("Unexpected Waterfall initialization return type.");
            var cleanup = Required(effect, "CleanupEffect", Type.EmptyTypes);
            var destroy = Required(typeof(ModuleWaterfallFX), "OnDestroy", Type.EmptyTypes);
            var original = AccessTools.PropertyGetter(typeof(Renderer), "material");
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                                       BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
            var sites = effect.Assembly.GetTypes().Where(type => !type.IsNested && !type.ContainsGenericParameters)
                .SelectMany(type => type.GetConstructors(flags).Cast<MethodBase>().Concat(
                    type.GetMethods(flags).Where(method => method == initialize || method.Name == "Init" ||
                                                               method.Name == "Initialize")))
                .Where(method => !method.ContainsGenericParameters && method.GetMethodBody() != null)
                .Where(method => PatchProcessor.GetOriginalInstructions(method).Any(i => i.Calls(original)))
                .ToArray();
            if (!sites.Contains(initialize) || sites.Length < 4)
                throw new InvalidOperationException("Unexpected Waterfall material initialization sites.");
            var harmony = new Harmony(LifetimeOwner);
            foreach (var site in sites) harmony.Patch(site, transpiler: Hook("RewriteMaterialGetter"));
            harmony.Patch(initialize, prefix: Hook("BeginInitialization"), finalizer: Hook("EndInitialization"));
            harmony.Patch(cleanup, postfix: Hook("AfterCleanup"));
            harmony.Patch(destroy, prefix: Hook("BeforeDestroy"));
            LifetimeInstalled = true;
            Available = true;
            Debug.Log("[KOE Waterfall] Material cleanup hooks installed.");
        }

        private static void BindNumericLoops()
        {
            if (!MaterialBatchRuntime.EffectsEnabled) return;
#if KOE_RETOOLED
            if (!Koe.Retooled.RetooledOptions.Enabled("waterfall-numeric")) return;
#endif
            var harmony = new Harmony(NumericOwner);
            var floatUpdate = Required(typeof(EffectIntegrator_Float), "Update", Type.EmptyTypes);
            var vectorUpdate = Required(typeof(EffectIntegrator_Vector3), "Update", Type.EmptyTypes);
            harmony.Patch(floatUpdate, transpiler: Hook("RewriteFloatLoop"));
            harmony.Patch(vectorUpdate, transpiler: Hook("RewriteVectorLoop"));
            Debug.Log("[KOE Waterfall] Single-element numeric loops installed.");
        }

        private static void BeginEffect(out bool __state)
        {
            MaterialBatchRuntime.BeginEffect();
            __state = true;
        }

        private static void EndEffect(bool __state)
        {
            if (__state) MaterialBatchRuntime.EndEffect();
        }

        private static void BeginInitialization(WaterfallEffect __instance, out WaterfallEffect __state)
        {
            __state = WaterfallMaterialLifetime.BeginInitialization(__instance);
        }

        private static void EndInitialization(WaterfallEffect __state, bool __result, Exception __exception)
        {
            WaterfallMaterialLifetime.EndInitialization(__state, __exception == null && __result);
        }

        private static void AfterCleanup(WaterfallEffect __instance)
        {
            WaterfallMaterialLifetime.ReleaseEffect(__instance);
        }

        private static void BeforeDestroy(ModuleWaterfallFX __instance)
        {
            WaterfallMaterialLifetime.ReleaseModule(__instance);
        }

        private static List<CodeInstruction> RewriteDispatch(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            Replace(code, AccessTools.DeclaredMethod(typeof(EffectIntegrator), "Update", Type.EmptyTypes),
                AccessTools.DeclaredMethod(typeof(MaterialBatchRuntime), "UpdateIntegrator"), 1);
            return code;
        }

        private static IEnumerable<CodeInstruction> RewriteFloatLoop(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            ReplaceCopy(code, typeof(float));
            var original = AccessTools.DeclaredMethod(typeof(EffectIntegrator), "Integrate",
                new[] { typeof(EffectModifierMode), typeof(float[]), typeof(float[]) });
            var replacement = AccessTools.DeclaredMethod(typeof(WaterfallNumericKernels), "IntegrateScalars");
            ReplaceStatic(code, original, replacement);
            return code;
        }

        private static IEnumerable<CodeInstruction> RewriteVectorLoop(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            ReplaceCopy(code, typeof(Vector3));
            return code;
        }

        private static void ReplaceCopy(List<CodeInstruction> code, Type element)
        {
            var original = AccessTools.DeclaredMethod(typeof(Array), "Copy",
                new[] { typeof(Array), typeof(Array), typeof(int) });
            var replacement = AccessTools.DeclaredMethod(typeof(WaterfallNumericKernels), "CopyInitialValues")
                .MakeGenericMethod(element);
            ReplaceStatic(code, original, replacement);
        }

        private static void ReplaceStatic(List<CodeInstruction> code, MethodInfo original, MethodInfo replacement)
        {
            var site = code.Single(instruction => instruction.opcode == OpCodes.Call && instruction.Calls(original));
            site.operand = replacement;
        }

        private static List<CodeInstruction> RewriteApply(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            Replace(code, AccessTools.DeclaredMethod(typeof(Material), "SetFloat", new[] { typeof(int), typeof(float) }),
                AccessTools.DeclaredMethod(typeof(MaterialBatchRuntime), "SetFloat"), 2);
            Replace(code, AccessTools.PropertySetter(typeof(Renderer), "enabled"),
                AccessTools.DeclaredMethod(typeof(MaterialBatchRuntime), "SetRendererEnabled"), 1);
            return code;
        }

        private static IEnumerable<CodeInstruction> RewriteMaterialGetter(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            Replace(code, AccessTools.PropertyGetter(typeof(Renderer), "material"),
                AccessTools.DeclaredMethod(typeof(WaterfallMaterialLifetime), "GetMaterial"), null);
            return code;
        }

        private static void Replace(List<CodeInstruction> code, MethodInfo original, MethodInfo replacement, int? expected)
        {
            int count = 0;
            foreach (var instruction in code)
            {
                if (instruction.opcode != OpCodes.Callvirt || !instruction.Calls(original)) continue;
                instruction.opcode = OpCodes.Call;
                instruction.operand = replacement;
                count++;
            }
            if (count == 0 || expected.HasValue && count != expected.Value)
                throw new InvalidOperationException("Unexpected call count for " + original);
        }
    }
}
