using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Koe.Rendering;

internal static unsafe class UnixWaterfallMaterialBatchSmoke
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Row
    {
        internal IntPtr Material;
        internal int Property;
        internal float Value;
    }

    [MethodImpl(MethodImplOptions.InternalCall)]
    private static extern void WriteControl(IntPtr material, int property, float value);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Bind(IntPtr method, [MarshalAs(UnmanagedType.LPUTF8Str)] string monoPath);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Apply(Row* rows, int count);

    public static int Main(string[] args)
    {
        Require(args.Length == 2, "Expected a native batch library and an already-loaded Unity Mono library.");
        using (var module = UnixNativeLibrary.Load(args[0], false))
        {
            Require(module != null, "The native batch library did not load.");
            var bind = module.Export<Bind>("BindWaterfallMaterialBatchUnix");
            var apply = module.Export<Apply>("WriteWaterfallMaterialBatch");
            var control = typeof(UnixWaterfallMaterialBatchSmoke).GetMethod("WriteControl", BindingFlags.Static | BindingFlags.NonPublic);
            Require(bind(control.MethodHandle.Value, args[1]) == 1, "Unity Mono did not resolve the registered internal call.");
            float* targets = stackalloc float[4];
            var first = (IntPtr)targets;
            var second = (IntPtr)(targets + 2);
            Row* rows = stackalloc Row[32];
            WriteControl(first, 0, .25f);
            rows[0] = new Row { Material = first, Property = 0, Value = .5f };
            rows[1] = new Row { Material = second, Property = 1, Value = .75f };
            rows[2] = new Row { Material = first, Property = 0, Value = 1f };
            Require(apply(rows, 3) == 3 && targets[0] == 1f && targets[3] == .75f,
                "The delegate changed the order, target, property or value of a material write.");
            rows[0].Value = .25f;
            rows[1].Material = IntPtr.Zero;
            Require(apply(rows, 2) == 0 && targets[0] == 1f, "An invalid batch was applied in part.");

            for (int i = 0; i < 32; i++) rows[i] = new Row { Material = first, Property = 1, Value = i };
            const int repetitions = 10000;
            var watch = Stopwatch.StartNew();
            for (int i = 0; i < repetitions; i++)
                for (int j = 0; j < 32; j++) WriteControl(first, 1, j);
            double serial = watch.Elapsed.TotalMilliseconds;
            watch.Restart();
            for (int i = 0; i < repetitions; i++) apply(rows, 32);
            double batched = watch.Elapsed.TotalMilliseconds;
            Require(targets[1] == 31f, "Incorrect final batched value.");
            Console.WriteLine("PASS: ordered writes, invalid-row rejection and Unity Mono dispatch. " +
                "Synthetic native calls {0:F2} ms individually, {1:F2} ms batched.", serial, batched);
        }
        return 0;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
