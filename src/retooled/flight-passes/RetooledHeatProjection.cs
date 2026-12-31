using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using KSP.Retooled.Fixes;
using Soe.Menu;
using UnityEngine;

namespace Koe.Retooled
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class RetooledHeatProjection : MonoBehaviour
    {
        private const string Owner = "koe.retooled.heat-projection";
        private const int MinimumManagedParts = 320;
        private const int MinimumNativeParts = 160;
        private static RetooledProjectionKernel.Snapshot[] inputs = new RetooledProjectionKernel.Snapshot[0];
        private static RetooledProjectionKernel.Result[] results = new RetooledProjectionKernel.Result[0];
        private static RetooledProjectionKernel native;
        private static RetooledProjectionKernel.Plane nativePlane;
        private static long nativeRanges;
        private static PhysicsWorkerPool workers;
        private static Vector3d axis;
        private static OcclusionPointRotation rotation;
        private static int mainThread;
        private static bool installed, failed, parallelRequested;
        private static readonly Action<int, int> CalculateBatch = CalculateRange;
        public static long Batches { get; private set; }
        public static long NativeRanges { get { return Interlocked.Read(ref nativeRanges); } }

        private static MethodInfo Target()
        {
            return AccessTools.DeclaredMethod(typeof(FlightIntegrator), "UpdateOcclusionProjections",
                new[] { typeof(List<OcclusionData>), typeof(Vector3) });
        }

        internal static string UnavailableReason
        {
            get
            {
                if (failed) return "The Retooled projection adapter returned to the original path. See KSP.log.";
                if (installed) return null;
                var update = AccessTools.DeclaredMethod(typeof(OcclusionData), "Update", new[] {
                    typeof(Vector3d), typeof(OcclusionPointRotation).MakeByRefType() });
                var compute = AccessTools.DeclaredMethod(typeof(OcclusionProjection), "Compute");
                var plane = AccessTools.DeclaredMethod(typeof(OcclusionPointRotation), "FromDirectionToUp");
                if (!Reviewed(Target(), "897FA278CBCD03CA85F26AD68853407492D5AFB3B1066938DAF249CC7460D6C9") ||
                    !Reviewed(update, "9FDFA9AA44D32BFF2AC3A088F2F7E66D2EA872FAC533CB91457D04E002BE8253") ||
                    !Reviewed(compute, "4276B913CD3C89659FC2F53AA5412023213DB8B1A0B1C9BF026E69A26A80B49B") ||
                    !Reviewed(plane, "CD00A135A676346E3BA35EC5D2FEFF583F2711B402949F59001B81DBE989E40A"))
                    return "Requires the reviewed Retooled heat projection methods.";
                return null;
            }
        }

        private static bool Reviewed(MethodInfo method, string fingerprint)
        {
            return MethodContract.Matches(method, fingerprint) && Harmony.GetPatchInfo(method) == null;
        }

        private void Awake()
        {
            if (!StartupOptions.Enabled("physics")) return;
            parallelRequested = Environment.ProcessorCount >= 3 && StartupOptions.Enabled(StartupOptions.MultiCorePhysics);
            bool nativeRequested = StartupOptions.Enabled(StartupOptions.SimdHeatProjection);
            if (!parallelRequested && !nativeRequested) return;
            string reason = UnavailableReason;
            if (reason != null) { Debug.LogWarning("[KOE Retooled Heat] " + reason); return; }
            var harmony = new Harmony(Owner);
            try
            {
                mainThread = Thread.CurrentThread.ManagedThreadId;
                if (nativeRequested)
                {
                    try { native = RetooledProjectionKernel.Open(Path.Combine(StartupOptions.DataDirectory, "Payloads", "KoeRetooledHeatProjection.dll.bin")); }
                    catch (Exception error) { Debug.LogWarning("[KOE Retooled Heat] Managed projection selected: " + error.GetBaseException().Message); }
                }
                if (native == null && !parallelRequested) return;
                harmony.Patch(Target(), prefix: new HarmonyMethod(typeof(RetooledHeatProjection), nameof(Project)));
                installed = true;
                GameEvents.onGameSceneLoadRequested.Add(SceneRequested);
                DontDestroyOnLoad(gameObject);
                Debug.Log("[KOE Retooled Heat] " + (native == null ? "Managed parallel" : "SSE2 batch") + " projection installed for large vessels.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                if (native != null) { native.Dispose(); native = null; }
                failed = true;
                Debug.LogWarning("[KOE Retooled Heat] " + error.GetBaseException());
            }
        }

        private static bool Project(FlightIntegrator __instance, List<OcclusionData> __0, Vector3 __1,
            int ___partThermalDataCount, ref int __result)
        {
            int count = ___partThermalDataCount;
            if (failed || Thread.CurrentThread.ManagedThreadId != mainThread || count < (native == null ? MinimumManagedParts : MinimumNativeParts) ||
                count != __instance.partThermalDataList.Count || __0.Count != count) return true;
            int lanes = !parallelRequested ? 1 : native == null
                ? PhysicsWorkerPool.SelectLaneCount(count, Environment.ProcessorCount)
                : PhysicsWorkerPool.SelectNativeLaneCount(count, Environment.ProcessorCount, 1024);
            if (lanes == 1 && native == null) return true;
            try
            {
                if (inputs.Length < count)
                {
                    int capacity = Math.Max(count, inputs.Length * 2);
                    inputs = new RetooledProjectionKernel.Snapshot[capacity];
                    results = new RetooledProjectionKernel.Result[capacity];
                }
                axis = __1;
                rotation = OcclusionPointRotation.FromDirectionToUp(axis);
                if (native != null) nativePlane = RetooledProjectionKernel.GetPlane(rotation);
                for (int i = count - 1; i >= 0; i--)
                {
                    var part = __0[i]?.part;
                    if (part == null) return true;
                    var transform = part.partTransform;
                    if (transform == null) return true;
                    var cubes = part.DragCubes;
                    if (cubes == null) return true;
                    inputs[i] = new RetooledProjectionKernel.Snapshot { Matrix = transform.localToWorldMatrix,
                        Center = cubes.WeightedCenter, Size = cubes.WeightedSize, Area = cubes.CrossSectionalArea,
                        Taper = cubes.TaperDot, Depth = cubes.Depth };
                }
                // Worker threads only read copied value types and call the
                // reviewed pure Retooled projection math. Publication is serial.
                if (lanes == 1) CalculateRange(0, count);
                else
                {
                    if (workers == null) workers = new PhysicsWorkerPool();
                    workers.Run(count, lanes, CalculateBatch);
                }
            }
            catch (Exception error)
            {
                failed = true;
                Debug.LogWarning("[KOE Retooled Heat] " + error.GetBaseException());
                return true;
            }

            bool sort = false;
            double previousDepth = double.PositiveInfinity;
            for (int i = count - 1; i >= 0; i--)
            {
                var data = __0[i];
                ref var input = ref inputs[i];
                ref var result = ref results[i];
                data.boundsCenter = input.Center;
                data.centroidDot = result.Centroid;
                data.projectedCenter = result.Center;
                data.minimumDot = result.Bounds.MinDepth;
                data.maximumDot = result.Bounds.MaxDepth;
                data.minExtents = new Vector2((float)result.Bounds.MinX, (float)result.Bounds.MinZ);
                data.maxExtents = new Vector2((float)result.Bounds.MaxX, (float)result.Bounds.MaxZ);
                data.extents = (data.maxExtents - data.minExtents) * 0.5f;
                data.center = data.minExtents + data.extents;
                data.projectedArea = input.Area;
                data.invFineness = input.Taper;
                data.maxWidthDepth = input.Depth;
                data.projectedRadius = result.Radius;
                sort |= previousDepth < result.Bounds.MaxDepth;
                previousDepth = result.Bounds.MaxDepth;
            }
            if (sort) __0.Sort();
            __result = count - 1;
            Batches++;
            return false;
        }

        private static void CalculateRange(int begin, int end)
        {
            if (native != null && native.TryProject(inputs, results, begin, end, axis, nativePlane))
            {
                Interlocked.Increment(ref nativeRanges);
                return;
            }
            for (int i = begin; i < end; i++)
            {
                results[i] = RetooledProjectionKernel.Managed(ref inputs[i], axis, in rotation);
            }
        }

        private void SceneRequested(GameScenes destination)
        {
            if (workers != null) { workers.Dispose(); workers = null; }
            inputs = new RetooledProjectionKernel.Snapshot[0];
            results = new RetooledProjectionKernel.Result[0];
        }

        private void OnDestroy()
        {
            if (!installed) return;
            GameEvents.onGameSceneLoadRequested.Remove(SceneRequested);
            SceneRequested(GameScenes.MAINMENU);
            if (native != null) { native.Dispose(); native = null; }
        }
    }
}
