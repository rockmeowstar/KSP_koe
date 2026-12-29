using System;
using System.Collections.Generic;
using System.Threading;

namespace Soe.Menu
{
    // One scene-owned executor. Only its owner submits work or disposes it;
    // every submitted range must be independent of the other ranges.
    internal sealed class PhysicsWorkerPool : IDisposable
    {
        private const int MaximumLanes = 8;
        private const int PartsPerLane = 512;
        private const int SmallBatchParts = 256;
        private const int MinimumChunk = 16;
        private readonly int owner = Thread.CurrentThread.ManagedThreadId;
        private readonly List<Worker> workers = new List<Worker>();
        private readonly AutoResetEvent completed = new AutoResetEvent(false);
        private Action<int, int> calculate;
        private Exception error;
        private int count, chunk, next, remaining;
        private volatile bool stopping;

        internal static int SelectLaneCount(int partCount, int logicalProcessors)
        {
            if (partCount < SmallBatchParts) return 1;
            int needed = Math.Max(3, partCount / PartsPerLane + 1);
            return Math.Min(AvailableLanes(logicalProcessors), needed);
        }

        internal static int SelectNativeLaneCount(int partCount, int logicalProcessors, int minimumParallelParts)
        {
            if (partCount < minimumParallelParts) return 1;
            int needed = partCount < 768 ? 2 : partCount < 1536 ? 3 : 4;
            return Math.Min(AvailableLanes(logicalProcessors), needed);
        }

        private static int AvailableLanes(int logicalProcessors)
        {
            int reserved = logicalProcessors >= 4 ? 2 : 1;
            return Math.Min(MaximumLanes, Math.Max(1, logicalProcessors - reserved));
        }

        internal void Run(int itemCount, int lanes, Action<int, int> body)
        {
            CheckOwner();
            if (stopping) throw new ObjectDisposedException(nameof(PhysicsWorkerPool));
            if (body == null) throw new ArgumentNullException(nameof(body));
            if (itemCount < 0) throw new ArgumentOutOfRangeException(nameof(itemCount));
            if (lanes < 1 || lanes > MaximumLanes) throw new ArgumentOutOfRangeException(nameof(lanes));
            if (itemCount == 0) return;
            if (lanes == 1)
            {
                body(0, itemCount);
                return;
            }

            EnsureWorkers(lanes - 1);
            count = itemCount;
            chunk = Math.Max(MinimumChunk, (itemCount - 1) / (lanes * 2) + 1);
            next = 0;
            error = null;
            calculate = body;
            remaining = lanes - 1;
            for (int i = 0; i < lanes - 1; i++) workers[i].Ready.Set();

            // The submitting thread also calculates ranges. Wait for all workers
            // even after a failed range, so callers can safely discard the result.
            RunRanges();
            completed.WaitOne();
            calculate = null;
            var failure = error;
            error = null;
            if (failure != null) throw new InvalidOperationException("Physics range failed.", failure);
        }

        private void EnsureWorkers(int required)
        {
            while (workers.Count < required)
            {
                var worker = new Worker();
                worker.Thread = new Thread(() => Work(worker))
                {
                    IsBackground = true,
                    Name = "KOE Physics " + (workers.Count + 1)
                };
                try
                {
                    workers.Add(worker);
                    worker.Thread.Start();
                }
                catch
                {
                    workers.Remove(worker);
                    worker.Ready.Dispose();
                    throw;
                }
            }
        }

        private void Work(Worker worker)
        {
            while (true)
            {
                worker.Ready.WaitOne();
                if (stopping) return;
                RunRanges();
                if (Interlocked.Decrement(ref remaining) == 0) completed.Set();
            }
        }

        private void RunRanges()
        {
            try
            {
                while (Volatile.Read(ref error) == null)
                {
                    int begin = Interlocked.Add(ref next, chunk) - chunk;
                    if (begin >= count) return;
                    calculate(begin, Math.Min(begin + chunk, count));
                }
            }
            catch (Exception failure)
            {
                Interlocked.CompareExchange(ref error, failure, null);
            }
        }

        private void CheckOwner()
        {
            if (Thread.CurrentThread.ManagedThreadId != owner)
                throw new InvalidOperationException("Physics worker pool must be used by its owner.");
        }

        public void Dispose()
        {
            CheckOwner();
            if (stopping) return;
            stopping = true;
            foreach (var worker in workers) worker.Ready.Set();
            foreach (var worker in workers)
            {
                worker.Thread.Join();
                worker.Ready.Dispose();
            }
            workers.Clear();
            completed.Dispose();
        }

        private sealed class Worker
        {
            internal readonly AutoResetEvent Ready = new AutoResetEvent(false);
            internal Thread Thread;
        }
    }
}
