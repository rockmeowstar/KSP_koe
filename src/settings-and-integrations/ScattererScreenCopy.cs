using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class ScattererScreenCopy : MonoBehaviour
    {
        private const string PatchId = "StockOverEngineering.Scatterer.ScreenCopy";
        private static readonly ConditionalWeakTable<Component, Cache> Commands =
            new ConditionalWeakTable<Component, Cache>();
        private static FieldInfo scaledCamera;
        private static PropertyInfo scattererInstance;
        internal static string UnavailableReason { get; private set; }
        public static long Skipped { get; private set; }

        private void Awake()
        {
            Harmony harmony = null;
            try
            {
                var type = AccessTools.TypeByName("Scatterer.ScreenCopyCommandBuffer");
                if (type == null)
                {
                    UnavailableReason = "Requires Scatterer.";
                    return;
                }
                var owner = type.Assembly.GetType("Scatterer.Scatterer", false);
                var rebuild = AccessTools.DeclaredMethod(type, "Reinit", Type.EmptyTypes);
                string hash;
                using (var sha = SHA256.Create())
                using (var stream = File.OpenRead(type.Assembly.Location))
                    hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (hash != "006d566a236ff9fa55982eac084e7df78ce9f96bd883c7515ee0f00379923850" ||
                    owner == null || rebuild == null)
                    throw new NotSupportedException("Scatterer screen-copy command inputs have not been reviewed.");
                if (!StartupOptions.Enabled(StartupOptions.ScattererScreenCopyReuse)) return;
                scattererInstance = AccessTools.Property(owner, "Instance");
                scaledCamera = AccessTools.Field(owner, "scaledSpaceCamera");
                if (scattererInstance == null || scaledCamera == null || Harmony.GetPatchInfo(rebuild) != null)
                    throw new NotSupportedException("An incompatible Scatterer screen-copy implementation is active.");
                harmony = new Harmony(PatchId);
                harmony.Patch(rebuild,
                    prefix: new HarmonyMethod(typeof(ScattererScreenCopy), "Check"),
                    postfix: new HarmonyMethod(typeof(ScattererScreenCopy), "Remember"));
                Debug.Log("[SOE Scatterer Screen Copy] Reuses unchanged detached command lists.");
            }
            catch (Exception error)
            {
                if (harmony != null) harmony.UnpatchAll(PatchId);
                UnavailableReason = error.Message;
                Debug.LogWarning("[SOE Scatterer Screen Copy] " + error.Message);
            }
            finally
            {
                StartupOptions.Disarm(this);
            }
        }

        private sealed class Cache
        {
            internal State Value;
        }

        private struct State
        {
            internal Camera Camera;
            internal CommandBuffer Screen, Depth, Cleanup;
            internal Material DepthMaterial;
            internal RenderingPath Path;
            internal bool Reflection, Hdr, Scaled;
            internal bool Attached;

            internal bool Matches(State other)
            {
                return Camera == other.Camera && ReferenceEquals(Screen, other.Screen) &&
                    ReferenceEquals(Depth, other.Depth) && ReferenceEquals(Cleanup, other.Cleanup) &&
                    DepthMaterial == other.DepthMaterial && Path == other.Path && Reflection == other.Reflection &&
                    Hdr == other.Hdr && Scaled == other.Scaled;
            }
        }

        private static bool Check(Component __instance, Camera ___targetCamera, bool ___hdrEnabled,
                                  bool ___reflectionProbeMode, bool ___isEnabled,
                                  CommandBuffer ___screenCopyCommandBuffer,
                                  CommandBuffer ___scaledDeferredDepthCopyCommandBuffer,
                                  CommandBuffer ___scaledDeferredDepthCleanupCommandBuffer,
                                  Material ___depthCopyMaterial, out State __state)
        {
            __state = default(State);
            if (___targetCamera == null || ___screenCopyCommandBuffer == null ||
                ___scaledDeferredDepthCopyCommandBuffer == null || ___scaledDeferredDepthCleanupCommandBuffer == null)
                return true;
            var scatterer = scattererInstance.GetValue(null, null);
            if (scatterer == null) return true;
            __state = new State {
                Camera = ___targetCamera, Screen = ___screenCopyCommandBuffer,
                Depth = ___scaledDeferredDepthCopyCommandBuffer, Cleanup = ___scaledDeferredDepthCleanupCommandBuffer,
                DepthMaterial = ___depthCopyMaterial, Path = ___targetCamera.actualRenderingPath,
                Reflection = ___reflectionProbeMode, Hdr = ___hdrEnabled, Attached = ___isEnabled,
                Scaled = ___targetCamera == (Camera)scaledCamera.GetValue(scatterer)
            };
            Cache prior;
            if (__state.Attached || !Commands.TryGetValue(__instance, out prior) || !__state.Matches(prior.Value))
                return true;
            Skipped++;
            return false;
        }

        private static void Remember(Component __instance, State __state, bool __runOriginal)
        {
            if (__runOriginal && __state.Camera != null && !__state.Attached)
                Commands.GetValue(__instance, owner => new Cache()).Value = __state;
        }
    }
}
