using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;

public static class PartSetPullFeature
{
    const string Owner = "koe.research.partset-simulated-pull";
    static Harmony harmony;
    static MethodInfo target;
    static bool enabled;
    static string proof;
    static long verifiedRequests, verifiedAmounts, applied, measured, ticks;
    [ThreadStatic] static uint calls;

    struct State
    {
        internal long Start;
        internal PartResource[] Items;
        internal double[] Before;
    }

    public static string Install()
    {
        target = AccessTools.DeclaredMethod(typeof(PartSet), "ProcessRequest",
            new[] { typeof(Part), typeof(PartSet.ResourcePrioritySet), typeof(double), typeof(bool), typeof(bool), typeof(bool) });
        var transfer = AccessTools.DeclaredMethod(typeof(Part), "TransferResource",
            new[] { typeof(PartResource), typeof(double), typeof(Part), typeof(bool) });
        foreach (var entry in new[] { target, transfer })
            if (entry == null || Harmony.GetPatchInfo(entry) != null) return "Stock fuel processing unavailable or owned";
        if (Convert.ToInt32(Enum.Parse(typeof(PartResource.FlowMode), "None")) != 0 ||
            Convert.ToInt32(Enum.Parse(typeof(PartResource.FlowMode), "In")) != 2)
            return "Unexpected stock fuel flow modes";
        var own = typeof(PartSetPullFeature);
        harmony = new Harmony(Owner);
        harmony.Patch(target, prefix: new HarmonyMethod(own, "Begin"), postfix: new HarmonyMethod(own, "End"));
        return "Installed";
    }

    public static string Backend() { return "Ordered exact simulated withdrawals with direct stock part updates"; }
    public static long Applications() { return applied; }
    public static long[] ReadCounters() { return new[] { measured, ticks, 0L, 0L }; }

    public static void SetEnabled(bool value)
    {
        if (enabled == value) return;
        if (value) harmony.Patch(target, transpiler: new HarmonyMethod(typeof(PartSetPullFeature), "Rewrite"));
        else harmony.Unpatch(target, HarmonyPatchType.Transpiler, Owner);
        enabled = value;
    }

    public static void StartCapture(string path)
    {
        proof = path;
        verifiedRequests = verifiedAmounts = 0;
    }

    public static void StopCapture()
    {
        File.WriteAllText(proof, "requests\tamounts\n" + verifiedRequests + "\t" + verifiedAmounts + "\n");
        proof = null;
    }

    static bool Eligible(Part requester, PartSet.ResourcePrioritySet resources, double demand,
        bool priority, bool pulling, bool simulated)
    {
        return simulated && priority && pulling && demand > 0.0 && resources != null && !ReferenceEquals(requester, null);
    }

    static void Begin(Part __0, PartSet.ResourcePrioritySet __1, double __2, bool __3, bool __4, bool __5, out State __state)
    {
        __state = new State();
        if (!Eligible(__0, __1, __2, __3, __4, __5) || (++calls & 63) != 0) return;
        __state.Start = Stopwatch.GetTimestamp();
        if (proof == null)
        {
            if (enabled) Interlocked.Increment(ref applied);
        }
        else if (verifiedRequests < 64)
        {
            var items = new List<PartResource>();
            foreach (var group in __1.lists) items.AddRange(group);
            __state.Items = items.ToArray();
            __state.Before = Array.ConvertAll(__state.Items, resource => resource.amount);
        }
    }

    static void End(Part __0, PartSet.ResourcePrioritySet __1, double __2, State __state, double __result)
    {
        if (__state.Start != 0)
        {
            Interlocked.Increment(ref measured);
            Interlocked.Add(ref ticks, Stopwatch.GetTimestamp() - __state.Start);
        }
        var resources = __state.Items;
        if (resources == null) return;
        var after = Array.ConvertAll(resources, resource => resource.amount);
        try
        {
            for (int i = 0; i < resources.Length; ++i) resources[i].amount = __state.Before[i];
            double candidate = PartSetPullMath.ProcessPriority(__0, __1, __2, true);
            if (BitConverter.DoubleToInt64Bits(candidate) != BitConverter.DoubleToInt64Bits(__result))
                throw new InvalidOperationException("Faster fuel request differs from stock");
            for (int i = 0; i < resources.Length; ++i)
                if (BitConverter.DoubleToInt64Bits(resources[i].amount) != BitConverter.DoubleToInt64Bits(after[i]))
                    throw new InvalidOperationException("Faster fuel amount differs from stock");
            verifiedRequests++;
            verifiedAmounts += resources.Length;
        }
        finally
        {
            for (int i = 0; i < resources.Length; ++i) resources[i].amount = after[i];
        }
    }

    static bool TryRun(Part requester, PartSet.ResourcePrioritySet resources, double demand, bool priority,
        bool pulling, bool simulated, out double result)
    {
        result = 0.0;
        if (!Eligible(requester, resources, demand, priority, pulling, simulated) || proof != null) return false;
        result = PartSetPullMath.ProcessPriority(requester, resources, demand, true);
        return true;
    }

    static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> original, ILGenerator generator)
    {
        var body = new List<CodeInstruction>(original);
        if (body.Count == 0 || body[0].blocks.Count != 0)
            throw new InvalidOperationException("Unexpected ProcessRequest entry");
        var stock = generator.DefineLabel();
        var result = generator.DeclareLocal(typeof(double));
        body[0].labels.Add(stock);
        yield return new CodeInstruction(OpCodes.Ldarg_S, (byte)6);
        yield return new CodeInstruction(OpCodes.Brfalse, stock);
        yield return new CodeInstruction(OpCodes.Ldarg_1);
        yield return new CodeInstruction(OpCodes.Ldarg_2);
        yield return new CodeInstruction(OpCodes.Ldarg_3);
        yield return new CodeInstruction(OpCodes.Ldarg_S, (byte)4);
        yield return new CodeInstruction(OpCodes.Ldarg_S, (byte)5);
        yield return new CodeInstruction(OpCodes.Ldarg_S, (byte)6);
        yield return new CodeInstruction(OpCodes.Ldloca, result);
        yield return new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(PartSetPullFeature), "TryRun"));
        yield return new CodeInstruction(OpCodes.Brfalse, stock);
        yield return new CodeInstruction(OpCodes.Ldloc, result);
        yield return new CodeInstruction(OpCodes.Ret);
        foreach (var instruction in body) yield return instruction;
    }
}
