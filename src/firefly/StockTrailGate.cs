using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Firefly;
using HarmonyLib;
using UnityEngine;

namespace FireflyIdleFix
{
    internal static class StockTrailGate
    {
        private static readonly ConditionalWeakTable<Vessel, EffectOwner> owners =
            new ConditionalWeakTable<Vessel, EffectOwner>();
        private static readonly ConditionalWeakTable<Vessel, EffectOwner>.CreateValueCallback findOwner = FindOwner;
        private static readonly ConditionalWeakTable<AerodynamicsFX, RetiredCameras> retired =
            new ConditionalWeakTable<AerodynamicsFX, RetiredCameras>();
        private static readonly FieldInfo velocityCamera = AccessTools.Field(typeof(FXCamera), "velocityCam");
#if !KOE_RETOOLED
        private static readonly MethodInfo depthSceneSwitch = AccessTools.Method(typeof(FXDepthCamera), "OnSceneSwitch");
        private static readonly MethodInfo depthFitVessel = AccessTools.Method(typeof(FXDepthCamera), "OnCameraDistanceAdjustedToFitVessel");
#endif

        internal static void Bind(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(AerodynamicsFX), "LateUpdate"),
                prefix: new HarmonyMethod(typeof(StockTrailGate), "MaintainCameraOwnership"),
                transpiler: new HarmonyMethod(typeof(StockTrailGate), "FilterCameraDetail"));
#if !KOE_RETOOLED
            harmony.Patch(depthSceneSwitch, prefix: new HarmonyMethod(typeof(StockTrailGate), "DetachDepthEvents"));
#endif
            Debug.Log("[KOE Firefly] Stock atmospheric trail ownership hook installed.");
        }

        private static IEnumerable<CodeInstruction> FilterCameraDetail(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var detail = AccessTools.Field(typeof(AerodynamicsFX), "detailLevel");
            var reads = code.Select((instruction, index) => new { instruction, index })
                .Where(item => item.instruction.opcode == OpCodes.Ldfld && Equals(item.instruction.operand, detail))
                .Select(item => item.index).ToArray();
            if (reads.Length != 3 || reads[0] + 2 >= code.Count ||
                code[reads[0] + 1].opcode != OpCodes.Ldc_I4_0 ||
                (code[reads[0] + 2].opcode != OpCodes.Ble && code[reads[0] + 2].opcode != OpCodes.Ble_S))
                throw new NotSupportedException("KSP's atmospheric camera admission branch changed.");

            var cameraAdmission = code[reads[0]];
            cameraAdmission.opcode = OpCodes.Call;
            cameraAdmission.operand = AccessTools.Method(typeof(StockTrailGate), "CameraDetail");
            return code;
        }

        private static int CameraDetail(AerodynamicsFX stock)
        {
            int detail = stock.detailLevel;
            return detail <= 0 || !FireflyOwnsTrails() ? detail : 0;
        }

        private static bool FireflyOwnsTrails()
        {
            var vessel = FlightGlobals.ActiveVessel;
            if (vessel == null) return false;
            var firefly = owners.GetValue(vessel, findOwner).Module;
#if KOE_RETOOLED
            if (firefly == null || !firefly.isLoaded || firefly.fxVessel == null ||
                firefly.fxVessel.commandBuffer == null)
                return false;
            var material = firefly.fxVessel.material;
            return material != null && material.shader != null && material.shader.isSupported;
#else
            return firefly != null && firefly.isLoaded && firefly.fxVessel != null &&
                firefly.fxVessel.commandBuffer != null;
#endif
        }

        private static EffectOwner FindOwner(Vessel vessel)
        {
            return new EffectOwner { Module = vessel.FindVesselModuleImplementing<AtmoFxModule>() };
        }

#if !KOE_RETOOLED
        private static void DetachDepthEvents(FXDepthCamera __instance)
        {
            var scene = (EventData<GameScenes>.OnEvent)Delegate.CreateDelegate(
                typeof(EventData<GameScenes>.OnEvent), __instance, depthSceneSwitch);
            var fit = (EventData<Vessel, float, Vector3>.OnEvent)Delegate.CreateDelegate(
                typeof(EventData<Vessel, float, Vector3>.OnEvent), __instance, depthFitVessel);
            GameEvents.onGameSceneLoadRequested.Remove(scene);
            GameEvents.OnCameraDistanceAdjustedToFitVessel.Remove(fit);
        }
