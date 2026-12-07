using System;
using System.Collections;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class ScattererShadowLifetime : MonoBehaviour
    {
        private const string PatchId = "StockOverEngineering.Scatterer.ShadowCopyLifetime";
        private static FieldInfo registry;
        private static MethodInfo sceneCallback;
        internal static string UnavailableReason { get; private set; }
        public static long ReleasedBuffers { get; private set; }
        public static long RemovedOwners { get; private set; }

        private void Awake()
        {
            Harmony harmony = null;
            try
            {
                var copier = AccessTools.TypeByName("Scatterer.ShadowMapCopier");
                if (copier == null)
                {
                    UnavailableReason = "Requires Scatterer.";
                    return;
                }
                string hash;
                using (var sha = SHA256.Create())
                using (var stream = File.OpenRead(copier.Assembly.Location))
                    hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (hash != "006d566a236ff9fa55982eac084e7df78ce9f96bd883c7515ee0f00379923850" &&
                    hash != "27d02617cd4ff0b8b105c00b8ad9cce7251955bc26eee4bf1451bbd05390a9b0")
                    throw new NotSupportedException("This Scatterer shadow copier has not been reviewed.");
                if (!StartupOptions.Enabled(StartupOptions.ScattererShadowLifetime)) return;
                var replace = AccessTools.DeclaredMethod(copier, "CreateTextureCopyCB", Type.EmptyTypes);
                var destroy = AccessTools.DeclaredMethod(copier, "OnDestroy", Type.EmptyTypes);
                sceneCallback = AccessTools.DeclaredMethod(copier, "RecreateForSceneChange", new[] { typeof(GameScenes) });
                registry = AccessTools.Field(copier, "instances");
                if (replace == null || destroy == null || sceneCallback == null || registry == null ||
                    !registry.IsStatic || !typeof(IDictionary).IsAssignableFrom(registry.FieldType))
                    throw new NotSupportedException("Scatterer shadow ownership changed.");
                harmony = new Harmony(PatchId);
                harmony.Patch(replace, prefix: new HarmonyMethod(typeof(ScattererShadowLifetime), "BeforeReplace"));
                harmony.Patch(destroy, finalizer: new HarmonyMethod(typeof(ScattererShadowLifetime), "AfterDestroy"));
                Debug.Log("[SOE Scatterer Shadow] Shadow-copy resource cleanup enabled.");
            }
            catch (Exception error)
            {
                if (harmony != null) harmony.UnpatchAll(PatchId);
                UnavailableReason = error.Message;
                if (StartupOptions.Enabled(StartupOptions.ScattererShadowLifetime))
                    Debug.LogWarning("[SOE Scatterer Shadow] " + error.Message);
            }
            finally
            {
                StartupOptions.Disarm(this);
            }
        }

        private static void BeforeReplace(Light ___m_Light, ref CommandBuffer ___textureCopyBuffer,
                                          ref bool ___commandBufferAdded)
        {
            if (___textureCopyBuffer == null) return;
            if (___commandBufferAdded && ___m_Light != null)
                ___m_Light.RemoveCommandBuffer(LightEvent.AfterShadowMap, ___textureCopyBuffer);
            ___commandBufferAdded = false;
            var previous = ___textureCopyBuffer;
            ___textureCopyBuffer = null;
            previous.Dispose();
            ReleasedBuffers++;
        }

        private static Exception AfterDestroy(MonoBehaviour __instance, Light ___m_Light,
                                              ref CommandBuffer ___textureCopyBuffer,
                                              ref bool ___commandBufferAdded, Exception __exception)
        {
            try
            {
                var callback = (EventData<GameScenes>.OnEvent)Delegate.CreateDelegate(
                    typeof(EventData<GameScenes>.OnEvent), __instance, sceneCallback);
                GameEvents.onGameSceneLoadRequested.Remove(callback);
                var instances = (IDictionary)registry.GetValue(null);
                if (!ReferenceEquals(___m_Light, null) && ReferenceEquals(instances[___m_Light], __instance))
                    instances.Remove(___m_Light);
                BeforeReplace(___m_Light, ref ___textureCopyBuffer, ref ___commandBufferAdded);
                RemovedOwners++;
                Debug.Log("[SOE Scatterer Shadow] released=" + ReleasedBuffers + ", owners=" + RemovedOwners);
            }
            catch (Exception error)
            {
                Debug.LogWarning("[SOE Scatterer Shadow] " + error.Message);
            }
            return __exception;
        }
    }
}
