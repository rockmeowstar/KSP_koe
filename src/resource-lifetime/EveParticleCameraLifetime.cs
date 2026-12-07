using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace KerbalOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    internal sealed class EveParticleCameraLifetime : MonoBehaviour
    {
        private const string IndexContract = "85D69CD8F75F3A85E66601623E080F9599ABF7B4E484E3DB1BCE3D9A01CDECED";
        private const string StartContract = "01345FC0933B171A88D1EFD3F02AC9C77101429ED2DD50323EB3FC016C7FF984";
        private const string DestroyContract = "865F19F5F9A1F52F9543C6AC4DEFAD85E0D62298CE8F24CFEBDE3C5EF30A59CE";
        private const string PostRenderContract = "7C04E4CB3D7E90781896C97F4EEF39A9153DB61A790D212AE1D7C5B00ACBB652";
        private const string RemoveContract = "0027E5CA6B8E9FFEA59121B039255DA79E71943B3889F2C1E186555EB4A56B71";
        private const string AddRendererContract = "5CEFA4D2302DF0DE99275788222D6F396FD22573B54A960AE069A72538D40637";
        private const string PreRenderContract = "FC0AD75CE8AD9CDB385E8300EB45F84388A9CA53644F76DF177F000EB5F9C4B3";
        private static readonly ConditionalWeakTable<object, HashSet<object>> DeferredFields =
            new ConditionalWeakTable<object, HashSet<object>>();
        private static FieldInfo cameraIndex, targetCamera, lightingMaterial;
        private static FieldInfo buffers, fields, rendering, holder;
        private static MethodInfo removeField;
        private static PropertyInfo fieldCount;
        private bool installed;

        private void Awake()
        {
            if (StartupOptions.Enabled("eve-target-lifetime"))
            {
                var renderer = AppDomain.CurrentDomain.GetAssemblies()
                    .Where(assembly => assembly.GetName().Name == "Atmosphere")
                    .Select(assembly => assembly.GetType("Atmosphere.ParticleField+ParticleFieldRenderer", false))
                    .FirstOrDefault(type => type != null);
                if (renderer != null && Install(renderer))
                {
                    SceneManager.sceneUnloaded += OnSceneUnloaded;
                    installed = true;
                    DontDestroyOnLoad(gameObject);
                }
            }
            if (!installed) Destroy(this);
        }

        private void OnDestroy()
        {
            if (installed) SceneManager.sceneUnloaded -= OnSceneUnloaded;
        }

        private static bool Install(Type renderer)
        {
            var destroy = AccessTools.DeclaredMethod(renderer, "OnDestroy", Type.EmptyTypes);
            var postRender = AccessTools.DeclaredMethod(renderer, "OnPostRender", Type.EmptyTypes);
            var remove = AccessTools.DeclaredMethod(renderer.DeclaringType, "Remove", Type.EmptyTypes);
            if (!MethodContract.Matches(AccessTools.DeclaredMethod(renderer, "EnableForThisFrame"), IndexContract) ||
                !MethodContract.Matches(AccessTools.DeclaredMethod(renderer, "Start", Type.EmptyTypes), StartContract) ||
                !MethodContract.Matches(destroy, DestroyContract) ||
                !MethodContract.Matches(postRender, PostRenderContract) ||
                !MethodContract.Matches(AccessTools.DeclaredMethod(renderer, "AddRenderer"), AddRendererContract) ||
                !MethodContract.Matches(AccessTools.DeclaredMethod(renderer, "OnPreRender"), PreRenderContract) ||
                !MethodContract.Matches(remove, RemoveContract) || !BindFields(renderer))
                return false;

            foreach (var target in new[] { destroy, postRender, remove })
            {
                var prior = Harmony.GetPatchInfo(target);
                if (prior != null && (prior.Prefixes.Count != 0 || prior.Postfixes.Count != 0 || prior.Transpilers.Count != 0))
                    return false;
            }

            var harmony = new Harmony("koe.eve.particle-camera-lifetime");
            try
            {
                var dispose = new HarmonyMethod(typeof(EveParticleCameraLifetime), "RewriteDrawCleanup");
                harmony.Patch(destroy, postfix: new HarmonyMethod(typeof(EveParticleCameraLifetime), "RetireRenderer"),
                    transpiler: dispose);
                harmony.Patch(remove, postfix: new HarmonyMethod(typeof(EveParticleCameraLifetime), "RetireField"));
                harmony.Patch(postRender, postfix: new HarmonyMethod(typeof(EveParticleCameraLifetime), "FinishDraws"),
                    transpiler: dispose);
                return true;
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(harmony.Id);
                Debug.LogWarning("[KOE EVE Particles] Camera lifetime unavailable: " + error.Message);
                return false;
            }
        }

        private static bool BindFields(Type renderer)
        {
            cameraIndex = AccessTools.DeclaredField(renderer, "CameraToParticleFieldRendererRenderer");
            targetCamera = AccessTools.DeclaredField(renderer, "targetCamera");
            lightingMaterial = AccessTools.DeclaredField(renderer, "particleFieldLightingMaterial");
            buffers = AccessTools.DeclaredField(renderer, "commandBuffersAdded");
            fields = AccessTools.DeclaredField(renderer, "particleFields");
            rendering = AccessTools.DeclaredField(renderer, "renderingEnabled");
            holder = AccessTools.DeclaredField(renderer.DeclaringType, "fieldHolderGO");
            if (fields == null || fields.FieldType != typeof(HashSet<>).MakeGenericType(renderer.DeclaringType))
                return false;
            removeField = fields.FieldType.GetMethod("Remove", new[] { renderer.DeclaringType });
            fieldCount = fields.FieldType.GetProperty("Count");
            return removeField != null && fieldCount != null && cameraIndex != null && cameraIndex.IsStatic &&
                cameraIndex.FieldType == typeof(Dictionary<,>).MakeGenericType(typeof(Camera), renderer) &&
                targetCamera != null && !targetCamera.IsStatic && targetCamera.FieldType == typeof(Camera) &&
                lightingMaterial != null && !lightingMaterial.IsStatic && lightingMaterial.FieldType == typeof(Material) &&
                buffers != null && !buffers.IsStatic && buffers.FieldType == typeof(List<CommandBuffer>) &&
                rendering != null && !rendering.IsStatic && rendering.FieldType == typeof(bool) &&
                holder != null && !holder.IsStatic && holder.FieldType == typeof(GameObject);
        }

        private static void RetireRenderer(object __instance)
        {
            DeferredFields.Remove(__instance);
            // Upstream can skip its detach loop once the camera itself has been destroyed.
            DisposeDraws((List<CommandBuffer>)buffers.GetValue(__instance));
            var index = (IDictionary)cameraIndex.GetValue(null);
            var camera = (Camera)targetCamera.GetValue(__instance);
            RemoveOwnedEntry(index, camera, __instance);

            var material = (Material)lightingMaterial.GetValue(__instance);
            if (material != null) Destroy(material);
            lightingMaterial.SetValue(__instance, null);
        }

        private static IEnumerable<CodeInstruction> RewriteDrawCleanup(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var clear = AccessTools.DeclaredMethod(typeof(List<CommandBuffer>), "Clear", Type.EmptyTypes);
            var detach = AccessTools.DeclaredMethod(typeof(Camera), "RemoveCommandBuffer",
                new[] { typeof(CameraEvent), typeof(CommandBuffer) });
            int index = code.FindIndex(item => item.Calls(clear));
            if (index < 1 || code.Count(item => item.Calls(clear)) != 1 ||
                code[index - 1].opcode != OpCodes.Ldfld || !Equals(code[index - 1].operand, buffers) ||
                !code.Take(index).Any(item => item.Calls(detach)))
                throw new InvalidOperationException("EVE changed how particle draw buffers are detached.");

            code[index].opcode = OpCodes.Call;
            code[index].operand = AccessTools.DeclaredMethod(typeof(EveParticleCameraLifetime), "DisposeDraws");
            return code;
        }

        private static void DisposeDraws(List<CommandBuffer> commands)
        {
            foreach (var command in commands) command.Dispose();
            commands.Clear();
        }

        private static void RetireField(object __instance)
        {
            var index = (IDictionary)cameraIndex.GetValue(null);
            if (index == null) return;
            foreach (var renderer in index.Values)
            {
                if ((UnityEngine.Object)renderer == null) continue;
                if (HasDraws(renderer))
                    DeferredFields.GetOrCreateValue(renderer).Add(__instance);
                else DetachField(renderer, __instance);
            }
        }

        private static void FinishDraws(object __instance)
        {
            HashSet<object> retired;
            if (!DeferredFields.TryGetValue(__instance, out retired) || HasDraws(__instance)) return;
            DeferredFields.Remove(__instance);
            foreach (var field in retired)
            {
                // Apply can rebuild the same particle field before the current camera finishes rendering.
                if ((GameObject)holder.GetValue(field) == null) DetachField(__instance, field);
            }
        }

        private static bool HasDraws(object renderer)
        {
            return ((List<CommandBuffer>)buffers.GetValue(renderer)).Count != 0;
        }

        private static void DetachField(object renderer, object field)
        {
            var active = fields.GetValue(renderer);
            if ((bool)removeField.Invoke(active, new[] { field }) && (int)fieldCount.GetValue(active, null) == 0)
                rendering.SetValue(renderer, false);
        }

        private static void RemoveOwnedEntry(IDictionary index, object key, object owner)
        {
            if (index != null && !ReferenceEquals(key, null) && ReferenceEquals(index[key], owner))
                index.Remove(key);
        }

        private static void OnSceneUnloaded(Scene scene)
        {
            var index = (IDictionary)cameraIndex.GetValue(null);
            if (index == null) return;
            RemoveDeadKeys(index, key =>
            {
                if ((Camera)key != null) return false;
                var owner = index[key];
                if (owner != null) DeferredFields.Remove(owner);
                return true;
            });
        }

        private static void RemoveDeadKeys(IDictionary index, Predicate<object> dead)
        {
            List<object> retired = null;
            foreach (object key in index.Keys)
            {
                if (!dead(key)) continue;
                if (retired == null) retired = new List<object>();
                retired.Add(key);
            }
            if (retired != null)
                foreach (object key in retired) index.Remove(key);
        }
    }
}
