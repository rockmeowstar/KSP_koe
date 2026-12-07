using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class CloudParticleResources : MonoBehaviour
    {
        private const string PatchId = "StockOverEngineering.Eve.ParticleResources";
        private const int PoolCapacity = 16;
        private static readonly ConditionalWeakTable<object, Stack<CommandBuffer>> Pools =
            new ConditionalWeakTable<object, Stack<CommandBuffer>>();
        private static readonly ConditionalWeakTable<object, HashSet<object>> RetiringFields =
            new ConditionalWeakTable<object, HashSet<object>>();
        private static FieldInfo buffers, particleFields, rendering, targetCamera, cameras, lightingMaterial;
        private static MethodInfo removeField, clearFieldSet;
        private static PropertyInfo fieldCount;
        private static bool reuseBuffers, clearFields;
        private static int allocated, reused, released, retiredCameraEntries, retiredFields;
        internal static string UnavailableReason { get; private set; }

        private void Awake()
        {
            reuseBuffers = StartupOptions.Enabled(StartupOptions.EveParticleCommandBuffers);
            clearFields = StartupOptions.Enabled(StartupOptions.EveParticleFieldCleanup);
            bool installed = false;
            try
            {
                var assembly = AppDomain.CurrentDomain.GetAssemblies().SingleOrDefault(item =>
                    item.GetName().Name == "Atmosphere" && item.Location.Replace('\\', '/').Contains("/EnvironmentalVisualEnhancements/"));
                var type = assembly == null ? null : assembly.GetType("Atmosphere.ParticleField+ParticleFieldRenderer", false);
                if (type == null) throw new NotSupportedException("Requires a compatible EVE particle renderer.");
                if (!reuseBuffers && !clearFields) return;
                Bind(type);
                var harmony = new Harmony(PatchId);
                if (reuseBuffers)
                    harmony.Patch(AccessTools.DeclaredMethod(type, "AddRenderer"), transpiler: Patch("ReplaceConstructor"));
                harmony.Patch(AccessTools.DeclaredMethod(type, "OnPostRender"), transpiler: Patch("ReplaceClear"));
                harmony.Patch(AccessTools.DeclaredMethod(type, "OnDestroy"), transpiler: Patch("ReplaceClear"),
                    postfix: Patch("OnCameraRemoved"));
                if (clearFields)
                    harmony.Patch(AccessTools.DeclaredMethod(type.DeclaringType, "Remove", Type.EmptyTypes),
                        postfix: Patch("OnFieldRemoved"));
                DontDestroyOnLoad(this);
                installed = true;
            }
            catch (Exception error)
            {
                UnavailableReason = error.Message;
                if (reuseBuffers || clearFields)
                {
                    new Harmony(PatchId).UnpatchAll(PatchId);
                    Debug.LogWarning("[SOE EVE Particle] " + error.Message);
                }
            }
            finally { if (!installed) StartupOptions.Disarm(this); }
        }

        internal static void Bind(Type type)
        {
            buffers = AccessTools.DeclaredField(type, "commandBuffersAdded");
            particleFields = AccessTools.DeclaredField(type, "particleFields");
            rendering = AccessTools.DeclaredField(type, "renderingEnabled");
            targetCamera = AccessTools.DeclaredField(type, "targetCamera");
            cameras = AccessTools.DeclaredField(type, "CameraToParticleFieldRendererRenderer");
            lightingMaterial = AccessTools.DeclaredField(type, "particleFieldLightingMaterial");
            if (buffers == null || buffers.FieldType != typeof(List<CommandBuffer>) || particleFields == null ||
                !particleFields.FieldType.IsGenericType || particleFields.FieldType.GetGenericTypeDefinition() != typeof(HashSet<>) ||
                rendering == null || rendering.FieldType != typeof(bool) || targetCamera == null || targetCamera.FieldType != typeof(Camera) ||
                cameras == null || !cameras.IsStatic || !typeof(IDictionary).IsAssignableFrom(cameras.FieldType) ||
                lightingMaterial == null || lightingMaterial.FieldType != typeof(Material))
                throw new NotSupportedException("EVE changed its particle resource ownership.");
            var removed = AccessTools.DeclaredMethod(type.DeclaringType, "Remove", Type.EmptyTypes);
            removeField = AccessTools.DeclaredMethod(particleFields.FieldType, "Remove", new[] { type.DeclaringType });
            clearFieldSet = AccessTools.DeclaredMethod(particleFields.FieldType, "Clear", Type.EmptyTypes);
            fieldCount = particleFields.FieldType.GetProperty("Count");
            if (removed == null || !removed.IsPublic || removed.IsStatic || removed.ReturnType != typeof(void) ||
                removeField == null || clearFieldSet == null || fieldCount == null)
                throw new NotSupportedException("EVE changed how a particle field is retired.");
            var retirement = PatchProcessor.GetOriginalInstructions(removed);
            foreach (string name in new[] { "fieldHolderGO", "fieldRendererGO" })
            {
                var ownedObject = AccessTools.DeclaredField(type.DeclaringType, name);
                if (ownedObject == null || ownedObject.FieldType != typeof(GameObject) ||
                    retirement.Where((item, index) => index > 0 && item.opcode == OpCodes.Stfld &&
                        Equals(item.operand, ownedObject) && retirement[index - 1].opcode == OpCodes.Ldnull).Count() != 1)
                    throw new NotSupportedException("EVE changed how a particle field retires its GameObjects.");
            }
            var start = PatchProcessor.GetOriginalInstructions(AccessTools.DeclaredMethod(type, "Start"));
            var material = AccessTools.Constructor(typeof(Material), new[] { typeof(Shader) });
            if (start.Where((item, index) => index + 1 < start.Count && item.opcode == OpCodes.Newobj &&
                Equals(item.operand, material) && start[index + 1].opcode == OpCodes.Stfld &&
                Equals(start[index + 1].operand, lightingMaterial)).Count() != 1)
                throw new NotSupportedException("EVE no longer allocates a private particle lighting material.");
        }

        private static HarmonyMethod Patch(string name) { return new HarmonyMethod(typeof(CloudParticleResources), name); }

        private static IEnumerable<CodeInstruction> ReplaceConstructor(IEnumerable<CodeInstruction> input)
        {
            var code = input.Select(item => new CodeInstruction(item)).ToList();
            var ctor = AccessTools.Constructor(typeof(CommandBuffer), Type.EmptyTypes);
            var site = code.Single(item => item.opcode == OpCodes.Newobj && Equals(item.operand, ctor));
            if (site.labels.Count != 0 || site.blocks.Count != 0 ||
                !code.Any(item => item.operand is MethodInfo && ((MethodInfo)item.operand).DeclaringType == typeof(CommandBuffer) &&
                    ((MethodInfo)item.operand).Name == "DrawRenderer"))
                throw new NotSupportedException("EVE changed its particle draw command.");
            code.Insert(code.IndexOf(site), new CodeInstruction(OpCodes.Ldarg_0));
            site.opcode = OpCodes.Call;
            site.operand = AccessTools.DeclaredMethod(typeof(CloudParticleResources), "Rent");
            return code;
        }

        private static IEnumerable<CodeInstruction> ReplaceClear(IEnumerable<CodeInstruction> input)
        {
            var code = input.Select(item => new CodeInstruction(item)).ToList();
            var clear = AccessTools.DeclaredMethod(typeof(List<CommandBuffer>), "Clear");
            var remove = AccessTools.Method(typeof(Camera), "RemoveCommandBuffer", new[] { typeof(CameraEvent), typeof(CommandBuffer) });
            var site = code.Single(item => item.Calls(clear));
            int index = code.IndexOf(site);
            if (index == 0 || code[index - 1].opcode != OpCodes.Ldfld || !Equals(code[index - 1].operand, buffers) ||
                code.FindIndex(item => item.Calls(remove)) < 0 || code.FindIndex(item => item.Calls(remove)) >= index ||
                site.labels.Count != 0 || site.blocks.Count != 0)
                throw new NotSupportedException("EVE changed where particle draw commands are detached.");
            code.Insert(index, new CodeInstruction(OpCodes.Ldarg_0));
            site.opcode = OpCodes.Call;
            site.operand = AccessTools.DeclaredMethod(typeof(CloudParticleResources), "Retire");
            return code;
        }

        private static CommandBuffer Rent(object renderer)
        {
            var pool = Pools.GetOrCreateValue(renderer);
            if (pool.Count == 0)
            {
                ++allocated;
                return new CommandBuffer();
            }
            ++reused;
            return pool.Pop();
        }

        private static void Retire(List<CommandBuffer> active, object renderer)
        {
            if (active.Count != 0)
            {
                var pool = reuseBuffers ? Pools.GetOrCreateValue(renderer) : null;
                foreach (var buffer in active)
                {
                    if (pool != null && pool.Count < PoolCapacity)
                    {
                        buffer.Clear();
                        pool.Push(buffer);
                    }
                    else Release(buffer);
                }
                active.Clear();
            }
            HashSet<object> retiring;
            if (clearFields && RetiringFields.TryGetValue(renderer, out retiring))
            {
                RetiringFields.Remove(renderer);
                foreach (object field in retiring) DetachField(renderer, field);
            }
        }

        private static void OnFieldRemoved(object __instance)
        {
            var lookup = (IDictionary)cameras.GetValue(null);
            if (lookup == null) return;
            foreach (object renderer in lookup.Values)
            {
                if (renderer == null || !(renderer as Object)) continue;
                var active = (List<CommandBuffer>)buffers.GetValue(renderer);
                if (active != null && active.Count != 0)
                    RetiringFields.GetOrCreateValue(renderer).Add(__instance);
                else DetachField(renderer, __instance);
            }
        }

        private static void DetachField(object renderer, object field)
        {
            var set = particleFields.GetValue(renderer);
            if (!(bool)removeField.Invoke(set, new[] { field })) return;
            ++retiredFields;
            if ((int)fieldCount.GetValue(set, null) == 0)
                rendering.SetValue(renderer, false);
        }

        private static void OnCameraRemoved(object __instance)
        {
            var active = (List<CommandBuffer>)buffers.GetValue(__instance);
            if (active != null)
            {
                foreach (var buffer in active) Release(buffer);
                active.Clear();
            }
            Stack<CommandBuffer> pool;
            if (Pools.TryGetValue(__instance, out pool))
            {
                while (pool.Count != 0) Release(pool.Pop());
                Pools.Remove(__instance);
            }
            if (!clearFields) return;
            RetiringFields.Remove(__instance);
            clearFieldSet.Invoke(particleFields.GetValue(__instance), null);
            rendering.SetValue(__instance, false);
            var camera = (Camera)targetCamera.GetValue(__instance);
            var lookup = (IDictionary)cameras.GetValue(null);
            if (lookup != null && !ReferenceEquals(camera, null) && ReferenceEquals(lookup[camera], __instance))
            {
                lookup.Remove(camera);
                ++retiredCameraEntries;
            }
            var material = (Material)lightingMaterial.GetValue(__instance);
            if (material) Object.Destroy(material);
        }

        private static void Release(CommandBuffer buffer)
        {
            buffer.Dispose();
            ++released;
        }

        private void OnApplicationQuit()
        {
            Debug.Log("[SOE EVE Particle] Created " + allocated + ", reused " + reused +
                ", disposed " + released + " command buffers and detached " + retiredCameraEntries +
                " retired cameras and " + retiredFields + " retired fields.");
        }
    }
}
