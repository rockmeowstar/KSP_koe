using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace DdsUploadFix
{
    // The workers only handle file I/O. Decoding and GPU uploads stay with the stock loader.
    public sealed class FilePrefetch : IDisposable
    {
        sealed class Job
        {
            public int Index;
            public string Path;
            public long Length, Stamp, Reservation;
            public byte[] Bytes;
            public bool CheckingMetadata, MetadataReady, Done, Taken;
        }

        readonly object gate = new object();
        readonly List<Job> jobs = new List<Job>();
        readonly Dictionary<string, Job> lookup = new Dictionary<string, Job>(StringComparer.OrdinalIgnoreCase);
        readonly Thread[] workers;
        readonly long budget;
        int next, consumedBefore;
        long reserved;
        bool stopped;
        public long MaxReservedBytes, PrefetchedFiles, PrefetchedBytes, SynchronousReads, DiscardedBytes, DiskReads;
        public FilePrefetch(IEnumerable<string> paths, long budgetBytes, int workerCount)
        {
            if (budgetBytes <= 0 || workerCount < 1)
                throw new ArgumentOutOfRangeException();
            budget = budgetBytes;
            foreach (string path in paths)
            {
                string full = Path.GetFullPath(path);
                if (lookup.ContainsKey(full))
                    continue;
                var job = new Job
                {
                    Path = full,
                    Index = jobs.Count
                };
                lookup.Add(full, job);
                jobs.Add(job);
            }

            workers = new Thread[Math.Min(workerCount, jobs.Count)];
            try
            {
                for (int i = 0; i < workers.Length; i++)
                {
                    workers[i] = new Thread(Work)
                    {
                        IsBackground = true,
                        Name = "KOE DDS I/O " + i
                    };
                    workers[i].Start();
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        void Work()
        {
            while (true)
            {
                Job job;
                bool checkMetadata;
                lock (gate)
                {
                    if (stopped || next >= jobs.Count)
                        return;
                    job = jobs[next];
                    if (job.Taken || (job.MetadataReady && (job.Length < 0 || job.Length > budget)))
                    {
                        job.Done = true;
                        next++;
                        Monitor.PulseAll(gate);
                        continue;
                    }

                    checkMetadata = !job.MetadataReady;
                    if (checkMetadata)
                    {
                        if (job.CheckingMetadata)
                        {
                            Monitor.Wait(gate);
                            continue;
                        }

                        job.CheckingMetadata = true;
                    }
                    else
                    {
                        // Reserve in input order so a later file cannot block an earlier read.
                        if (job.Length > budget - reserved)
                        {
                            Monitor.Wait(gate);
                            continue;
                        }

                        next++;
                        job.Reservation = job.Length;
                        reserved += job.Reservation;
                        MaxReservedBytes = Math.Max(MaxReservedBytes, reserved);
                        DiskReads++;
                        Monitor.PulseAll(gate);
                    }
                }

                if (checkMetadata)
                {
                    long length, stamp;
                    bool valid = TryGetMetadata(job.Path, out length, out stamp) && length <= int.MaxValue;
                    lock (gate)
                    {
                        job.Length = valid ? length : -1;
                        job.Stamp = stamp;
                        job.MetadataReady = true;
                        Monitor.PulseAll(gate);
                    }

                    continue;
                }

                byte[] bytes = ReadReserved(job);
                lock (gate)
                {
                    job.Done = true;
                    if (!stopped && !job.Taken)
                        job.Bytes = bytes;
                    else
                    {
                        reserved -= job.Reservation;
                        job.Reservation = 0;
                    }

                    Monitor.PulseAll(gate);
                }
            }
        }

        static bool TryGetMetadata(string path, out long length, out long stamp)
        {
            length = stamp = 0;
            try
            {
                var info = new FileInfo(path);
                length = info.Length;
                stamp = info.LastWriteTimeUtc.Ticks;
                return true;
            }
            catch
            {
                return false;
            }
        }

        static bool IsCurrent(string path, Job job)
        {
            long length, stamp;
            return TryGetMetadata(path, out length, out stamp) && length == job.Length && stamp == job.Stamp;
        }

        static byte[] ReadReserved(Job job)
        {
            try
            {
                byte[] bytes;
                using (var input = new FileStream(job.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan))
                {
                    // A file can grow after a worker has reserved memory for it.
                    if (input.Length != job.Length)
                        return null;
                    bytes = new byte[(int)job.Length];
                    int offset = 0;
                    while (offset < bytes.Length)
                    {
                        int read = input.Read(bytes, offset, bytes.Length - offset);
                        if (read == 0)
                            return null;
                        offset += read;
                    }
                }

                return IsCurrent(job.Path, job) ? bytes : null;
            }
            catch
            {
                // The actual loader read reports errors for files it requests.
                return null;
            }
        }

        public byte[] Read(string path)
        {
            string full = Path.GetFullPath(path);
            Job job = null;
            byte[] result = null;
            lock (gate)
            {
                if (!stopped && lookup.TryGetValue(full, out job) && !job.Taken)
                {
                    // Release space for files skipped by the loader or another mod.
                    while (consumedBefore < job.Index)
                    {
                        Job earlier = jobs[consumedBefore++];
                        if (earlier.Taken)
                            continue;
                        earlier.Taken = true;
                        if (earlier.Bytes != null)
                        {
                            DiscardedBytes += earlier.Bytes.LongLength;
                            earlier.Bytes = null;
                        }

                        if (earlier.Done)
                        {
                            reserved -= earlier.Reservation;
                            earlier.Reservation = 0;
                        }
                    }

                    Monitor.PulseAll(gate);
                    while (!stopped && !job.Done)
                        Monitor.Wait(gate);
                    if (job.Done)
                    {
                        result = job.Bytes;
                        job.Bytes = null;
                        job.Taken = true;
                        reserved -= job.Reservation;
                        job.Reservation = 0;
                        Monitor.PulseAll(gate);
                    }
                }
            }

            bool current = result != null && IsCurrent(full, job);
            lock (gate)
            {
                if (current)
                {
                    PrefetchedFiles++;
                    PrefetchedBytes += result.LongLength;
                }
                else
                {
                    if (result != null)
                        DiscardedBytes += result.LongLength;
                    SynchronousReads++;
                    DiskReads++;
                }
            }

            return current ? result : File.ReadAllBytes(path);
        }

        public void Dispose()
        {
            lock (gate)
            {
                stopped = true;
                foreach (Job job in jobs)
                {
                    if (job.Bytes != null)
                    {
                        DiscardedBytes += job.Bytes.LongLength;
                        job.Bytes = null;
                    }

                    if (job.Done)
                    {
                        reserved -= job.Reservation;
                        job.Reservation = 0;
                    }
                }

                Monitor.PulseAll(gate);
            }
        }

        public bool WaitForWorkers(int timeoutMs)
        {
            DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            foreach (Thread thread in workers)
                if (thread != null && thread.IsAlive && !thread.Join(Math.Max(0, (int)(end - DateTime.UtcNow).TotalMilliseconds)))
                    return false;
            return true;
        }
    }

    public static class PrefetchPhase
    {
        sealed class CompletionListener
        {
            public void End()
            {
                Complete();
            }
        }

        static readonly CompletionListener listener = new CompletionListener();
        // AI-generated comment: KSP EventVoid dereferences delegate.Target; static callbacks are not accepted.
        public static readonly EventVoid.OnEvent CompletionCallback = listener.End;
        static FilePrefetch active;
        static bool registered, attempted;
        public static long PrefetchedFiles, PrefetchedBytes, SynchronousReads, DiscardedBytes, MaxReservedBytes;
        public static void Register()
        {
            if (registered)
                return;
            GameEvents.OnGameDatabaseLoaded.Add(CompletionCallback);
            UnityEngine.Application.quitting += Complete;
            registered = true;
        }

        public static byte[] Read(string path)
        {
            if (!attempted)
            {
                attempted = true;
                try
                {
                    // AI-generated comment: KSP starts addons inside LoadObjects; its factory/driver already ran.
                    // Begin at the first actual DDS read and stop on the database-complete event.
                    var resources = KerbalOverEngineering.Options.LoadingResources.Current;
                    var database = GameDatabase.Instance;
                    if (resources.DdsBudget > 0 && database != null && !database.IsReady())
                    {
                        var paths = new List<string>();
                        foreach (var file in database.root.GetFiles(UrlDir.FileType.Texture))
                            if (string.Equals(file.fileExtension, "dds", StringComparison.OrdinalIgnoreCase))
                                paths.Add(file.fullPath);
                        active = new FilePrefetch(paths, resources.DdsBudget, resources.Workers);
                    }
                }
                catch (Exception ex)
                {
                    UnityEngine.Debug.LogWarning("[DdsUploadFix] Prefetch unavailable; using stock file reads: " + ex.Message);
                }
            }

            try
            {
                return active == null ? File.ReadAllBytes(path) : active.Read(path);
            }
            catch
            {
                Complete();
                throw;
            }
        }

        public static void Complete()
        {
            var phase = active;
            active = null;
            if (phase == null)
                return;
            phase.Dispose();
            PrefetchedFiles = phase.PrefetchedFiles;
            PrefetchedBytes = phase.PrefetchedBytes;
            SynchronousReads = phase.SynchronousReads;
            DiscardedBytes = phase.DiscardedBytes;
            MaxReservedBytes = phase.MaxReservedBytes;
            UnityEngine.Debug.Log(
                "[DdsUploadFix] I/O complete: prefetchedFiles=" + PrefetchedFiles
                + "; prefetchedBytes=" + PrefetchedBytes
                + "; syncReads=" + SynchronousReads
                + "; discardedBytes=" + DiscardedBytes
                + "; maxReservedBytes=" + MaxReservedBytes
                + "; avoidedPayloadCopies=" + Patch.AvoidedCopies
                + "; avoidedPayloadBytes=" + Patch.AvoidedCopyBytes
            );
        }
    }
}
