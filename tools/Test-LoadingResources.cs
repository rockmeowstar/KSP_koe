using System;
using System.Collections.Generic;
using System.IO;
using KerbalOverEngineering.Options;

internal static class LoadingResourceChecks
{
    const long MiB = 1024L * 1024;
    const long GiB = 1024 * MiB;

    static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
    }

    static void Controller(string folder, string limit, string value, string usage, string used)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, limit), value);
        File.WriteAllText(Path.Combine(folder, usage), used);
    }

    public static int Main()
    {
        long total, available;
        Check(LoadingResources.ReadLinuxMemory(new[] { "MemTotal: 16777216 kB", "MemAvailable: 8388608 kB" },
            out total, out available) && total == 16 * GiB && available == 8 * GiB, "Linux memory counters");
        Check(!LoadingResources.ReadLinuxMemory(new[] { "MemTotal: 100 kB", "MemFree: 40 kB" },
            out total, out available) && available == 0, "Missing reliable Linux headroom");
        Check(!LoadingResources.ReadLinuxMemory(new[] { "MemTotal: 9223372036854775807 kB", "MemAvailable: -1 kB" },
            out total, out available) && total == 0 && available == 0, "Invalid Linux counters");

        string root = Path.Combine(Path.GetTempPath(), "koe-loading-" + Guid.NewGuid().ToString("N"));
        try
        {
            Controller(root, "memory.max", (8 * GiB).ToString(), "memory.current", (7 * GiB).ToString());
            var child = Path.Combine(root, "games", "ksp");
            Controller(child, "memory.max", (4 * GiB).ToString(), "memory.current", (2 * GiB).ToString());
            total = 16 * GiB;
            available = 11 * GiB;
            LoadingResources.ApplyLinuxMemoryLimits(root, new[] { "0::/games/ksp" }, ref total, ref available);
            Check(total == 4 * GiB && available == GiB, "Ancestor usage limits the child despite a higher ancestor cap");

            File.WriteAllText(Path.Combine(child, "memory.high"), (3 * GiB).ToString());
            File.WriteAllText(Path.Combine(child, "memory.current"), (3500 * MiB).ToString());
            total = 16 * GiB;
            available = 10 * GiB;
            LoadingResources.ApplyLinuxMemoryLimits(root, new[] { "0::/games/ksp" }, ref total, ref available);
            Check(total == 3 * GiB && available == 0, "No speculative memory beyond the Linux pressure limit");

            var legacy = Path.Combine(root, "memory", "games");
            Controller(legacy, "memory.limit_in_bytes", (3 * GiB).ToString(), "memory.usage_in_bytes", (2 * GiB).ToString());
            total = available = 16 * GiB;
            LoadingResources.ApplyLinuxMemoryLimits(root, new[] { "3:cpu:/games", "5:memory:/games" }, ref total, ref available);
            Check(total == 3 * GiB && available == GiB, "Linux cgroup v1 limit and usage");

            total = available = 16 * GiB;
            LoadingResources.ApplyLinuxMemoryLimits(root, new[] { "0::/../unrelated" }, ref total, ref available);
            Check(total == 16 * GiB && available == total, "Cgroup paths stay inside the controller root");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }

        var mac = new Dictionary<string, long> { { "hw.memsize", 8 * GiB }, { "hw.pagesize", 16384 },
            { "vm.page_free_count", 16384 }, { "vm.page_pageable_external_count", 49152 } };
        LoadingResources.ReadMacMemory(key => mac[key], out total, out available);
        Check(total == 8 * GiB && available == GiB, "Apple Silicon 16 KiB pages");
        mac["hw.pagesize"] = 4096;
        mac["vm.page_pageable_external_count"] = -1;
        LoadingResources.ReadMacMemory(key => mac[key], out total, out available);
        Check(available == 64 * MiB, "Intel macOS counters with partial sysctl availability");
        mac["vm.page_free_count"] = -1;
        LoadingResources.ReadMacMemory(key => mac[key], out total, out available);
        Check(available == 0, "Unknown macOS headroom disables prefetch");

        var unknown = new LoadingResources(16, 8 * GiB, 0);
        Check(unknown.PngBudget == 0 && unknown.DdsBudget == 0 && unknown.Workers == 1, "Baseline synchronous fallback");
        var budget = new LoadingResources(4, 8 * GiB, GiB);
        Check(budget.PngBudget == 64 * MiB && budget.DdsBudget == 16 * MiB && budget.NoiseBudget == 16 * MiB &&
            budget.Workers == 4, "Prefetch uses the accepted budget split and caps workers");

        var live = LoadingResources.Current;
        if (File.Exists("/proc/meminfo"))
            Check(live.PngBudget > 0 && live.DdsBudget > 0 && live.NoiseBudget > 0, "Live Linux memory counters enable loading optimizations");
        Console.WriteLine("Loading memory checks passed. PNG {0} MiB, DDS {1} MiB, PQS {2} MiB, {3} workers",
            live.PngBudget / MiB, live.DdsBudget / MiB, live.NoiseBudget / MiB, live.Workers);
        return 0;
    }
}
