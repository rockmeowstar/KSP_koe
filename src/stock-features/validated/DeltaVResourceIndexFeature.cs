using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;

public static class DeltaVResourceIndexFeature
{
    const string Owner = "koe.research.deltav-resource-index";
    const int Threshold = 8;
    static Harmony harmony;
    static MethodInfo target;
    static bool enabled;
    static long applications, sampledCalls, sampledTicks;
    static BinaryWriter capture;
    static int captureThread, batches;
    static bool validateCandidate;
    static string networkLog;
    static List<Lookup> pending;

    struct Lookup
    {
        internal uint Key;
        internal bool Live;
        internal int Found;
    }

    public static string Install()
    {
        target = AccessTools.DeclaredMethod(typeof(DeltaVStageInfo), "GetEngineResourceParts");
        if (target == null)
            return "Stock delta-v resource collector unavailable or already owned";
        var existing = Harmony.GetPatchInfo(target);
        if (existing == null || existing.Owners.Count != 1 ||
            !System.Linq.Enumerable.Contains(existing.Owners, "koe.research.deltav-identical-engine-groups") ||
            existing.Transpilers.Count != 0)
            return "Expected StockOverEngineering engine-group owner";
        var own = typeof(DeltaVResourceIndexFeature);
        harmony = new Harmony(Owner);
        harmony.Patch(target, prefix: new HarmonyMethod(own, "Begin"), postfix: new HarmonyMethod(own, "End"));
        return "Installed";
    }

    public static string Backend() { return "Ordered persistent-ID lookup for stock delta-v fuel groups"; }
    public static long Applications() { return applications; }
    public static long[] ReadCounters() { return new[] { sampledCalls, sampledTicks, 0L, 0L }; }

    public static void SetEnabled(bool value)
    {
        if (enabled == value) return;
        if (value) Patch(); else Unpatch();
        enabled = value;
    }

    static void Patch() { harmony.Patch(target, transpiler: new HarmonyMethod(typeof(DeltaVResourceIndexFeature), "Rewrite")); }
    static void Unpatch() { harmony.Unpatch(target, HarmonyPatchType.Transpiler, Owner); }

