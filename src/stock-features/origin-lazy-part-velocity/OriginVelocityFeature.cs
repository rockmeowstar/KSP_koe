using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

public static class OriginVelocityFeature
{
    const string Id = "koe.research.origin-lazy-velocity";
    static Harmony harmony;
    static MethodInfo target;
    static bool enabled, rewritten;
    static long passes, elapsed, moved, velocityRequests;

    public static string Install()
    {
        target = AccessTools.DeclaredMethod(typeof(FloatingOrigin), "setOffset", new[] { typeof(Vector3d), typeof(Vector3d) });
        if (target == null || Harmony.GetPatchInfo(target) != null)
            return "Stock floating-origin shift unavailable or already patched";
        harmony = new Harmony(Id);
        var own = typeof(OriginVelocityFeature);
        harmony.Patch(target, prefix: new HarmonyMethod(own, "Begin"), postfix: new HarmonyMethod(own, "End"));
        return "Installed";
    }

    public static void SetEnabled(bool value)
    {
        if (enabled == value) return;
        enabled = value;
        if (rewritten) harmony.Unpatch(target, HarmonyPatchType.Transpiler, Id);
        if (value) harmony.Patch(target, transpiler: new HarmonyMethod(typeof(OriginVelocityFeature), "Rewrite"));
        rewritten = value;
    }

    public static string Backend() { return "Resolve origin-shift velocity only for non-empty world-space emitters"; }
    public static long Applications() { return moved; }
    public static long[] ReadCounters() { return new[] { passes, elapsed, moved, velocityRequests }; }

    static void Begin(out long __state) { __state = Stopwatch.GetTimestamp(); }
    static void End(long __state)
    {
        elapsed += Stopwatch.GetTimestamp() - __state;
        passes++;
    }

    static void Moved() { moved++; }

    static bool Resolve(Part part, ref Vector3d velocity)
    {
        velocityRequests++;
        var body = part.Rigidbody;
        if (body == null) return false;
        velocity = body.velocity + Krakensbane.GetFrameVelocity();
        return true;
    }

    static CodeInstruction ReadLocal(CodeInstruction store, OpCode opcode)
    {
        if (store.opcode != OpCodes.Stloc && store.opcode != OpCodes.Stloc_S)
            throw new InvalidOperationException("Unexpected floating-origin local assignment");
        return new CodeInstruction(opcode, store.operand);
    }

    static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> original, ILGenerator il)
    {
        var code = new List<CodeInstruction>(original);
        var readBody = AccessTools.PropertyGetter(typeof(Part), "Rigidbody");
        var velocityRead = AccessTools.PropertyGetter(typeof(Rigidbody), "velocity");
        var groups = AccessTools.DeclaredField(typeof(Part), "fxGroups");
        var buffer = AccessTools.DeclaredMethod(typeof(ParticleSystemExt), "GetParticleBuffer");
        var count = AccessTools.PropertyGetter(typeof(ParticleSystem), "particleCount");

        int begin = code.FindIndex(instruction => instruction.Calls(readBody)) - 1;
        if (begin < 2) throw new InvalidOperationException("Missing part-velocity read");
        int end = code.FindIndex(begin + 1, instruction => instruction.LoadsField(groups)) - 1;
        int velocity = code.FindIndex(begin + 1, instruction => instruction.Calls(velocityRead));
        int world = code.FindIndex(end + 1, instruction => instruction.Calls(buffer)) - 1;
        int liveCount = code.FindIndex(end + 1, instruction => instruction.Calls(count));
        if (end <= begin || velocity <= begin || velocity >= end || world <= end || liveCount <= end || liveCount >= world ||
            !code[begin].IsLdloc() || !code[begin - 1].IsStloc() || code[begin - 2].opcode != OpCodes.Ldc_I4_0 ||
            !code[end - 1].IsStloc() || !Equals(code[begin].operand, code[end].operand) || !code[world].IsLdloc() ||
            code[begin].blocks.Count != 0 || code[world].blocks.Count != 0)
            throw new InvalidOperationException("Unexpected stock origin-shift particle layout");

        var removedLabels = new HashSet<Label>();
        for (int i = begin + 1; i < end; i++)
        {
            if (code[i].blocks.Count != 0) throw new InvalidOperationException("Exception region in part-velocity path");
            foreach (var label in code[i].labels) removedLabels.Add(label);
        }
        for (int i = 0; i < code.Count; i++)
        {
            if (i >= begin && i < end) continue;
            if (code[i].operand is Label && removedLabels.Contains((Label)code[i].operand))
                throw new InvalidOperationException("External jump into the part-velocity path");
            var targets = code[i].operand as Label[];
            if (targets != null && Array.Exists(targets, removedLabels.Contains))
                throw new InvalidOperationException("External dispatch into the part-velocity path");
        }

        var prepared = il.DeclareLocal(typeof(bool));
        var skipResolve = il.DefineLabel();
        var start = new CodeInstruction(OpCodes.Ldc_I4_0);
        start.labels.AddRange(code[begin].labels);
        var part = new CodeInstruction(code[begin].opcode, code[begin].operand);
        var hasBody = new CodeInstruction(code[begin - 1].opcode, code[begin - 1].operand);
        var firstWorld = new CodeInstruction(OpCodes.Ldloc, prepared);
        firstWorld.labels.AddRange(code[world].labels);
        code[world].labels.Clear();
        code[world].labels.Add(skipResolve);
        code.InsertRange(world, new[] { firstWorld,
            new CodeInstruction(OpCodes.Brtrue, skipResolve),
            new CodeInstruction(OpCodes.Ldc_I4_1),
            new CodeInstruction(OpCodes.Stloc, prepared),
            part,
            ReadLocal(code[end - 1], OpCodes.Ldloca),
            new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(OriginVelocityFeature), "Resolve")),
            hasBody });
        code.RemoveRange(begin, end - begin);
        code.InsertRange(begin, new[] { start, new CodeInstruction(OpCodes.Stloc, prepared),
            new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(OriginVelocityFeature), "Moved")) });
        return code;
    }
}
