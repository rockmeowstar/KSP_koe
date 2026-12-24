using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace KerbalOverEngineering.Options
{
    public sealed class LoadingResources
    {
        public readonly int Workers, DecodeWindow;
        public readonly long DdsBudget, EveBudget, PngBudget, BiomeBudget, NoiseBudget;
        // AI-generated comment: Conservative dictionary/list accounting; remaining half stores values.
        public int NoiseCoordinateLimit
        {
            get
            {
                return (int)Math.Min(int.MaxValue, NoiseBudget / 2 / 128);
            }
        }

        static LoadingResources current;
        public static LoadingResources Current
        {
            get
            {
                return current ?? (current = Detect());
            }
        }

        public LoadingResources(int processors, long totalMemory, long availableMemory)
        {
            processors = Math.Max(1, processors);
            // AI-generated comment: Share a bounded fraction of currently available physical memory.
            // Budgets are aggregate reservations, not individual array lengths.
            long pool = totalMemory > 0 && availableMemory > 0 ? Math.Min(totalMemory / 16, Math.Min(totalMemory, availableMemory) / 8) : 0;
            DdsBudget = EveBudget = BiomeBudget = NoiseBudget = pool / 8;
            PngBudget = pool / 2;
            Workers = pool == 0 ? 1 : (int)Math.Max(1, Math.Min(processors, pool / (1024 * 1024)));
            DecodeWindow = Workers;
        }

        public static float FrameBudget(float original, int requestedRate, int displayRate)
        {
            int rate = requestedRate > 0 ? requestedRate : displayRate;
            return rate > 0 ? Math.Max(original, 1f / rate) : original;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct MemoryStatus
        {
            public uint Length, Load;
            public ulong TotalPhysical, AvailablePhysical, TotalPage, AvailablePage, TotalVirtual, AvailableVirtual, AvailableExtended;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool GlobalMemoryStatusEx(ref MemoryStatus status);

        [DllImport("/usr/lib/libSystem.B.dylib", EntryPoint = "sysctlbyname")]
        static extern int SysctlByName(string name, out ulong value, ref UIntPtr length, IntPtr newValue, UIntPtr newLength);

        static LoadingResources Detect()
        {
            long total = 0, available = 0;
            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
            {
                try
                {
                    var status = new MemoryStatus
                    {
                        Length = (uint)Marshal.SizeOf(typeof(MemoryStatus))
                    };
                    if (GlobalMemoryStatusEx(ref status))
                    {
                        total = checked((long)status.TotalPhysical);
                        available = checked((long)status.AvailablePhysical);
                    }
                }
                catch
                {
                    total = available = 0;
                }
            }
            else if (Environment.OSVersion.Platform == PlatformID.Unix || Environment.OSVersion.Platform == PlatformID.MacOSX)
            {
                try
                {
                    if (File.Exists("/proc/meminfo"))
                    {
                        if (ReadLinuxMemory(File.ReadLines("/proc/meminfo"), out total, out available) && Directory.Exists("/sys/fs/cgroup"))
                            ApplyLinuxMemoryLimits("/sys/fs/cgroup", File.ReadLines("/proc/self/cgroup"), ref total, ref available);
                    }
                    else ReadMacMemory(ReadSysctl, out total, out available);
                }
                catch (IOException) { total = available = 0; }
                catch (UnauthorizedAccessException) { total = available = 0; }
                catch (DllNotFoundException) { total = available = 0; }
                catch (EntryPointNotFoundException) { total = available = 0; }
            }

            // Unknown memory availability keeps speculative queues disabled.
            int processors = Environment.ProcessorCount;
#if KOE_POTATO_MODE
            if (PotatoMemoryProfile.Enabled)
            {
                total = Math.Min(total, PotatoMemoryProfile.RamBytes);
                available = Math.Min(available, total);
                processors = Math.Min(processors, PotatoMemoryProfile.LoadingWorkers);
            }
#endif
            return new LoadingResources(processors, total, available);
        }

        internal static bool ReadLinuxMemory(IEnumerable<string> lines, out long total, out long available)
        {
            total = available = 0;
            foreach (string line in lines)
            {
                int separator = line.IndexOf(':');
                if (separator < 0 || !line.EndsWith("kB", StringComparison.Ordinal)) continue;
                string name = line.Substring(0, separator);
                if (name != "MemTotal" && name != "MemAvailable") continue;
                long kilobytes;
                if (!long.TryParse(line.Substring(separator + 1, line.Length - separator - 3), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out kilobytes) || kilobytes < 0 || kilobytes > long.MaxValue / 1024)
                    continue;
                if (name == "MemTotal") total = kilobytes * 1024;
                else available = kilobytes * 1024;
            }
            available = Math.Min(total, available);
            return total > 0 && available > 0;
        }

        internal static void ApplyLinuxMemoryLimits(string root, IEnumerable<string> groups, ref long total, ref long available)
        {
            foreach (string group in groups)
            {
                string[] fields = group.Split(new[] { ':' }, 3);
                if (fields.Length != 3 || !fields[2].StartsWith("/", StringComparison.Ordinal)) continue;
                bool unified = fields[0] == "0" && fields[1].Length == 0;
                if (!unified && Array.IndexOf(fields[1].Split(','), "memory") < 0) continue;

                string mount = Path.GetFullPath(unified ? root : Path.Combine(root, "memory"));
                string directory = Path.GetFullPath(Path.Combine(mount, fields[2].TrimStart('/')));
                if (directory != mount && !directory.StartsWith(mount + Path.DirectorySeparatorChar, StringComparison.Ordinal)) continue;
                while (true)
                {
                    long budget = ReadLimit(Path.Combine(directory, unified ? "memory.max" : "memory.limit_in_bytes"), long.MaxValue);
                    if (unified) budget = Math.Min(budget, ReadLimit(Path.Combine(directory, "memory.high"), long.MaxValue));
                    if (budget != long.MaxValue)
                    {
                        string usage = Path.Combine(directory, unified ? "memory.current" : "memory.usage_in_bytes");
                        long used = ReadLimit(usage, -1);
                        if (used >= 0) available = Math.Min(available, Math.Max(0, budget - used));
                        else if (budget <= total) available = 0;
                        total = Math.Min(total, budget);
                    }
                    if (directory == mount) break;
                    directory = Path.GetDirectoryName(directory);
                }
            }
        }

        static long ReadLimit(string path, long fallback)
        {
            long value;
            if (!File.Exists(path) || !long.TryParse(File.ReadAllText(path).Trim(), NumberStyles.None,
                CultureInfo.InvariantCulture, out value)) return fallback;
            return value;
        }

        internal static void ReadMacMemory(Func<string, long> read, out long total, out long available)
        {
            total = read("hw.memsize");
            var pageSize = read("hw.pagesize");
            var free = read("vm.page_free_count");
            // Pageable file-backed memory can be reclaimed without paging out anonymous data.
            var filePages = read("vm.page_pageable_external_count");
            available = 0;
            if (total <= 0 || (pageSize != 4096 && pageSize != 16384) || free < 0) return;
            var physicalPages = total / pageSize;
            var reclaimable = Math.Min(Math.Max(0, filePages), physicalPages);
            available = Math.Min(physicalPages, Math.Min(free, physicalPages) + reclaimable) * pageSize;
        }

        static long ReadSysctl(string name)
        {
            var length = new UIntPtr(8);
            ulong value;
            if (SysctlByName(name, out value, ref length, IntPtr.Zero, UIntPtr.Zero) != 0) return -1;
            if (length.ToUInt64() == 4) return (uint)value;
            return length.ToUInt64() == 8 && value <= long.MaxValue ? (long)value : -1;
        }
    }
}