    public static void StartCapture(string path)
    {
        if (capture != null) throw new InvalidOperationException("Capture already open");
        if (enabled) Unpatch();
        captureThread = Thread.CurrentThread.ManagedThreadId;
        validateCandidate = Environment.GetEnvironmentVariable("KOE_STOCK_CAPTURE_ONLY") != "1";
        networkLog = path + ".networks.tsv";
        capture = new BinaryWriter(File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read));
        capture.Write(0x31495244);
        batches = 0;
        Patch();
    }

    public static void StopCapture()
    {
        Unpatch();
        capture.Dispose();
        capture = null;
        validateCandidate = false;
        pending = null;
        if (enabled) Patch();
    }

    static void Begin(List<DeltaVEngineInfo> __0, out long __state)
    {
        bool observing = capture != null && Thread.CurrentThread.ManagedThreadId == captureThread;
        if (observing && batches < 64)
        {
            pending = new List<Lookup>();
            if (validateCandidate && batches < 3) InspectNetworks(__0);
        }
        // This stock collector is relatively infrequent. Every invocation is measured.
        __state = Stopwatch.GetTimestamp();
    }

    static void End(long __state, List<DeltaVEngineResourcePartInfo> __result)
    {
        long elapsed = Stopwatch.GetTimestamp() - __state;
        Interlocked.Increment(ref sampledCalls);
        Interlocked.Add(ref sampledTicks, elapsed);
        if (capture == null || pending == null || Thread.CurrentThread.ManagedThreadId != captureThread) return;
        capture.Write(pending.Count);
        foreach (var row in pending)
        {
            capture.Write(row.Live);
            capture.Write(row.Key);
            capture.Write(row.Found);
        }
        capture.Write(__result.Count);
        foreach (var entry in __result)
        {
            var part = entry.resourcePart.part;
            bool live = part != null;
            capture.Write(live);
            capture.Write(live ? part.persistentId : 0u);
        }
        capture.Flush();
        pending = null;
        batches++;
    }

    static void InspectNetworks(List<DeltaVEngineInfo> engines)
    {
        var groups = new Dictionary<HashSet<Part>, List<DeltaVEngineInfo>>();
        int duplicateQueries = 0;
        foreach (var engine in engines)
        {
            var parts = engine.partInfo.part.simulationCrossfeedPartSet.GetParts();
            List<DeltaVEngineInfo> representatives;
            if (!groups.TryGetValue(parts, out representatives))
            {
                representatives = new List<DeltaVEngineInfo>();
                groups.Add(parts, representatives);
            }
            if (representatives.Exists(other => SameResources(engine, other))) duplicateQueries++;
            else representatives.Add(engine);
        }
        using (var writer = File.AppendText(networkLog))
        {
            if (batches == 0) writer.WriteLine("batch\tengines\tset_references\tidentical_resource_queries");
            writer.WriteLine(batches + "\t" + engines.Count + "\t" + groups.Count + "\t" + duplicateQueries);
        }
    }

    static bool SameResources(DeltaVEngineInfo a, DeltaVEngineInfo b)
    {
        if (a.propellantInfo.Count != b.propellantInfo.Count) return false;
        for (int i = 0; i < a.propellantInfo.Count; i++)
            if (a.propellantInfo[i].propellant.id != b.propellantInfo[i].propellant.id) return false;
        return true;
    }

    static DeltaVEngineResourcePartInfo CaptureLookup(List<DeltaVEngineResourcePartInfo> list, DeltaVPartInfo part)
    {
        var result = DeltaVEngineResourcePartExtensions.Get(list, part);
        RecordLookup(list, part, result);
        return result;
    }

    static DeltaVEngineResourcePartInfo VerifyLookup(List<DeltaVEngineResourcePartInfo> list, DeltaVPartInfo part,
        ref Dictionary<uint, DeltaVEngineResourcePartInfo> index)
    {
        var result = GetIndexed(list, part, ref index);
        var original = DeltaVEngineResourcePartExtensions.Get(list, part);
        if (!ReferenceEquals(result, original))
            throw new InvalidOperationException("Delta-v resource index chose a different group");
        RecordLookup(list, part, result);
        return result;
    }

    static void RecordLookup(List<DeltaVEngineResourcePartInfo> list, DeltaVPartInfo part, DeltaVEngineResourcePartInfo result)
    {
        if (pending == null || Thread.CurrentThread.ManagedThreadId != captureThread) return;
        bool live = part.part != null;
        pending.Add(new Lookup { Live = live, Key = live ? part.part.persistentId : 0u,
            Found = result == null ? -1 : list.IndexOf(result) });
    }

    static DeltaVEngineResourcePartInfo GetIndexed(List<DeltaVEngineResourcePartInfo> list, DeltaVPartInfo part,
        ref Dictionary<uint, DeltaVEngineResourcePartInfo> index)
    {
        if (index == null && list.Count < Threshold) return DeltaVEngineResourcePartExtensions.Get(list, part);
        if (part.part == null) return null;
        if (index == null)
        {
            index = new Dictionary<uint, DeltaVEngineResourcePartInfo>(list.Count * 2);
            Interlocked.Increment(ref applications);
            foreach (var entry in list)
            {
                var owner = entry.resourcePart.part;
                if (owner != null && !index.ContainsKey(owner.persistentId))
                    index.Add(owner.persistentId, entry);
            }
        }
        DeltaVEngineResourcePartInfo existing;
        return index.TryGetValue(part.part.persistentId, out existing) ? existing : null;
    }

    static void Append(List<DeltaVEngineResourcePartInfo> list, DeltaVEngineResourcePartInfo entry,
        Dictionary<uint, DeltaVEngineResourcePartInfo> index)
    {
        list.Add(entry);
        if (index == null) return;
        var part = entry.resourcePart.part;
        if (part != null) index.Add(part.persistentId, entry);
    }

    static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> original, ILGenerator generator)
    {
        var body = new List<CodeInstruction>(original);
        var stock = AccessTools.DeclaredMethod(typeof(DeltaVEngineResourcePartExtensions), "Get");
        var add = AccessTools.DeclaredMethod(typeof(List<DeltaVEngineResourcePartInfo>), "Add");
        var own = typeof(DeltaVResourceIndexFeature);
        int get = body.FindIndex(op => op.Calls(stock));
        int append = body.FindIndex(op => op.Calls(add));
        if (stock == null || get < 2 || append <= get || body.FindLastIndex(op => op.Calls(stock)) != get ||
            body.FindLastIndex(op => op.Calls(add)) != append || body[get - 2].opcode != OpCodes.Ldloc_0 ||
            !body[get - 1].IsLdloc() || body[get].blocks.Count != 0 || body[append].blocks.Count != 0)
            throw new InvalidOperationException("Unknown stock delta-v resource collector");

        if (capture != null && !validateCandidate)
        {
            body[get].operand = AccessTools.DeclaredMethod(own, "CaptureLookup");
            return body;
        }
        var index = generator.DeclareLocal(typeof(Dictionary<uint, DeltaVEngineResourcePartInfo>));
        body[append].opcode = OpCodes.Call;
        body[append].operand = AccessTools.DeclaredMethod(own, "Append");
        var loadIndex = new CodeInstruction(OpCodes.Ldloc, index);
        loadIndex.labels.AddRange(body[append].labels);
        body[append].labels.Clear();
        body.Insert(append, loadIndex);
        body[get].operand = AccessTools.DeclaredMethod(own, validateCandidate ? "VerifyLookup" : "GetIndexed");
        var loadAddress = new CodeInstruction(OpCodes.Ldloca, index);
        loadAddress.labels.AddRange(body[get].labels);
        body[get].labels.Clear();
        body.Insert(get, loadAddress);
        return body;
    }
}