#endif

        private static void MaintainCameraOwnership(AerodynamicsFX __instance)
        {
            if (!FlightGlobals.ready || !HighLogic.LoadedSceneIsFlight) return;
            RetiredCameras cameras;
            if (FireflyOwnsTrails())
            {
                if (__instance.fxCamera != null && __instance.fxDepthCamera != null &&
                    !retired.TryGetValue(__instance, out cameras))
                    retired.Add(__instance, RetiredCameras.TryRetire(__instance));
            }
            else if (__instance.detailLevel > 0 && retired.TryGetValue(__instance, out cameras))
            {
                if (cameras.Restore(__instance))
                    Debug.Log("[KOE Firefly] Restored stock atmospheric cameras.");
                retired.Remove(__instance);
            }
        }

        private sealed class EffectOwner
        {
            internal AtmoFxModule Module;
        }

        private sealed class RetiredCameras
        {
            private static readonly FieldInfo[] stockTrailFields = typeof(FXCamera).GetFields(
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly);
            private readonly CameraState trail, depth;
            private readonly object[] trailValues;
            private readonly Shader depthShader;

            private RetiredCameras() { }

            private RetiredCameras(FXCamera trailEffect, Camera trailCamera, FXDepthCamera depthEffect)
            {
                trail = new CameraState(trailCamera);
                depth = new CameraState(depthEffect.depthCamera);
                trailValues = Array.ConvertAll(stockTrailFields, field => field.GetValue(trailEffect));
                depthShader = depthEffect.ReplacementShader;
            }

            private static bool Dedicated(Camera camera, MonoBehaviour effect)
            {
                return camera != null && camera.gameObject == effect.gameObject &&
                    camera.transform.childCount == 0 && camera.GetComponents<Component>().Length == 3;
            }

            internal static RetiredCameras TryRetire(AerodynamicsFX stock)
            {
                var trail = stock.fxCamera;
                var depth = stock.fxDepthCamera;
                var trailCamera = trail.GetComponent<Camera>();
                if (!Dedicated(trailCamera, trail) || !Dedicated(depth.depthCamera, depth) ||
                    trail.gameObject == depth.gameObject || velocityCamera == null
#if !KOE_RETOOLED
                    || depthSceneSwitch == null || depthFitVessel == null
#endif
                    )
                    return new RetiredCameras();

                var velocity = velocityCamera.GetValue(trail) as Camera;
                if (velocity != null && (velocity.gameObject == trail.gameObject ||
                    velocity.gameObject == depth.gameObject || velocity.transform.childCount != 0 ||
                    velocity.GetComponents<Component>().Length != 2))
                    return new RetiredCameras();

                var snapshot = new RetiredCameras(trail, trailCamera, depth);

                // FXDepthCamera registers these callbacks in Start and has no OnDestroy cleanup.
#if !KOE_RETOOLED
                DetachDepthEvents(depth);
#endif
                stock.fxCamera = null;
                stock.fxDepthCamera = null;
                DestroyCameraObject(depth.depthCamera);
                DestroyCameraObject(trailCamera);
                if (velocity != null)
                {
#if KOE_RETOOLED
                    // RC41 FXCamera.OnDestroy releases its velocity camera and render texture.
                    DisableCameraObject(velocity);
#else
                    DestroyCameraObject(velocity);
#endif
                }
                Debug.Log("[KOE Firefly] Retired stock atmospheric cameras: " + (velocity == null ? 2 : 3));
                return snapshot;
            }

            private static void DestroyCameraObject(Camera camera)
            {
                DisableCameraObject(camera);
                UnityEngine.Object.Destroy(camera.gameObject);
            }

            private static void DisableCameraObject(Camera camera)
            {
                camera.enabled = false;
                camera.targetTexture = null;
                camera.gameObject.SetActive(false);
            }

            internal bool Restore(AerodynamicsFX stock)
            {
                if (trail == null || stock.fxCamera != null || stock.fxDepthCamera != null) return false;
                var depthCamera = depth.Create();
                var trailCamera = trail.Create();
                var depthEffect = depthCamera.gameObject.AddComponent<FXDepthCamera>();
                depthEffect.depthCamera = depthCamera;
                depthEffect.ReplacementShader = depthShader;
                var trailEffect = trailCamera.gameObject.AddComponent<FXCamera>();
                for (int i = 0; i < stockTrailFields.Length; i++)
                    stockTrailFields[i].SetValue(trailEffect, trailValues[i]);
                stock.fxDepthCamera = depthEffect;
                stock.fxCamera = trailEffect;
                depthCamera.gameObject.SetActive(true);
                trailCamera.gameObject.SetActive(true);
                return true;
            }
        }

        private sealed class CameraState
        {
            private static readonly PropertyInfo[] settings = Array.ConvertAll(new[] {
                "clearFlags", "backgroundColor", "cullingMask", "eventMask", "depth", "depthTextureMode",
                "renderingPath", "allowHDR", "allowMSAA", "useOcclusionCulling", "orthographic",
                "orthographicSize", "nearClipPlane", "farClipPlane", "fieldOfView", "rect",
                "targetDisplay", "targetTexture", "stereoTargetEye", "layerCullSpherical", "layerCullDistances"
            }, name => typeof(Camera).GetProperty(name));
            private readonly string name, tag;
            private readonly int layer;
            private readonly Transform parent;
            private readonly Vector3 localPosition, localScale;
            private readonly Quaternion localRotation;
            private readonly object[] values;

            internal CameraState(Camera camera)
            {
                name = camera.name;
                tag = camera.tag;
                layer = camera.gameObject.layer;
                parent = camera.transform.parent;
                localPosition = camera.transform.localPosition;
                localRotation = camera.transform.localRotation;
                localScale = camera.transform.localScale;
                values = Array.ConvertAll(settings, property => property.GetValue(camera, null));
            }

            internal Camera Create()
            {
                var host = new GameObject(name);
                host.SetActive(false);
                host.tag = tag;
                host.layer = layer;
                host.transform.SetParent(parent, false);
                host.transform.localPosition = localPosition;
                host.transform.localRotation = localRotation;
                host.transform.localScale = localScale;
                var camera = host.AddComponent<Camera>();
                camera.enabled = false;
                for (int i = 0; i < settings.Length; i++)
                    settings[i].SetValue(camera, values[i], null);
                return camera;
            }
        }
    }
}
