using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;

public static class DeltaVEngineGroupFeature
{
    const string Owner = "koe.research.deltav-identical-engine-groups";
    static bool enabled;
    static long applications, calls, ticks;
    static StreamWriter proof;
    static int remainingProofs, proofThread;

    struct State
    {
        internal long Started;
        internal int Before, After;
        internal List<DeltaVEngineResourcePartInfo> Expected;
        internal List<ResourceState> Resources;
    }

    sealed class ResourceState
    {
        internal PartResource Resource;
        internal double Before, After;
    }

    public static string Install()
    {
        var target = AccessTools.DeclaredMethod(typeof(DeltaVStageInfo), "GetEngineResourceParts");
        if (target == null || Harmony.GetPatchInfo(target) != null)
            return "Stock delta-v collector unavailable or already owned";
        var dictionary = AccessTools.DeclaredField(typeof(DeltaVStageInfo), "partInfoDictionary");
        if (dictionary == null || dictionary.FieldType != typeof(Dictionary<uint, DeltaVPartInfo>))
            return "Unsupported stock stage part table";
        var own = typeof(DeltaVEngineGroupFeature);
        var harmony = new Harmony(Owner);
        harmony.CreateReversePatcher(target, new HarmonyMethod(own, "RunStock")).Patch(HarmonyReversePatchType.Original);
        harmony.Patch(target, prefix: new HarmonyMethod(own, "Begin"), postfix: new HarmonyMethod(own, "End"));
        return "Installed";
    }

    public static string Backend() { return "Coalesce adjacent identical crossfeed networks and ordered propellant lists"; }
    public static void SetEnabled(bool value) { enabled = value; }
    public static long Applications() { return applications; }
    public static long[] ReadCounters() { return new[] { calls, ticks, 0L, 0L }; }

    public static void StartCapture(string path)
    {
        proof = File.CreateText(path);
        proof.WriteLine("engines_stock\tengines_filtered\tfuel_groups\tresource_amounts_verified");
        proofThread = Thread.CurrentThread.ManagedThreadId;
        remainingProofs = 3;
    }

    public static void StopCapture()
    {
        proof.Dispose();
        proof = null;
    }

    static void Begin(DeltaVStageInfo __instance, Dictionary<uint, DeltaVPartInfo> ___partInfoDictionary,
        ref List<DeltaVEngineInfo> __0, out State __state)
    {
        __state = new State { Started = Stopwatch.GetTimestamp() };
        if (!enabled || __0 == null || __0.Count < 2) return;

        var filtered = Filter(__0);
        if (filtered == null) return;
        Interlocked.Increment(ref applications);
        if (proof != null && remainingProofs != 0 && Thread.CurrentThread.ManagedThreadId == proofThread)
        {
            __state.Before = __0.Count;
            __state.After = filtered.Count;
            var resources = CaptureResourceAmounts(___partInfoDictionary);
            try
            {
                __state.Expected = RunStock(__instance, __0);
                foreach (var member in resources) member.After = member.Resource.amount;
            }
            finally
            {
                foreach (var member in resources) member.Resource.amount = member.Before;
            }
            __state.Resources = resources;
        }
        __0 = filtered;
    }

    static List<ResourceState> CaptureResourceAmounts(Dictionary<uint, DeltaVPartInfo> parts)
    {
        var seen = new HashSet<PartResource>();
        var state = new List<ResourceState>();
        foreach (var info in parts.Values)
        {
            var part = info == null ? null : info.part;
            if (part == null || part.SimulationResources == null) continue;
            var resources = part.SimulationResources;
            for (int i = 0; i < resources.Count; i++)
            {
                var resource = resources[i];
                if (resource != null && seen.Add(resource))
                    state.Add(new ResourceState { Resource = resource, Before = resource.amount });
            }
        }
        return state;
    }

    static void End(State __state, List<DeltaVEngineResourcePartInfo> __result)
    {
        Interlocked.Increment(ref calls);
        Interlocked.Add(ref ticks, Stopwatch.GetTimestamp() - __state.Started);
        if (__state.Expected == null) return;
        if (__result.Count != __state.Expected.Count)
            throw new InvalidOperationException("Engine grouping changed the number of delta-v fuel groups");
        for (int i = 0; i < __result.Count; i++)
        {
            var a = __result[i];
            var b = __state.Expected[i];
            if (!ReferenceEquals(a.resourcePart, b.resourcePart) || a.resourceIdsUsed.Count != b.resourceIdsUsed.Count)
                throw new InvalidOperationException("Engine grouping changed delta-v tank order");
            for (int j = 0; j < a.resourceIdsUsed.Count; j++)
                if (a.resourceIdsUsed[j] != b.resourceIdsUsed[j])
                    throw new InvalidOperationException("Engine grouping changed delta-v propellant order");
        }
        foreach (var member in __state.Resources)
            if (BitConverter.DoubleToInt64Bits(member.After) != BitConverter.DoubleToInt64Bits(member.Resource.amount))
                throw new InvalidOperationException("Engine grouping changed a simulation resource amount");
        proof.WriteLine(__state.Before + "\t" + __state.After + "\t" + __result.Count + "\t" + __state.Resources.Count);
        proof.Flush();
        remainingProofs--;
    }

    static List<DeltaVEngineInfo> Filter(List<DeltaVEngineInfo> engines)
    {
        var previousEngine = engines[0];
        var previousNetwork = Network(previousEngine);
        if (previousNetwork == null) return null;
        List<DeltaVEngineInfo> filtered = null;
        for (int i = 1; i < engines.Count; i++)
        {
            var engine = engines[i];
            var network = Network(engine);
            if (network == null) return null;

            if (ReferenceEquals(previousNetwork, network) && SameResources(previousEngine, engine))
            {
                if (filtered != null) continue;
                filtered = new List<DeltaVEngineInfo>(i);
                for (int earlier = 0; earlier < i; earlier++) filtered.Add(engines[earlier]);
            }
            else
            {
                if (filtered != null) filtered.Add(engine);
                previousEngine = engine;
                previousNetwork = network;
            }
        }
        return filtered;
    }

    static HashSet<Part> Network(DeltaVEngineInfo engine)
    {
        var part = engine == null || engine.partInfo == null ? null : engine.partInfo.part;
        if (part == null || part.simulationCrossfeedPartSet == null || engine.propellantInfo == null) return null;
        var network = part.simulationCrossfeedPartSet.GetParts();
        return network.Count == 0 ? null : network;
    }

    static bool SameResources(DeltaVEngineInfo a, DeltaVEngineInfo b)
    {
        if (a.propellantInfo.Count != b.propellantInfo.Count) return false;
        for (int i = 0; i < a.propellantInfo.Count; i++)
            if (a.propellantInfo[i].propellant.id != b.propellantInfo[i].propellant.id) return false;
        return true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static List<DeltaVEngineResourcePartInfo> RunStock(DeltaVStageInfo stage, List<DeltaVEngineInfo> engines)
    {
        throw new NotSupportedException();
    }
}
