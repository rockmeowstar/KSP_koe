using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

public static class BuoyancyPoseFeature
{
    const string Id = "koe.research.buoyancy-pose";
    const int CaptureLimit = 32768;
    static MethodInfo target;
    static Harmony harmony;
    static bool enabled;
    static bool patchApplied;
    static uint calls;
    static long samples, elapsed, applications;
    static BinaryWriter capture;
    static int records;

    public static string Install()
    {
        target = AccessTools.DeclaredMethod(typeof(PartBuoyancy), "FixedUpdate");
        if (target == null || Harmony.GetPatchInfo(target) != null)
            return "Stock PartBuoyancy.FixedUpdate is unavailable or owned by another plugin";
        harmony = new Harmony(Id);
        return "Installed";
    }

    public static string Backend() { return "Managed local reuse of Transform pose within PartBuoyancy.FixedUpdate"; }
    public static long Applications() { return applications; }
    public static long[] ReadCounters() { return new[] { samples, elapsed, 0L, 0L }; }

    public static void SetEnabled(bool value)
    {
        if (patchApplied && enabled == value) return;
        if (patchApplied) harmony.Unpatch(target, HarmonyPatchType.Transpiler, Id);
        enabled = value;
        harmony.Patch(target, transpiler: new HarmonyMethod(typeof(BuoyancyPoseFeature), "Rewrite"));
        patchApplied = true;
    }

