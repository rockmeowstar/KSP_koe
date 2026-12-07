using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using HarmonyLib;

public static class PartSetPullCapture
{
    const int MaxRecords = 256, MaxResources = 2048;
    static BinaryWriter writer;
    static int thread, records;
    static uint sampler = 0x801931f1;
    static long simulated, live;

    public static string Install()
    {
        var target = AccessTools.DeclaredMethod(typeof(PartSet), "ProcessRequest",
            new[] { typeof(Part), typeof(PartSet.ResourcePrioritySet), typeof(double), typeof(bool), typeof(bool), typeof(bool) });
        if (target == null || Harmony.GetPatchInfo(target) != null) return "Stock ProcessRequest unavailable or already owned";
        var harmony = new Harmony("koe.research.partset-pull-capture");
        harmony.Patch(target, prefix: new HarmonyMethod(typeof(PartSetPullCapture), "Begin"),
            postfix: new HarmonyMethod(typeof(PartSetPullCapture), "End"));
        return "Installed";
    }

    public static string Backend() { return "Recording ordered fuel requests without modifying stock calculations"; }

    public static void StartCapture(string path)
    {
        writer = new BinaryWriter(File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        writer.Write(0x31505350);
        thread = Thread.CurrentThread.ManagedThreadId;
        records = 0;
        simulated = live = 0;
    }

    public static void StopCapture()
    {
        writer.Write(false);
        writer.Write(simulated);
        writer.Write(live);
        writer.Dispose();
        writer = null;
    }

    static void Begin(Part __0, PartSet.ResourcePrioritySet __1, double __2, bool __3, bool __4, bool __5, out bool __state)
    {
        __state = false;
        if (writer == null || Thread.CurrentThread.ManagedThreadId != thread) return;
        if (__5) simulated++;
        else live++;
        if (!__4 || !__5 || !(__2 > 0.0) || records >= MaxRecords || __1 == null ||
            ReferenceEquals(__0, null) || __0.GetType() != typeof(Part)) return;
        sampler ^= sampler << 13;
        sampler ^= sampler >> 17;
        sampler ^= sampler << 5;
        if ((sampler & 63) != 0) return;

        var groups = __1.lists;
        var seen = new HashSet<PartResource>();
        foreach (var group in groups)
            foreach (var resource in group)
            {
                if (resource == null || resource.info == null || !seen.Add(resource) ||
                    ReferenceEquals(resource.part, null) || resource.part.GetType() != typeof(Part) ||
                    seen.Count > MaxResources) return;
            }
        writer.Write(true);
        writer.Write((double)__0.resourceRequestRemainingThreshold);
        writer.Write(__2);
        writer.Write(__3);
        writer.Write(groups.Count);
        foreach (var group in groups)
        {
            writer.Write(group.Count);
            foreach (var resource in group)
            {
                writer.Write(resource.amount);
                writer.Write(resource.maxAmount);
                writer.Write((int)resource.flowMode);
                writer.Write(resource.info.density);
            }
        }
        __state = true;
    }

    static void End(PartSet.ResourcePrioritySet __1, bool __state, double __result)
    {
        if (!__state) return;
        writer.Write(__result);
        foreach (var group in __1.lists)
            foreach (var resource in group)
                writer.Write(resource.amount);
        records++;
    }
}
