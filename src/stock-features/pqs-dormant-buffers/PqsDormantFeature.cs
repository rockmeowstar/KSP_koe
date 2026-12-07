using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using HarmonyLib;

public static class PqsDormantFeature
{
    const string Id = "koe.research.pqs-dormant-buffers";
    static PqsDormantBuffers buffers;

    public static string Install(string output)
    {
        var get = AccessTools.DeclaredMethod(typeof(PQSCache), "GetQuad");
        var pool = AccessTools.DeclaredField(typeof(PQSCache), "cachePQUnassigned");
        if (get == null || Harmony.GetPatchInfo(get) != null || pool == null || pool.FieldType != typeof(Stack<PQ>))
            return "PQS pool unavailable or owned by another plugin";
        var owner = PQSCache.Instance;
        var vertices = PQS.cacheVerts;
        var normals = PQS.cacheNormals;
        if (owner == null || vertices == null || normals == null || vertices.Length == 0 || normals.Length == 0)
            return "PQS cache is not ready";
        var available = (Stack<PQ>)pool.GetValue(owner);
        if (available == null || available.Count == 0) return "No dormant PQS quad";
        buffers = new PqsDormantBuffers(vertices, normals);
        var harmony = new Harmony(Id);
        harmony.Patch(get, postfix: new HarmonyMethod(typeof(PqsDormantFeature), "Restore"));
        var start = Stopwatch.GetTimestamp();
        long bytes = 0;
        int touched = 0;
        foreach (var quad in available)
        {
            if (quad == null || quad.isActive || quad.isBuilt || quad.isVisible || quad.isSubdivided) continue;
            int saved = buffers.Defer(quad);
            if (saved == 0) continue;
            touched++;
            bytes += saved;
        }
        double elapsed = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
        File.WriteAllText(output, String.Format(CultureInfo.InvariantCulture,
            "pool\ttouched\tpayloadBytes\tcleanupMs\n{0}\t{1}\t{2}\t{3:F3}\n", available.Count, touched, bytes, elapsed));
        return "Installed";
    }

    static void Restore(PQ __result)
    {
        if (!ReferenceEquals(__result, null)) buffers.Restore(__result);
    }
}