    public static void StartCapture(string path)
    {
        if (capture != null) throw new InvalidOperationException("Buoyancy pose capture already open");
        capture = new BinaryWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536));
        capture.Write(0x31535042);
        records = 0;
        // Record the stock reads twice, independently of the requested benchmark route.
        harmony.Unpatch(target, HarmonyPatchType.Transpiler, Id);
        harmony.Patch(target, transpiler: new HarmonyMethod(typeof(BuoyancyPoseFeature), "Rewrite"));
    }

    public static void StopCapture()
    {
        capture.Dispose();
        capture = null;
        harmony.Unpatch(target, HarmonyPatchType.Transpiler, Id);
        if (patchApplied) harmony.Patch(target, transpiler: new HarmonyMethod(typeof(BuoyancyPoseFeature), "Rewrite"));
    }

    static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> input, ILGenerator il)
    {
        var body = new List<CodeInstruction>(input);
        var type = typeof(PartBuoyancy);
        int first = body.FindIndex(x => IsStore(x, type, "centerOfBuoyancy"));
        int second = body.FindIndex(x => IsStore(x, type, "centerOfDisplacement"));
        if (first < 0 || second <= first || second - first != 23)
            throw new InvalidOperationException("Unexpected buoyancy center layout");

        var position = AccessTools.PropertyGetter(typeof(Transform), "position");
        var rotation = AccessTools.PropertyGetter(typeof(Transform), "rotation");
        int posA = FindRead(body, 0, first, position);
        int rotA = FindRead(body, posA + 1, first, rotation);
        int posB = FindRead(body, first + 1, second, position);
        int rotB = FindRead(body, posB + 1, second, rotation);

        int begin = posA - 4;
        for (int i = begin; i <= second; i++)
        {
            var instruction = body[i];
            var invoked = instruction.operand as MethodInfo;
            bool pureCall = invoked != null &&
                ((invoked.DeclaringType == typeof(Quaternion) && invoked.Name == "op_Multiply") ||
                 (invoked.DeclaringType == typeof(Vector3) && invoked.Name == "op_Addition"));
            bool getter = i == posA || i == rotA || i == posB || i == rotB;
            if (instruction.blocks.Count != 0 || (i != begin && instruction.labels.Count != 0) ||
                instruction.opcode.FlowControl == FlowControl.Branch ||
                instruction.opcode.FlowControl == FlowControl.Cond_Branch ||
                (instruction.opcode.FlowControl == FlowControl.Call && !pureCall && !getter) ||
                (instruction.opcode == OpCodes.Stfld && i != first && i != second))
                throw new InvalidOperationException("Unexpected branch inside the buoyancy center block");
        }

        var stamp = il.DeclareLocal(typeof(long));
        var result = new List<CodeInstruction>(body.Count + 16);
        bool recording = capture != null;
        var pos1 = recording || enabled ? il.DeclareLocal(typeof(Vector3)) : null;
        var rot1 = recording || enabled ? il.DeclareLocal(typeof(Quaternion)) : null;
        var pos2 = recording ? il.DeclareLocal(typeof(Vector3)) : null;
        var rot2 = recording ? il.DeclareLocal(typeof(Quaternion)) : null;
        for (int i = 0; i < body.Count; i++)
        {
            if (i == begin)
            {
                var start = new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(BuoyancyPoseFeature),
                    enabled && !recording ? "StartCandidateSample" : "StartSample"));
                start.labels.AddRange(body[i].labels);
                body[i].labels.Clear();
                result.Add(start);
                result.Add(new CodeInstruction(OpCodes.Stloc, stamp));
            }
            if (enabled && !recording && (i == posB - 3 || i == rotB - 3))
            {
                result.Add(new CodeInstruction(OpCodes.Ldloc, i == posB - 3 ? pos1 : rot1));
                i += 3;
            }
            else result.Add(body[i]);
            LocalBuilder save = i == posA ? pos1 : i == rotA ? rot1 : i == posB ? pos2 : i == rotB ? rot2 : null;
            if (save != null)
            {
                result.Add(new CodeInstruction(OpCodes.Dup));
                result.Add(new CodeInstruction(OpCodes.Stloc, save));
            }
            if (i != second) continue;
            result.Add(new CodeInstruction(OpCodes.Ldloc, stamp));
            result.Add(new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(BuoyancyPoseFeature), "FinishSample")));
            if (!recording) continue;
            result.Add(new CodeInstruction(OpCodes.Ldarg_0));
            foreach (var local in new[] { pos1, rot1, pos2, rot2 })
                result.Add(new CodeInstruction(OpCodes.Ldloc, local));
            result.Add(new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(BuoyancyPoseFeature), "Record")));
        }
        return result;
    }

    static bool IsStore(CodeInstruction instruction, Type owner, string fieldName)
    {
        return instruction.opcode == OpCodes.Stfld &&
            Equals(instruction.operand, AccessTools.DeclaredField(owner, fieldName));
    }

    static int FindRead(List<CodeInstruction> body, int minimum, int maximum, MethodInfo getter)
    {
        int found = body.FindIndex(minimum, maximum - minimum, i => i.Calls(getter));
        if (found < 3 || body[found - 3].opcode != OpCodes.Ldarg_0 ||
            !body[found - 2].LoadsField(AccessTools.DeclaredField(typeof(PartBuoyancy), "part")) ||
            !body[found - 1].LoadsField(AccessTools.DeclaredField(typeof(Part), "partTransform")))
            throw new InvalidOperationException("Unexpected Transform read in stock buoyancy");
        return found;
    }

    static long StartSample()
    {
        return (++calls & 63) == 0 ? Stopwatch.GetTimestamp() : 0;
    }

    static long StartCandidateSample()
    {
        applications++;
        return StartSample();
    }

    static void FinishSample(long stamp)
    {
        if (stamp == 0) return;
        elapsed += Stopwatch.GetTimestamp() - stamp;
        samples++;
    }

    static void Record(PartBuoyancy component, Vector3 posA, Quaternion rotA, Vector3 posB, Quaternion rotB)
    {
        if (records++ >= CaptureLimit) return;
        var part = component.GetComponent<Part>();
        Write(posA);
        Write(rotA);
        Write(posB);
        Write(rotB);
        Write(part.CenterOfBuoyancy);
        Write(part.CenterOfDisplacement);
        Write(component.centerOfBuoyancy);
        Write(component.centerOfDisplacement);
    }

    static void Write(Vector3 value)
    {
        capture.Write(value.x);
        capture.Write(value.y);
        capture.Write(value.z);
    }

    static void Write(Quaternion value)
    {
        capture.Write(value.x);
        capture.Write(value.y);
        capture.Write(value.z);
        capture.Write(value.w);
    }
}
