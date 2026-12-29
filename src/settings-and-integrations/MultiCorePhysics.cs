using System;
#if !KOE_RETOOLED
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using System.Threading;
using HarmonyLib;
using UnityEngine;
#endif

namespace Soe.Menu
{
#if !KOE_RETOOLED
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class MultiCorePhysicsStartup : MonoBehaviour
    {
        private bool subscribed;

        private IEnumerator Start()
        {
            // FlightPasses acquires its Harmony ownership in another MainMenu
            // addon's Awake. Check after that startup sequence has finished.
            yield return null;
            subscribed = MultiCorePhysics.Install(SceneRequested);
            if (subscribed) DontDestroyOnLoad(gameObject);
            else StartupOptions.Disarm(this);
        }

        private void SceneRequested(GameScenes destination)
        {
            MultiCorePhysics.ReleaseBuffers(destination);
        }

        private void OnDestroy()
        {
            if (subscribed)
            {
                GameEvents.onGameSceneLoadRequested.Remove(SceneRequested);
                MultiCorePhysics.Shutdown();
            }
        }
    }
#endif

    internal static class MultiCorePhysics
    {
#if KOE_RETOOLED
        internal static string UnavailableReason { get { return "Available on the supported Windows build of KSP 1.12.5."; } }
        internal static string RunningStatus { get { return null; } }
        internal static string SimdUnavailableReason { get { return UnavailableReason; } }
        internal static string SimdRunningStatus { get { return null; } }
#else
        private const int MinimumParts = 160;
        private const string Owner = "koe.experimental.multicore-physics";
        private const string FlightPassesOwner = "StockOverEngineering.FlightPasses";
        private static readonly string[] OcclusionMethods = {
            "UpdateOcclusionSolar", "UpdateOcclusionBody", "UpdateOcclusionConvection"
        };
        private static readonly Guid StockBuild = new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba");
        private static readonly Guid FlightPassesBuild = new Guid("4b979d27-f28a-4a82-a8a4-ae4bb1010533");
        private static PhysicsWorkerPool workers;
        private static NativeProjection nativeProjection;
        private static NativePlane batchNativePlane;
        private static bool parallelRequested, simdProcessed;
        private static int simdRan;
        private static string simdUnavailable;
        private static bool simdAvailabilityChecked, simdOwnershipChecked;
        private static Vector3d batchAxis;
        private static object batchPlane;
        private static readonly Action<int, int> CalculateBatch = CalculateRange;

        private delegate Envelope Project(ref Matrix4x4 matrix, Vector3 center, Vector3 size, Vector3d axis, object plane);
        private delegate Vector3d WorldAnchor(ref Matrix4x4 matrix, Vector3 center);
        private static Func<Vector3d, object> createPlane;
        private static Project project;
        private static WorldAnchor worldAnchor;
        private static AccessTools.FieldRef<FlightIntegrator, int> thermalCount;
        private static Snapshot[] inputs = new Snapshot[0];
        private static Result[] results = new Result[0];
        private static int mainThread;
        private static bool installed, processed;
        private static string unavailable, failure;

        internal static string RunningStatus
        {
            get
            {
                if (!installed || !parallelRequested || failure != null) return null;
                return processed ? "Ran on this flight." : "Waiting for an eligible heat shielding pass.";
            }
        }

        internal static string UnavailableReason
        {
            get { return failure ?? unavailable; }
        }

        internal static string SimdUnavailableReason
        {
            get
            {
                if (!simdAvailabilityChecked)
                {
                    var assembly = FindFlightPasses();
                    simdUnavailable = CheckAvailability(assembly) ?? NativeProjection.CheckSafely(assembly);
                    simdAvailabilityChecked = true;
                }
                return failure ?? simdUnavailable;
            }
        }
        internal static string SimdRunningStatus
        {
            get { return nativeProjection == null || failure != null ? null : simdProcessed ? "Ran on this flight." : "Waiting for an eligible heat shielding pass."; }
        }

        private static string CheckAvailability(Assembly assembly)
        {
            if (typeof(FlightIntegrator).Module.ModuleVersionId != StockBuild)
                return "Requires the reviewed KSP 1.12.5 flight integrator.";
            if (!StartupOptions.Enabled("physics"))
                return "Enable Physics & Aerodynamics and restart KSP to use this setting.";
            if (assembly == null) return "Requires the matching KOE flight physics module.";
            return OwnsOcclusion(assembly) ? null : "The KOE flight integrator does not own all three heat shielding passes.";
        }

