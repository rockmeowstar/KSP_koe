using System;
using System.Diagnostics;
using System.IO;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

public static class CubeAxisAreaFeature
{
    static bool enabled;
    static uint calls;
    static long samples, elapsed, applied;
    static Func<Vector3[]> readDirections;
    static Vector3[] verifiedDirections;
    static BinaryWriter capture;
    static int captured;

    public static string Install()
    {
        var target = AccessTools.DeclaredMethod(typeof(DragCubeList), "GetCubeAreaDir", new[] { typeof(Vector3), typeof(float[]) });
        var field = AccessTools.DeclaredField(typeof(DragCubeList), "faceDirections");
        if (target == null || field == null || field.FieldType != typeof(Vector3[]) ||
            !field.IsStatic || Harmony.GetPatchInfo(target) != null)
            return "Stock six-face area query unavailable or already owned";
        var method = new DynamicMethod("CubeAreaFaceDirections", typeof(Vector3[]), Type.EmptyTypes, typeof(DragCubeList), true);
        var code = method.GetILGenerator();
        code.Emit(OpCodes.Ldsfld, field);
        code.Emit(OpCodes.Ret);
        readDirections = (Func<Vector3[]>)method.CreateDelegate(typeof(Func<Vector3[]>));
        verifiedDirections = readDirections();
        var expected = new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down, Vector3.forward, Vector3.back };
        if (verifiedDirections == null || verifiedDirections.Length != expected.Length) return "Unexpected stock face count";
        for (int i = 0; i < expected.Length; i++)
            if (!verifiedDirections[i].Equals(expected[i])) return "Unexpected stock direction at face " + i;
        new Harmony("koe.research.axis-cube-area").Patch(target,
            prefix: new HarmonyMethod(typeof(CubeAxisAreaFeature), "Before"),
            postfix: new HarmonyMethod(typeof(CubeAxisAreaFeature), "After"));
        return "Installed";
    }

    public static string Backend() { return "Exact ordered three-axis area in stock drag cubes"; }
    public static void SetEnabled(bool value) { enabled = value; }
    public static long Applications() { return applied; }
    public static long[] ReadCounters() { return new[] { samples, elapsed, 0L, 0L }; }

    public static void StartCapture(string path)
    {
        capture = new BinaryWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536));
        capture.Write(0x31414344);
        captured = 0;
    }

    public static void StopCapture()
    {
        capture.Close();
        capture = null;
    }

    static bool Before(Vector3 __0, float[] __1, ref float __result, out long __state)
    {
        __state = (++calls & 63) == 0 ? Stopwatch.GetTimestamp() : 0;
        if (!enabled || capture != null || !ReferenceEquals(readDirections(), verifiedDirections) ||
            !CubeAxisArea.Valid(__0, __1)) return true;
        __result = CubeAxisArea.Evaluate(__0, __1);
        applied++;
        return false;
    }

    static void After(Vector3 __0, float[] __1, float __result, long __state)
    {
        if (__state != 0)
        {
            elapsed += Stopwatch.GetTimestamp() - __state;
            samples++;
        }
        if (capture == null || captured >= 32768 || !ReferenceEquals(readDirections(), verifiedDirections) ||
            !CubeAxisArea.Valid(__0, __1)) return;
        float candidate = CubeAxisArea.Evaluate(__0, __1);
        if (DragPowCache.ToWord(candidate) != DragPowCache.ToWord(__result))
            throw new InvalidDataException("Stock and axis-specialized areas differ in live query " + captured);
        capture.Write(__0.x);
        capture.Write(__0.y);
        capture.Write(__0.z);
        for (int i = 0; i < 6; i++) capture.Write(__1[i]);
        capture.Write(__result);
        capture.Write(candidate);
        captured++;
    }
}
