using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Soe.Menu;
using UnityEngine;

internal static class PhysicsWorkerPoolTest
{
    private const BindingFlags Static = BindingFlags.Static | BindingFlags.NonPublic;
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessMemoryCounters
    {
        public uint Size, PageFaults;
        public UIntPtr PeakWorkingSet, WorkingSet, PeakPagedPool, PagedPool, PeakNonPagedPool,
            NonPagedPool, Pagefile, PeakPagefile, PrivateUsage;
    }

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();
    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool GetProcessMemoryInfo(IntPtr process, ref ProcessMemoryCounters counters, uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetProcessHandleCount(IntPtr process, out uint handles);

    private static void Require(bool equal, string name)
    {
        if (!equal) throw new Exception(name);
    }

    private static void Stress()
    {
        Require(PhysicsWorkerPool.SelectLaneCount(160, 1) == 1, "Single CPU lane");
        Require(PhysicsWorkerPool.SelectLaneCount(353, 2) == 1, "Dual-logical-CPU reserve");
        Require(PhysicsWorkerPool.SelectLaneCount(353, 3) == 2, "Three-logical-CPU reserve");
        Require(PhysicsWorkerPool.SelectLaneCount(160, 8) == 1, "Small batch skips worker dispatch");
        Require(PhysicsWorkerPool.SelectLaneCount(255, 24) == 1, "Small batch remains serial on a large CPU");
        Require(PhysicsWorkerPool.SelectLaneCount(256, 4) == 2, "First eligible batch reserves two logical CPUs");
        Require(PhysicsWorkerPool.SelectLaneCount(353, 20) == 3, "Standard craft lane budget");
        Require(PhysicsWorkerPool.SelectLaneCount(961, 20) == 3, "Large craft lane budget");
        Require(PhysicsWorkerPool.SelectLaneCount(2000, 20) == 4, "Additional work amortizes another lane");
        Require(PhysicsWorkerPool.SelectNativeLaneCount(512, 20, 513) == 1, "Small native call stays on the caller");
        Require(PhysicsWorkerPool.SelectNativeLaneCount(800, 20, 1024) == 1, "Retooled native split threshold");
        Require(PhysicsWorkerPool.SelectNativeLaneCount(2000, 2, 513) == 1, "Native call reserves a logical CPU");
        Require(PhysicsWorkerPool.SelectNativeLaneCount(2000, 20, 513) == 4, "Large native batch uses four lanes");
        for (int life = 0; life < 4; life++)
        {
            using (var pool = new PhysicsWorkerPool())
            {
                for (int run = 0; run < 300; run++)
                {
                    int n = 1 + (run * 179 % 1200);
                    int lanes = 1 + run % 8;
                    var visits = new int[n];
                    pool.Run(n, lanes, (begin, end) =>
                    {
                        for (int i = begin; i < end; i++)
                            Interlocked.Increment(ref visits[i]);
                    });
                    for (int i = 0; i < n; i++) Require(visits[i] == 1, "Range omitted or duplicated");
                }
                try
                {
                    pool.Run(250, 4, (begin, end) => { throw new ApplicationException("fixture"); });
                    throw new Exception("Worker exception swallowed");
                }
                catch (InvalidOperationException error)
                {
                    Require(error.InnerException is ApplicationException, "Wrong worker exception");
                }
                int sum = 0;
                pool.Run(987, 8, (begin, end) => Interlocked.Add(ref sum, end - begin));
                Require(sum == 987, "Pool did not recover after joining failed job");
                pool.Run(0, 8, (begin, end) => { throw new Exception("Zero work dispatched"); });
            }
        }
        Console.WriteLine("POOL_STRESS_PASS 1200 complete jobs, 4 failures and recoveries, scene-style disposal");
    }

    private static void Memory(string mode)
    {
        Action<int, int> body = (begin, end) =>
        {
            double sum = 0;
            for (int i = begin; i < end; i++) sum += Math.Sqrt(i + 1);
            GC.KeepAlive(sum);
        };
        var options = new ParallelOptions { MaxDegreeOfParallelism = 3 };
        Action previous = () => Parallel.For(0, 3, options, lane => body(961 * lane / 3, 961 * (lane + 1) / 3));
        Action<string> sample = label =>
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            Thread.Sleep(100);
            var counters = new ProcessMemoryCounters { Size = (uint)Marshal.SizeOf(typeof(ProcessMemoryCounters)) };
            uint handles;
            var process = GetCurrentProcess();
            Require(GetProcessMemoryInfo(process, ref counters, counters.Size), "Process memory counters unavailable");
            Require(GetProcessHandleCount(process, out handles), "Process handle count unavailable");
            Console.WriteLine("MEMORY " + mode + " " + label + " private_bytes=" + counters.PrivateUsage.ToUInt64() +
                " working_bytes=" + counters.WorkingSet.ToUInt64() + " handles=" + handles);
        };
        sample("before");
        for (int scene = 1; scene <= 10; scene++)
        {
            if (mode == "previous")
            {
                for (int i = 0; i < 100; i++) previous();
                if (scene == 1 || scene == 10) sample("active-" + scene);
            }
            else
            {
                using (var pool = new PhysicsWorkerPool())
                {
                    for (int i = 0; i < 100; i++) pool.Run(961, 8, body);
                    if (scene == 1 || scene == 10) sample("active-" + scene);
                }
            }
            if (scene == 1 || scene == 10) sample("released-" + scene);
        }
    }