        internal static bool Install(EventData<GameScenes>.OnEvent sceneRequested)
        {
            Assembly assembly = FindFlightPasses();
            string commonUnavailable = CheckAvailability(assembly);
            unavailable = commonUnavailable;
            parallelRequested = StartupOptions.Enabled(StartupOptions.MultiCorePhysics);
            bool simdRequested = StartupOptions.Enabled(StartupOptions.SimdHeatProjection);
            if (simdRequested)
            {
                simdUnavailable = unavailable ?? NativeProjection.CheckSafely(assembly);
                simdAvailabilityChecked = true;
            }
            if (unavailable == null && Environment.ProcessorCount < 3)
                unavailable = "Requires at least three logical processors to leave one available for other game work.";
            if (!parallelRequested && !simdRequested) return false;

            if (commonUnavailable != null)
            {
                Debug.LogWarning("[KOE Physics] " + unavailable);
                return false;
            }

            if (Environment.ProcessorCount < 3 && parallelRequested)
            {
                parallelRequested = false;
            }
            if (simdRequested && simdUnavailable == null)
            {
                try { nativeProjection = NativeProjection.Open(assembly); }
                catch (Exception error)
                {
                    simdUnavailable = "SIMD heat projection could not start. See KSP.log.";
                    Debug.LogWarning("[KOE SIMD Heat] " + error.GetBaseException());
                }
            }
            if (!parallelRequested && nativeProjection == null) return false;

            MethodInfo target = null;
            var harmony = new Harmony(Owner);
            try
            {
                target = AccessTools.DeclaredMethod(assembly.GetType("Soe.FlightPasses.FlightPipeline", true),
                    "PrepareVisibilityOrder", new[] { typeof(FlightIntegrator), typeof(List<OcclusionData>), typeof(Vector3d) });
                if (target == null || Harmony.GetPatchInfo(target) != null)
                    throw new InvalidOperationException("Heat shielding projection already patched or unavailable.");
                BindProjection(assembly);
                thermalCount = AccessTools.FieldRefAccess<FlightIntegrator, int>("partThermalDataCount");
                mainThread = Thread.CurrentThread.ManagedThreadId;
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(MultiCorePhysics), nameof(PrepareVisibilityOrder)));
                installed = true;
                GameEvents.onGameSceneLoadRequested.Add(sceneRequested);
                return true;
            }
            catch (Exception error)
            {
                installed = false;
                failure = "The heat shielding experiment could not start. See KSP.log.";
                if (target != null) harmony.Unpatch(target, HarmonyPatchType.Prefix, Owner);
                if (nativeProjection != null) { nativeProjection.Dispose(); nativeProjection = null; }
                Debug.LogWarning("[KOE Physics] Could not enable multi-core heat shielding: " + error.GetBaseException());
                return false;
            }
        }

        private static bool OwnsOcclusion(Assembly assembly)
        {
            foreach (string name in OcclusionMethods)
            {
                var method = AccessTools.DeclaredMethod(typeof(FlightIntegrator), name, Type.EmptyTypes);
                var patches = method == null ? null : Harmony.GetPatchInfo(method);
                if (patches == null || patches.Owners.Count != 1 ||
                    !patches.Transpilers.Any(patch => patch.owner == FlightPassesOwner &&
                        patch.PatchMethod.DeclaringType.Assembly == assembly))
                    return false;
            }
            return true;
        }

        internal static void ReleaseBuffers(GameScenes destination)
        {
            DisposeBatch();
            processed = false;
            simdProcessed = false;
            simdOwnershipChecked = false;
            if (destination == GameScenes.FLIGHT && !OwnsOcclusion(FindFlightPasses()))
            {
                failure = "Flight patch ownership changed. The experiment is using the serial path.";
                Debug.LogWarning("[KOE Physics] " + failure);
            }
            if (destination == GameScenes.FLIGHT && nativeProjection != null)
            {
                simdUnavailable = NativeProjection.CheckSafely(FindFlightPasses());
                if (simdUnavailable != null)
                {
                    nativeProjection.Dispose();
                    nativeProjection = null;
                    Debug.LogWarning("[KOE SIMD Heat] " + simdUnavailable);
                }
            }
        }

        internal static void DisposeBatch()
        {
            if (workers != null)
            {
                workers.Dispose();
                workers = null;
            }
            inputs = new Snapshot[0];
            results = new Result[0];
            batchPlane = null;
        }

        internal static void Shutdown()
        {
            DisposeBatch();
            if (nativeProjection != null) { nativeProjection.Dispose(); nativeProjection = null; }
        }

        private static Assembly FindFlightPasses()
        {
            return AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly =>
                assembly.GetName().Name == "SOE.FlightPasses" && assembly.ManifestModule.ModuleVersionId == FlightPassesBuild);
        }

        private static bool PrepareVisibilityOrder(FlightIntegrator __0, List<OcclusionData> __1, Vector3d __2)
        {
            if (failure != null || (!parallelRequested && nativeProjection == null) || Thread.CurrentThread.ManagedThreadId != mainThread)
                return true;

            int count = thermalCount(__0);
            if (count < MinimumParts || __1.Count != count) return true;
            int lanes;
            try
            {
                if (nativeProjection != null && !simdOwnershipChecked)
                {
                    simdUnavailable = NativeProjection.CheckSafely(FindFlightPasses());
                    simdOwnershipChecked = true;
                    if (simdUnavailable != null)
                    {
                        nativeProjection.Dispose();
                        nativeProjection = null;
                        if (!parallelRequested) return true;
                    }
                }
                lanes = !parallelRequested ? 1 : nativeProjection == null
                    ? PhysicsWorkerPool.SelectLaneCount(count, Environment.ProcessorCount)
                    : PhysicsWorkerPool.SelectNativeLaneCount(count, Environment.ProcessorCount, 513);
                if (lanes == 1 && nativeProjection == null) return true;

                if (inputs.Length < count)
                {
                    int capacity = Math.Max(count, inputs.Length * 2);
                    inputs = new Snapshot[capacity];
                    results = new Result[capacity];
                }
                object plane = createPlane(__2);
                for (int i = count - 1; i >= 0; --i)
                {
                    var entry = __1[i];
                    var part = entry.part;
                    if (part == null) return true;
                    var transform = part.partTransform;
                    if (transform == null) return true;
                    var cubes = part.DragCubes;
                    if (cubes == null) return true;
                    inputs[i] = new Snapshot
                    {
                        Center = cubes.WeightedCenter,
                        Matrix = transform.localToWorldMatrix,
                        Size = cubes.WeightedSize,
                        Area = cubes.CrossSectionalArea,
                        Taper = cubes.TaperDot,
                        Depth = cubes.Depth
                    };
                }

                batchAxis = __2;
                batchPlane = plane;
                simdRan = 0;
                if (nativeProjection != null) batchNativePlane = nativeProjection.ReadPlane(plane);
                try
                {
                    if (lanes == 1) CalculateRange(0, count);
                    else
                    {
                        if (workers == null) workers = new PhysicsWorkerPool();
                        workers.Run(count, lanes, CalculateBatch);
                    }
                }
                finally
                {
                    batchPlane = null;
                }
            }
            catch (Exception error)
            {
                DisposeBatch();
                failure = "The heat shielding experiment reverted to the serial path. See KSP.log.";
                Debug.LogWarning("[KOE Physics] Returning to serial heat shielding: " + error.GetBaseException());
                return true;
            }

            // Publish in the same order as the serial flight pass, then use its sort condition.
            bool needsSort = false;
            double previousDepth = double.PositiveInfinity;
            for (int i = count - 1; i >= 0; --i)
            {
                var entry = __1[i];
                ref var input = ref inputs[i];
                ref var output = ref results[i];
                entry.boundsCenter = input.Center;
                entry.minimumDot = output.Bounds.MinDepth;
                entry.maximumDot = output.Bounds.MaxDepth;
                entry.centroidDot = output.Centroid;
                entry.projectedCenter = output.Center;
                entry.minExtents = new Vector2((float)output.Bounds.MinX, (float)output.Bounds.MinZ);
                entry.maxExtents = new Vector2((float)output.Bounds.MaxX, (float)output.Bounds.MaxZ);
                entry.extents = (entry.maxExtents - entry.minExtents) * 0.5f;
                entry.center = entry.minExtents + entry.extents;
                entry.projectedArea = input.Area;
                entry.projectedRadius = output.Radius;
                entry.invFineness = input.Taper;
                entry.maxWidthDepth = input.Depth;
                needsSort |= previousDepth < entry.maximumDot;
                previousDepth = entry.maximumDot;
            }
            if (needsSort) __1.Sort();
            if (!processed && lanes > 1)
            {
                processed = true;
                Debug.Log("[KOE Physics] Parallel heat shielding completed for " + count + " parts on " + lanes + " CPU lanes.");
            }
            if (!simdProcessed && simdRan != 0)
            {
                simdProcessed = true;
                Debug.Log("[KOE SIMD Heat] Native heat projection completed for " + count + " parts.");
            }
            return false;
        }

        private static void CalculateRange(int begin, int end)
        {
            if (nativeProjection != null && nativeProjection.TryCalculate(inputs, results, begin, end, batchAxis, batchNativePlane))
            {
                Interlocked.Exchange(ref simdRan, 1);
                return;
            }
            for (int i = begin; i < end; ++i)
                results[i] = Calculate(ref inputs[i], batchAxis, batchPlane);
        }

        private static Result Calculate(ref Snapshot input, Vector3d axis, object plane)
        {
            var bounds = project(ref input.Matrix, input.Center, input.Size, axis, plane);
            var anchor = worldAnchor(ref input.Matrix, input.Center);
            double centroid = Vector3d.Dot(anchor, axis);
            return new Result
            {
                Bounds = bounds,
                Centroid = centroid,
                Center = anchor - centroid * axis,
                Radius = Math.Sqrt(input.Area / Math.PI)
            };
        }

        private static void BindProjection(Assembly assembly)
        {
            var projection = assembly.GetType("Soe.FlightPasses.OcclusionProjection", true);
            var method = AccessTools.DeclaredMethod(projection, "Project");
            var plane = projection.GetNestedType("Plane", BindingFlags.Public | BindingFlags.NonPublic);
            var rotation = AccessTools.DeclaredMethod(assembly.GetType("Soe.FlightPasses.FlightMath", true), "ProjectionRotation");
            var planeConstructor = AccessTools.Constructor(plane, new[] { rotation.ReturnType });
            worldAnchor = (WorldAnchor)Delegate.CreateDelegate(typeof(WorldAnchor), AccessTools.DeclaredMethod(projection, "WorldAnchor"));

            // Reuse the reviewed numeric kernel. The bridge copies its internal plane and returns only value data.
            var makePlane = new DynamicMethod("MakeKoeProjectionPlane", typeof(object), new[] { typeof(Vector3d) }, projection, true);
            var il = makePlane.GetILGenerator();
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Call, AccessTools.PropertyGetter(typeof(Vector3d), "up"));
            il.Emit(OpCodes.Call, rotation);
            il.Emit(OpCodes.Newobj, planeConstructor);
            il.Emit(OpCodes.Box, plane);
            il.Emit(OpCodes.Ret);
            createPlane = (Func<Vector3d, object>)makePlane.CreateDelegate(typeof(Func<Vector3d, object>));

            var bridge = new DynamicMethod("ProjectKoeEnvelope", typeof(Envelope),
                new[] { typeof(Matrix4x4).MakeByRefType(), typeof(Vector3), typeof(Vector3), typeof(Vector3d), typeof(object) },
                projection, true);
            il = bridge.GetILGenerator();
            var localPlane = il.DeclareLocal(plane);
            var bounds = il.DeclareLocal(method.ReturnType);
            il.Emit(OpCodes.Ldarg_S, (byte)4);
            il.Emit(OpCodes.Unbox_Any, plane);
            il.Emit(OpCodes.Stloc, localPlane);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldarg_1);
            il.Emit(OpCodes.Ldarg_2);
            il.Emit(OpCodes.Ldarg_3);
            il.Emit(OpCodes.Ldloca, localPlane);
            il.Emit(OpCodes.Call, method);
            il.Emit(OpCodes.Stloc, bounds);
            foreach (var name in new[] { "MinX", "MinZ", "MaxX", "MaxZ", "MinDepth", "MaxDepth" })
            {
                il.Emit(OpCodes.Ldloca, bounds);
                il.Emit(OpCodes.Ldfld, AccessTools.DeclaredField(method.ReturnType, name));
            }
            il.Emit(OpCodes.Newobj, typeof(Envelope).GetConstructors()[0]);
            il.Emit(OpCodes.Ret);
            project = (Project)bridge.CreateDelegate(typeof(Project));
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Snapshot
        {
            internal Matrix4x4 Matrix;
            internal Vector3 Center, Size;
            internal double Area, Taper, Depth;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Result
        {
            internal Envelope Bounds;
            internal Vector3 Center;
            internal double Centroid, Radius;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Envelope
        {
            internal readonly double MinX, MinZ, MaxX, MaxZ, MinDepth, MaxDepth;

            public Envelope(double minX, double minZ, double maxX, double maxZ, double minDepth, double maxDepth)
            {
                MinX = minX;
                MinZ = minZ;
                MaxX = maxX;
                MaxZ = maxZ;
                MinDepth = minDepth;
                MaxDepth = maxDepth;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePlane
        {
            internal double XX, XY, XZ, ZX, ZY, ZZ;

            public NativePlane(double xx, double xy, double xz, double zx, double zy, double zz)
            {
                XX = xx; XY = xy; XZ = xz;
                ZX = zx; ZY = zy; ZZ = zz;
            }
        }

        // The native library performs only the independent numeric projection.
        // Snapshots, publish order, sorting and the Unity API calls stay managed.
        private sealed class NativeProjection : IDisposable
        {
            private const string ProjectContract = "ED3A59681BB52989B58F03873CDAD20DD2103F6E552CD1F4F92F0DA6D5CAF1F5";
            private const string AnchorContract = "1FBA680DD0FB8A73B050F74F4108CC8DAE4405D7B4F0087130551E0D904655D4";

            [DllImport("kernel32.dll", ExactSpelling = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            private static extern bool IsProcessorFeaturePresent(uint feature);
            [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            private static extern IntPtr LoadLibrary(string path);
            [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
            private static extern IntPtr GetProcAddress(IntPtr module, string name);
            [DllImport("kernel32.dll")]
            private static extern bool FreeLibrary(IntPtr module);

            [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
            private unsafe delegate int ProjectNative(Snapshot* inputs, Result* outputs, int count, double* axis, NativePlane* plane);

            private IntPtr module;
            private readonly ProjectNative kernel;
            internal readonly Func<object, NativePlane> ReadPlane;

            private NativeProjection(IntPtr module, ProjectNative kernel, Func<object, NativePlane> readPlane)
            {
                this.module = module;
                this.kernel = kernel;
                ReadPlane = readPlane;
            }

            private static string LibraryPath()
            {
                string plugin = Path.GetDirectoryName(typeof(MultiCorePhysics).Assembly.Location);
                if (string.IsNullOrEmpty(plugin)) return null;
                string runtime = Path.GetDirectoryName(plugin);
                return string.IsNullOrEmpty(runtime) ? null : Path.Combine(runtime, "PluginData", "Payloads", "KoeHeatProjection.dll.bin");
            }

            internal static string CheckSafely(Assembly assembly)
            {
                try { return Check(assembly); }
                catch (Exception error)
                {
                    Debug.LogWarning("[KOE SIMD Heat] " + error.GetBaseException());
                    return "Could not verify SIMD heat projection support.";
                }
            }

            private static string Check(Assembly assembly)
            {
                if (Application.platform != RuntimePlatform.WindowsPlayer)
                    return "The native SIMD projection backend requires Windows.";
                if (assembly == null) return "Requires the reviewed heat projection calculation.";
                if (IntPtr.Size != 8 || !IsProcessorFeaturePresent(10)) return "Requires an SSE2-capable 64-bit Windows CPU.";
                var projection = assembly.GetType("Soe.FlightPasses.OcclusionProjection");
                var projectMethod = projection == null ? null : AccessTools.DeclaredMethod(projection, "Project");
                var anchorMethod = projection == null ? null : AccessTools.DeclaredMethod(projection, "WorldAnchor");
                if (!MethodContract.Matches(projectMethod, ProjectContract) || !MethodContract.Matches(anchorMethod, AnchorContract))
                    return "Requires the reviewed heat projection calculation.";
                if (Harmony.GetPatchInfo(projectMethod) != null || Harmony.GetPatchInfo(anchorMethod) != null ||
                    typeof(Vector3d).GetConstructors().Any(constructor => Harmony.GetPatchInfo(constructor) != null) ||
                    typeof(Vector3).GetConstructors().Any(constructor => Harmony.GetPatchInfo(constructor) != null) ||
                    Harmony.GetPatchInfo(AccessTools.DeclaredMethod(typeof(Math), "Sqrt", new[] { typeof(double) })) != null ||
                    typeof(Vector3d).GetMethods(BindingFlags.Public | BindingFlags.Static).Any(method =>
                        (method.Name == "Dot" || method.Name == "op_Addition" || method.Name == "op_Subtraction" || method.Name == "op_Multiply" || method.Name == "op_Implicit") && Harmony.GetPatchInfo(method) != null))
                    return "Another plugin modifies the heat projection arithmetic.";
                if (!File.Exists(LibraryPath())) return "The SIMD projection library is unavailable.";
                return null;
            }

            internal static NativeProjection Open(Assembly assembly)
            {
                if (Marshal.SizeOf(typeof(Snapshot)) != 112 || Marshal.SizeOf(typeof(Result)) != 80 || Marshal.SizeOf(typeof(NativePlane)) != 48 ||
                    Marshal.OffsetOf(typeof(Snapshot), "Center").ToInt32() != 64 || Marshal.OffsetOf(typeof(Snapshot), "Area").ToInt32() != 88 ||
                    Marshal.OffsetOf(typeof(Result), "Center").ToInt32() != 48 || Marshal.OffsetOf(typeof(Result), "Centroid").ToInt32() != 64 ||
                    Marshal.OffsetOf(typeof(Result), "Radius").ToInt32() != 72)
                    throw new InvalidOperationException("Unexpected native projection layout.");
                var projection = assembly.GetType("Soe.FlightPasses.OcclusionProjection", true);
                var plane = projection.GetNestedType("Plane", BindingFlags.NonPublic);
                var bridge = new DynamicMethod("ReadKoeNativePlane", typeof(NativePlane), new[] { typeof(object) }, projection, true);
                var il = bridge.GetILGenerator();
                var value = il.DeclareLocal(plane);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Unbox_Any, plane);
                il.Emit(OpCodes.Stloc, value);
                foreach (string name in new[] { "XX", "XY", "XZ", "ZX", "ZY", "ZZ" })
                {
                    il.Emit(OpCodes.Ldloca, value);
                    il.Emit(OpCodes.Ldfld, AccessTools.DeclaredField(plane, name));
                }
                il.Emit(OpCodes.Newobj, typeof(NativePlane).GetConstructor(new[] { typeof(double), typeof(double), typeof(double), typeof(double), typeof(double), typeof(double) }));
                il.Emit(OpCodes.Ret);
                var readPlane = (Func<object, NativePlane>)bridge.CreateDelegate(typeof(Func<object, NativePlane>));
                IntPtr handle = LoadLibrary(LibraryPath());
                if (handle == IntPtr.Zero) throw new InvalidOperationException("Cannot load the packaged SIMD projection library.");
                try
                {
                    IntPtr entry = GetProcAddress(handle, "koe_project_full");
                    if (entry == IntPtr.Zero) throw new InvalidOperationException("Missing SIMD projection export.");
                    return new NativeProjection(handle, (ProjectNative)Marshal.GetDelegateForFunctionPointer(entry, typeof(ProjectNative)), readPlane);
                }
                catch { FreeLibrary(handle); throw; }
            }

            internal unsafe bool TryCalculate(Snapshot[] source, Result[] destination, int begin, int end, Vector3d axis, NativePlane plane)
            {
                double* values = stackalloc double[3];
                values[0] = axis.x; values[1] = axis.y; values[2] = axis.z;
                fixed (Snapshot* input = source)
                fixed (Result* output = destination)
                    return kernel(input + begin, output + begin, end - begin, values, &plane) != 0;
            }

            public void Dispose()
            {
                if (module == IntPtr.Zero) return;
                FreeLibrary(module);
                module = IntPtr.Zero;
            }
        }
#endif
    }
}
