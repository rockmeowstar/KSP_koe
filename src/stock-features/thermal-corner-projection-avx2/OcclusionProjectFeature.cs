using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

public static class OcclusionProjectFeature
{
    const string Owner = "koe.research.occlusion-project-avx2";
    const int SampleLimit = 8192;
    static MethodInfo target;
    static Harmony harmony;
    static NativeOcclusionProject native;
    static bool enabled;
    static uint calls;
    static long elapsed, sampled, applications;
    static BinaryWriter snapshot;
    static int captured;
    static readonly Vector3[] shadowPoints = new Vector3[8];
    static readonly float[] shadowDots = new float[8];

    public static string Install()
    {
        target = AccessTools.DeclaredMethod(typeof(OcclusionData), "Update", new[] { typeof(Vector3), typeof(bool) });
        if (target == null || Harmony.GetPatchInfo(target) != null)
            return "Stock occlusion projection unavailable or already owned";
        native = NativeOcclusionProject.Load(Environment.GetEnvironmentVariable("KOE_STOCK_NATIVE_FEATURE"));
        if (native == null) return "No compatible native projection kernel";
        harmony = new Harmony(Owner);
        var own = typeof(OcclusionProjectFeature);
        harmony.Patch(target, prefix: new HarmonyMethod(own, "Begin"), postfix: new HarmonyMethod(own, "End"));
        return "Installed";
    }

    public static string Backend() { return (native == null ? "Stock" : native.Backend) + " eight-corner projection with Unity Mono rounding"; }
    public static long Applications() { return applications; }
    public static long[] ReadCounters() { return new[] { sampled, elapsed, 0L, 0L }; }
    public static void SetEnabled(bool value)
    {
        if (value == enabled) return;
        enabled = value;
        if (value) harmony.Patch(target, transpiler: new HarmonyMethod(typeof(OcclusionProjectFeature), "Rewrite"));
        else harmony.Unpatch(target, HarmonyPatchType.Transpiler, Owner);
    }