    private static object[] ReadResults(Array results)
    {
        var values = new object[results.Length];
        for (int i = 0; i < results.Length; i++) values[i] = results.GetValue(i);
        return values;
    }

    private static bool Exact(object left, object right)
    {
        Type type = left.GetType();
        if (type == typeof(double))
            return BitConverter.DoubleToInt64Bits((double)left) == BitConverter.DoubleToInt64Bits((double)right);
        if (type == typeof(float))
            return BitConverter.ToInt32(BitConverter.GetBytes((float)left), 0) ==
                   BitConverter.ToInt32(BitConverter.GetBytes((float)right), 0);
        if (type.IsPrimitive) return left.Equals(right);
        foreach (var field in type.GetFields(Fields))
            if (!Exact(field.GetValue(left), field.GetValue(right))) return false;
        return true;
    }

    private static double Time(Action action, int repetitions)
    {
        long start = Stopwatch.GetTimestamp();
        for (int i = 0; i < repetitions; i++) action();
        return (Stopwatch.GetTimestamp() - start) * 1000000.0 / Stopwatch.Frequency / repetitions;
    }

    private static double Median(List<double> values)
    {
        values.Sort();
        return (values[24] + values[25]) / 2;
    }

    private static void ProjectionBenchmark(string directory)
    {
        var settings = Assembly.LoadFrom(Path.Combine(directory, "0_SoeSettings.dll"));
        var flight = Assembly.LoadFrom(Path.Combine(directory, "SOE.FlightPasses.dll"));
        Type physics = settings.GetType("Soe.Menu.MultiCorePhysics", true);
        physics.GetMethod("BindProjection", Static).Invoke(null, new object[] { flight });
        var snapshotType = physics.GetNestedType("Snapshot", BindingFlags.NonPublic);
        var resultType = physics.GetNestedType("Result", BindingFlags.NonPublic);
        var range = (Action<int, int>)Delegate.CreateDelegate(typeof(Action<int, int>), physics.GetMethod("CalculateRange", Static));
        var axis = new Vector3d(0.48, 0.64, 0.6);
        var plane = (Delegate)physics.GetField("createPlane", Static).GetValue(null);
        physics.GetField("batchAxis", Static).SetValue(null, axis);
        physics.GetField("batchPlane", Static).SetValue(null, plane.DynamicInvoke(axis));
        var random = new System.Random(41948);
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(3, Environment.ProcessorCount) };
        using (var csv = new StreamWriter(Path.Combine(directory, "projection-pairs.csv")))
        {
            csv.WriteLine("parts,lanes,pair,serial_us,previous_us,candidate_us");
            foreach (int count in new[] { 160, 353, 961, 2000 })
            {
                Array inputs = Array.CreateInstance(snapshotType, count);
                Array results = Array.CreateInstance(resultType, count);
                for (int i = 0; i < count; i++)
                {
                    object input = Activator.CreateInstance(snapshotType);
                    float angle = (float)(random.NextDouble() * Math.PI * 2);
                    float c = (float)Math.Cos(angle), s = (float)Math.Sin(angle);
                    var matrix = new Matrix4x4();
                    matrix.m00 = c; matrix.m01 = -s; matrix.m10 = s; matrix.m11 = c;
                    matrix.m22 = 1; matrix.m33 = 1;
                    matrix.m03 = i % 17; matrix.m13 = i / 17; matrix.m23 = (float)random.NextDouble() * 5;
                    snapshotType.GetField("Matrix", Fields).SetValue(input, matrix);
                    snapshotType.GetField("Center", Fields).SetValue(input, new Vector3(.3f, -.2f, .81f));
                    snapshotType.GetField("Size", Fields).SetValue(input, new Vector3(1 + i % 3, 2 + i % 7, .5f + i % 5));
                    snapshotType.GetField("Area", Fields).SetValue(input, i % 19 == 0 ? 0.0 : random.NextDouble() * 12);
                    inputs.SetValue(input, i);
                }
                physics.GetField("inputs", Static).SetValue(null, inputs);
                physics.GetField("results", Static).SetValue(null, results);
                range(0, count);
                var reference = ReadResults(results);
                int selected = PhysicsWorkerPool.SelectLaneCount(count, Environment.ProcessorCount);
                if (int.TryParse(Environment.GetEnvironmentVariable("KOE_POOL_BENCH_LANES"), out int overrideLanes))
                    selected = overrideLanes;
                using (var pool = new PhysicsWorkerPool())
                {
                    Action serial = () => range(0, count);
                    Action previous = () => Parallel.For(0, options.MaxDegreeOfParallelism, options, lane =>
                        range(count * lane / options.MaxDegreeOfParallelism, count * (lane + 1) / options.MaxDegreeOfParallelism));
                    Action candidate = () => pool.Run(count, selected, range);
                    foreach (int lanes in new[] { 1, 2, 3, 4, 6, 8 })
                    {
                        Array.Clear(results, 0, count);
                        pool.Run(count, lanes, range);
                        for (int i = 0; i < count; i++) Require(Exact(reference[i], results.GetValue(i)), "Projection bit mismatch");
                    }
                    for (int i = 0; i < 20; i++) { serial(); previous(); candidate(); }
                    var a = new List<double>(); var b = new List<double>(); var d = new List<double>();
                    for (int pair = 0; pair < 50; pair++)
                    {
                        double x, y, z;
                        if (pair % 2 == 0) { x = Time(serial, 8); y = Time(previous, 8); z = Time(candidate, 8); }
                        else { z = Time(candidate, 8); y = Time(previous, 8); x = Time(serial, 8); }
                        a.Add(x); b.Add(y); d.Add(z);
                        csv.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3:F3},{4:F3},{5:F3}", count, selected, pair, x, y, z));
                    }
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture,
                        "PROJECTION_PASS parts={0} lanes={1} median_us serial={2:F2} old={3:F2} candidate={4:F2}",
                        count, selected, Median(a), Median(b), Median(d)));
                }
            }
        }
    }

    private static int Main(string[] args)
    {
        string memoryMode = Environment.GetEnvironmentVariable("KOE_POOL_MEMORY_MODE");
        if (memoryMode == "previous" || memoryMode == "candidate")
        {
            Memory(memoryMode);
            return 0;
        }
        Stress();
        ProjectionBenchmark(Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location));
        return 0;
    }
}
