using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

public static class OcclusionPreparedAxisFeature
{
    const string Owner = "koe.research.occlusion-prepared-axis";
    static bool enabled;
    [ThreadStatic] static OcclusionPreparedAxis prepared;
    static long hits;

    public static string Install()
    {
        var target = AccessTools.DeclaredMethod(typeof(OcclusionData), "Update", new[] { typeof(Vector3), typeof(bool) });
        var rotation = AccessTools.DeclaredMethod(typeof(Quaternion), "FromToRotation", new[] { typeof(Vector3), typeof(Vector3) });
        if (target == null || rotation == null || Harmony.GetPatchInfo(rotation) != null)
            return "Stock occlusion projection or axis already owned";
        var existing = Harmony.GetPatchInfo(target);
        if (existing == null || existing.Owners.Count != 1 ||
            !System.Linq.Enumerable.Contains(existing.Owners, "koe.research.occlusion-project-avx2"))
            return "Expected StockOverEngineering AVX2 projector owner";

        var project = AccessTools.DeclaredMethod(typeof(OcclusionProjectFeature), "TryBatch");
        if (project == null || Harmony.GetPatchInfo(project) != null) return "Prior AVX2 projector unavailable";
        var harmony = new Harmony(Owner);
        var own = typeof(OcclusionPreparedAxisFeature);
        try
        {
            harmony.Patch(project, transpiler: new HarmonyMethod(own, "RewritePlane"));
            var rewrite = new HarmonyMethod(own, "RewriteRotation") { priority = Priority.Last };
            harmony.Patch(target, transpiler: rewrite);
        }
        catch
        {
            harmony.UnpatchAll(Owner);
            throw;
        }
        return "Installed";
    }

    public static string Backend() { return "Exact shared quaternion and projection plane versus the prior AVX2 kernel"; }
    public static void SetEnabled(bool value) { enabled = value; }
    public static long Applications() { return hits; }
    public static long[] ReadCounters() { return OcclusionProjectFeature.ReadCounters(); }

    static Quaternion Rotate(Vector3 from, Vector3 to)
    {
        if (!enabled) return Quaternion.FromToRotation(from, to);
        bool reused;
        var rotation = prepared.Rotate(from, to, out reused);
        if (reused) hits++;
        return rotation;
    }

    static OcclusionRotationPlane Plane(Quaternion rotation)
    {
        return enabled ? prepared.Plane(rotation) : OcclusionRotationPlane.FromQuaternion(rotation);
    }

    static IEnumerable<CodeInstruction> RewriteRotation(IEnumerable<CodeInstruction> original)
    {
        return Replace(original, AccessTools.DeclaredMethod(typeof(Quaternion), "FromToRotation",
            new[] { typeof(Vector3), typeof(Vector3) }), "Rotate");
    }

    static IEnumerable<CodeInstruction> RewritePlane(IEnumerable<CodeInstruction> original)
    {
        var acceptedPlane = typeof(OcclusionProjectFeature).Assembly.GetType("OcclusionRotationPlane", true);
        var stock = AccessTools.DeclaredMethod(acceptedPlane, "FromQuaternion");
        var candidate = AccessTools.DeclaredMethod(typeof(OcclusionPreparedAxisFeature), "Plane");
        var bridge = new DynamicMethod("StockOverEngineeringPreparedPlane", acceptedPlane,
            new[] { typeof(Quaternion) }, typeof(OcclusionProjectFeature), true);
        var il = bridge.GetILGenerator();
        var cached = il.DeclareLocal(candidate.ReturnType);
        var output = il.DeclareLocal(acceptedPlane);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, candidate);
        il.Emit(OpCodes.Stloc, cached);
        foreach (string name in new[] { "xx", "xy", "xz", "zx", "zy", "zz" })
        {
            var from = AccessTools.DeclaredField(candidate.ReturnType, name);
            var to = AccessTools.DeclaredField(acceptedPlane, name);
            if (from == null || to == null || from.FieldType != typeof(double) || to.FieldType != typeof(double))
                throw new InvalidOperationException("Unexpected thermal plane layout");
            il.Emit(OpCodes.Ldloca, output);
            il.Emit(OpCodes.Ldloca, cached);
            il.Emit(OpCodes.Ldfld, from);
            il.Emit(OpCodes.Stfld, to);
        }
        il.Emit(OpCodes.Ldloc, output);
        il.Emit(OpCodes.Ret);
        return Replace(original, stock, bridge);
    }

    static IEnumerable<CodeInstruction> Replace(IEnumerable<CodeInstruction> original, MethodInfo call, string method)
    {
        return Replace(original, call, AccessTools.DeclaredMethod(typeof(OcclusionPreparedAxisFeature), method));
    }

    static IEnumerable<CodeInstruction> Replace(IEnumerable<CodeInstruction> original, MethodInfo call, MethodInfo replacement)
    {
        var body = new List<CodeInstruction>(original);
        int found = body.FindIndex(instruction => instruction.Calls(call));
        if (found < 0 || found != body.FindLastIndex(instruction => instruction.Calls(call)))
            throw new InvalidOperationException("Unexpected prepared-axis specialization site " + replacement.Name);
        body[found].opcode = OpCodes.Call;
        body[found].operand = replacement;
        return body;
    }
}