    public static void StartCapture(string path)
    {
        snapshot = new BinaryWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536));
        snapshot.Write(0x3156434f);
        captured = 0;
    }

    public static void StopCapture()
    {
        snapshot.Close();
        snapshot = null;
    }

    static void Begin(out long __state) { __state = (++calls & 63) == 0 ? Stopwatch.GetTimestamp() : 0; }
    static void End(OcclusionData __instance, Vector3 __0, long __state)
    {
        if (__state != 0)
        {
            elapsed += Stopwatch.GetTimestamp() - __state;
            sampled++;
        }
        if (snapshot == null || captured >= SampleLimit || __instance.part == null || __instance.part.partTransform == null) return;
        var matrix = __instance.part.partTransform.localToWorldMatrix;
        var rotation = Quaternion.FromToRotation(__0, Vector3.up);
        NativeOcclusionProject.Result checkedOutput;
        if (!native.TryProject(ref matrix, __0, OcclusionRotationPlane.FromQuaternion(rotation),
            __instance.boundsVertices, shadowPoints, shadowDots, out checkedOutput)) return;
        if (!Same(checkedOutput.MinimumDot, __instance.minimumDot) || !Same(checkedOutput.MaximumDot, __instance.maximumDot) ||
            !Same(checkedOutput.MinX, __instance.minExtents.x) || !Same(checkedOutput.MinZ, __instance.minExtents.y) ||
            !Same(checkedOutput.MaxX, __instance.maxExtents.x) || !Same(checkedOutput.MaxZ, __instance.maxExtents.y))
            throw new InvalidDataException("Native bounding projection differs at sample " + captured);
        for (int i = 0; i < 8; i++)
        {
            var a = shadowPoints[i];
            var b = __instance.projectedVertices[i];
            if (!Same(a.x, b.x) || !Same(a.y, b.y) || !Same(a.z, b.z) || !Same(shadowDots[i], __instance.projectedDots[i]))
                throw new InvalidDataException("Native corner arithmetic differs at sample " + captured);
        }
        for (int i = 0; i < 16; i++) snapshot.Write(matrix[i]);
        Write(__0);
        snapshot.Write(rotation.x);
        snapshot.Write(rotation.y);
        snapshot.Write(rotation.z);
        snapshot.Write(rotation.w);
        for (int i = 0; i < 8; i++) Write(__instance.boundsVertices[i]);
        snapshot.Write(__instance.minimumDot);
        snapshot.Write(__instance.maximumDot);
        snapshot.Write(__instance.minExtents.x);
        snapshot.Write(__instance.minExtents.y);
        snapshot.Write(__instance.maxExtents.x);
        snapshot.Write(__instance.maxExtents.y);
        for (int i = 0; i < 8; i++) Write(__instance.projectedVertices[i]);
        for (int i = 0; i < 8; i++) snapshot.Write(__instance.projectedDots[i]);
        captured++;
    }

    static bool Same(double a, double b) { return BitConverter.DoubleToInt64Bits(a) == BitConverter.DoubleToInt64Bits(b); }
    static unsafe bool Same(float a, float b) { return *(int*)&a == *(int*)&b; }
    static void Write(Vector3 value) { snapshot.Write(value.x); snapshot.Write(value.y); snapshot.Write(value.z); }

    static bool TryBatch(OcclusionData data, ref Matrix4x4 matrix, Vector3 axis, Quaternion rotation)
    {
        if (snapshot != null) return false;
        NativeOcclusionProject.Result output;
        if (!native.TryProject(ref matrix, axis, OcclusionRotationPlane.FromQuaternion(rotation),
            data.boundsVertices, data.projectedVertices, data.projectedDots, out output)) return false;
        data.minimumDot = output.MinimumDot;
        data.maximumDot = output.MaximumDot;
        data.minExtents = new Vector2(output.MinX, output.MinZ);
        data.maxExtents = new Vector2(output.MaxX, output.MaxZ);
        applications++;
        return true;
    }

    static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> original, ILGenerator il)
    {
        var code = new List<CodeInstruction>(original);
        var max = AccessTools.DeclaredField(typeof(OcclusionData), "maxExtents");
        var extents = AccessTools.DeclaredField(typeof(OcclusionData), "extents");
        var corners = AccessTools.DeclaredField(typeof(OcclusionData), "boundsVertices");
        int start = code.FindIndex(instruction => instruction.StoresField(max)) + 1;
        int loop = code.FindIndex(start + 1, instruction => instruction.LoadsField(corners));
        int end = code.FindIndex(start + 1, instruction => instruction.StoresField(extents)) - 12;
        if (start < 1 || loop <= start + 2 || end <= loop || code[start].opcode != OpCodes.Ldc_I4_0 ||
            code[start + 1].opcode != OpCodes.Stloc_3 || code[start + 2].opcode.FlowControl != FlowControl.Branch ||
            code[loop - 2].opcode != OpCodes.Ldloca_S || code[end].opcode != OpCodes.Ldarg_0 ||
            code[end + 1].opcode != OpCodes.Ldarg_0 || !code[end + 2].LoadsField(max))
            throw new InvalidOperationException("Stock eight-corner extent boundaries changed");
        var destination = il.DefineLabel();
        code[end].labels.Add(destination);
        var entry = new CodeInstruction(OpCodes.Ldarg_0);
        entry.labels.AddRange(code[start].labels);
        entry.blocks.AddRange(code[start].blocks);
        code[start].labels.Clear();
        code[start].blocks.Clear();
        code.InsertRange(start, new[] { entry, new CodeInstruction(OpCodes.Ldloca, code[loop - 2].operand),
            new CodeInstruction(OpCodes.Ldarg_1), new CodeInstruction(OpCodes.Ldloc_2),
            new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(OcclusionProjectFeature), "TryBatch")),
            new CodeInstruction(OpCodes.Brtrue, destination) });
        return code;
    }
}
