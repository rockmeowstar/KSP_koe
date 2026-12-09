using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class DeferredSsrFix : MonoBehaviour
    {
        private const string PatchId = "StockOverEngineering.Deferred.SsrCleanup";
        private static FieldInfo cameraField, registryField;
        private static HistoryField[] histories, commandHistories;
        private static FieldInfo[] assets;
        internal static string UnavailableReason { get; private set; }
        public static long Released { get; private set; }

        private void Awake()
        {
            Harmony harmony = null;
            try
            {
                var type = AccessTools.TypeByName("Deferred.ScreenSpaceReflections");
                if (type == null)
                {
                    UnavailableReason = "Requires Deferred.";
                    return;
                }
                if (AccessTools.DeclaredMethod(type, "OnDestroy", Type.EmptyTypes) != null)
                {
                    UnavailableReason = "This Deferred build already implements SSR cleanup.";
                    return;
                }
                var cleanup = AccessTools.DeclaredMethod(type, "OnDestory", Type.EmptyTypes);
                var start = AccessTools.DeclaredMethod(type, "Start", Type.EmptyTypes);
                if (!MethodContract.Matches(cleanup, "C8873F4CFD0DDEA40B2B1FB9F627F92FBB0C88EFEC778310F1A0CD21E8B2CFE8") ||
                    !MethodContract.Matches(start, "539141E24D6421150F75D32C2ABC52021025F264A0FE17B06F92E8B52C3706D3"))
                    throw new NotSupportedException("The Deferred SSR camera lifecycle has changed.");

                if (!StartupOptions.Enabled(StartupOptions.DeferredSsrCleanup)) return;
                Bind(type);
                harmony = new Harmony(PatchId);
                harmony.Patch(start, postfix: new HarmonyMethod(typeof(DeferredSsrFix), "Attach"));
                Debug.Log("[SOE Deferred SSR] Restored the SSR destruction callback.");
            }
            catch (Exception error)
            {
                if (harmony != null) harmony.UnpatchAll(PatchId);
                UnavailableReason = error.Message;
                if (StartupOptions.Enabled(StartupOptions.DeferredSsrCleanup))
                    Debug.LogWarning("[SOE Deferred SSR] " + error.Message);
            }
            finally
            {
                StartupOptions.Disarm(this);
            }
        }

        private static void Bind(Type type)
        {
            cameraField = RequireField(type, "targetCamera", typeof(Camera));
            registryField = AccessTools.Field(type, "CameraToSSR");
            if (registryField == null || !registryField.IsStatic ||
                !typeof(IDictionary).IsAssignableFrom(registryField.FieldType))
                throw new NotSupportedException("The Deferred camera registry has changed.");
            histories = new[] {
                new HistoryField(type, "ssrColor", typeof(RenderTexture)),
                new HistoryField(type, "ssrHitDistance", typeof(RenderTexture)),
                new HistoryField(type, "screenColor", typeof(RenderTexture)),
                new HistoryField(type, "hiZTextures", typeof(RenderTexture))
            };
            commandHistories = new[] {
                new HistoryField(type, "ssrCommandBuffer", typeof(CommandBuffer)),
                new HistoryField(type, "screenCopyCommandBuffer", typeof(CommandBuffer))
            };
            assets = new[] {
                RequireField(type, "combinedGBufferAndOceanNormalsAndSmoothness", typeof(RenderTexture)),
                RequireField(type, "oceanMask", typeof(RenderTexture)),
                RequireField(type, "ssrMaterial", typeof(Material)),
                RequireField(type, "blurMaterial", typeof(Material)),
                RequireField(type, "generateHiZMaterial", typeof(Material)),
                RequireField(type, "quadMesh", typeof(Mesh))
            };
        }

        private static FieldInfo RequireField(Type owner, string name, Type fieldType)
        {
            var field = AccessTools.Field(owner, name);
            if (field == null || field.FieldType != fieldType)
                throw new NotSupportedException("The Deferred SSR field " + name + " has changed.");
            return field;
        }

        private sealed class HistoryField
        {
            private readonly FieldInfo field, contents;

            internal HistoryField(Type owner, string name, Type itemType)
            {
                field = AccessTools.Field(owner, name);
                contents = field == null ? null : AccessTools.Field(field.FieldType, "array");
                if (contents == null || !contents.FieldType.IsArray ||
                    contents.FieldType.GetArrayRank() != 3 || contents.FieldType.GetElementType() != itemType)
                    throw new NotSupportedException("The Deferred SSR history " + name + " has changed.");
            }

            internal Array Take(object owner)
            {
                var history = field.GetValue(owner);
                field.SetValue(owner, null);
                return history == null ? null : (Array)contents.GetValue(history);
            }
        }

        private static void Attach(Component __instance)
        {
            if (__instance == null) return;
            var camera = cameraField.GetValue(__instance) as Camera;
            var registry = (IDictionary)registryField.GetValue(null);
            if (camera == null || !ReferenceEquals(registry[camera], __instance)) return;
            foreach (var existing in __instance.GetComponents<DeferredSsrOwner>())
                if (ReferenceEquals(existing.Target, __instance)) return;
            __instance.gameObject.AddComponent<DeferredSsrOwner>().Target = __instance;
        }

        internal static void Release(Component owner)
        {
            var camera = cameraField.GetValue(owner) as Camera;
            var registry = (IDictionary)registryField.GetValue(null);
            if (!ReferenceEquals(camera, null) && ReferenceEquals(registry[camera], owner)) registry.Remove(camera);

            var buffers = new HashSet<CommandBuffer>();
            for (int i = 0; i < commandHistories.Length; i++)
            {
                var history = commandHistories[i].Take(owner);
                if (history == null) continue;
                var cameraEvent = i == 0 ? CameraEvent.BeforeImageEffectsOpaque : CameraEvent.AfterForwardAlpha;
                foreach (CommandBuffer buffer in history)
                {
                    if (buffer == null) continue;
                    if (camera != null) camera.RemoveCommandBuffer(cameraEvent, buffer);
                    buffers.Add(buffer);
                }
            }
            foreach (var buffer in buffers) buffer.Dispose();

            var owned = new HashSet<Object>();
            foreach (var field in histories)
            {
                var history = field.Take(owner);
                if (history == null) continue;
                foreach (RenderTexture image in history)
                    if (image != null) owned.Add(image);
            }
            foreach (var field in assets)
            {
                var asset = field.GetValue(owner) as Object;
                field.SetValue(owner, null);
                if (asset != null) owned.Add(asset);
            }
            foreach (var asset in owned)
            {
                var texture = asset as RenderTexture;
                if (texture != null) texture.Release();
                Destroy(asset);
            }
            Released++;
            Debug.Log("[SOE Deferred SSR] Released an SSR owner with " + buffers.Count +
                " command buffers and " + owned.Count + " Unity resources.");
        }
    }

    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class DeferredCameraEventLifetime : MonoBehaviour
    {
        private const string PatchId = "koe.deferred.camera-event-lifetime";
        private static FieldInfo subscriptions;
        private static FieldInfo handler;
        private static MethodInfo cameraChanged;

        private void Awake()
        {
            try
            {
#if KOE_RETOOLED
                if (!StartupOptions.IsSupported) return;
#endif
                var deferred = AccessTools.TypeByName("Deferred.Deferred");
                if (deferred == null) return;
                var updateCameras = AccessTools.DeclaredMethod(deferred, "HandleCameras", Type.EmptyTypes);
                cameraChanged = AccessTools.DeclaredMethod(deferred, "OnCameraChange", new[] { typeof(CameraManager.CameraMode) });
                subscriptions = AccessTools.Field(typeof(EventData<CameraManager.CameraMode>), "events");
                if (updateCameras == null || cameraChanged == null || subscriptions == null) return;
                var record = subscriptions.FieldType.GetGenericArguments();
                if (record.Length != 1 || !typeof(IList).IsAssignableFrom(subscriptions.FieldType)) return;
                handler = AccessTools.Field(record[0], "evt");
                if (handler == null || handler.FieldType != typeof(EventData<CameraManager.CameraMode>.OnEvent)) return;
                new Harmony(PatchId).Patch(updateCameras,
                    transpiler: new HarmonyMethod(typeof(DeferredCameraEventLifetime), "PatchSubscription"));
            }
            catch (Exception error)
            {
                Debug.LogWarning("[KOE Deferred Camera] " + error.Message);
            }
            finally
            {
                StartupOptions.Disarm(this);
            }
        }

        private static IEnumerable<CodeInstruction> PatchSubscription(IEnumerable<CodeInstruction> body)
        {
            var code = new List<CodeInstruction>(body);
            var cameraEvent = AccessTools.Field(typeof(GameEvents), "OnCameraChange");
            var add = AccessTools.DeclaredMethod(typeof(EventData<CameraManager.CameraMode>), "Add");
            int match = -1;
            for (int i = 4; i < code.Count; i++)
            {
                if (!code[i].Calls(add) || code[i - 4].opcode != OpCodes.Ldsfld ||
                    !Equals(code[i - 4].operand, cameraEvent) || code[i - 2].opcode != OpCodes.Ldftn ||
                    !Equals(code[i - 2].operand, cameraChanged) || code[i - 1].opcode != OpCodes.Newobj) continue;
                if (match != -1) return code;
                match = i;
            }
            if (match == -1) return code;
            code[match].opcode = OpCodes.Call;
            code[match].operand = AccessTools.DeclaredMethod(typeof(DeferredCameraEventLifetime), "SubscribeOnce");
            Debug.Log("[KOE Deferred Camera] Deduplicates camera change subscriptions.");
            return code;
        }

        private static void SubscribeOnce(EventData<CameraManager.CameraMode> gameEvent,
            EventData<CameraManager.CameraMode>.OnEvent callback)
        {
            var entries = (IList)subscriptions.GetValue(gameEvent);
            foreach (object entry in entries)
                if (callback.Equals(handler.GetValue(entry))) return;
            gameEvent.Add(callback);
        }
    }

    public sealed class DeferredSsrOwner : MonoBehaviour
    {
        internal Component Target;

        private void Release()
        {
            var owner = Target;
            Target = null;
            if (!ReferenceEquals(owner, null)) DeferredSsrFix.Release(owner);
        }

        private void LateUpdate()
        {
            if (ReferenceEquals(Target, null) || Target != null) return;
            Release();
            Destroy(this);
        }

        private void OnDestroy()
        {
            Release();
        }
    }
}
