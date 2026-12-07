using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class FarWorkerLifetime : MonoBehaviour
{
    private FieldInfo poolInstance, threads, queuedWork, mainThreadWork;
    private MethodInfo enqueue;
    private int sceneGeneration;
    private bool subscribed;

    public static int CompletedSweeps { get; private set; }
    public static int IncompleteSweeps { get; private set; }
    public static double WorstEnqueueMs { get; private set; }
    public static double WorstWorkerMs { get; private set; }

    private void Awake()
    {
        var pool = AccessTools.TypeByName("FerramAerospaceResearch.FARThreading.VoxelizationThreadpool");
        if (pool == null) return;
        poolInstance = AccessTools.Field(pool, "Instance");
        threads = AccessTools.Field(pool, "_threads");
        queuedWork = AccessTools.Field(pool, "queuedVoxelizations");
        mainThreadWork = AccessTools.Field(pool, "queuedMainThreadTasks");
        enqueue = AccessTools.Method(pool, "QueueVoxelization", new[] { typeof(Action) });
        if (poolInstance == null || !poolInstance.IsStatic || poolInstance.FieldType != pool
            || threads == null || threads.FieldType != typeof(Thread[])
            || queuedWork == null || queuedWork.FieldType != typeof(Queue<Action>)
            || mainThreadWork == null || !typeof(ICollection).IsAssignableFrom(mainThreadWork.FieldType)
            || enqueue == null || enqueue.IsStatic || enqueue.ReturnType != typeof(void))
            return;
        DontDestroyOnLoad(gameObject);
        GameEvents.onGameSceneLoadRequested.Add(ChangingScene);
        subscribed = true;
    }

    private void OnDestroy()
    {
        if (subscribed) GameEvents.onGameSceneLoadRequested.Remove(ChangingScene);
    }

    private void ChangingScene(GameScenes scene)
    {
        int generation = ++sceneGeneration;
        if (!HighLogic.LoadedSceneIsFlight) return;
        var active = FlightGlobals.ActiveVessel;
        int previousFlight = active == null ? 0 : active.GetInstanceID();
        StartCoroutine(AfterSceneLoad(scene, previousFlight, generation));
    }

    private static bool SceneReady(GameScenes scene, int previousFlight)
    {
        if (HighLogic.LoadedScene != scene) return false;
        if (scene != GameScenes.FLIGHT) return true;
        var active = FlightGlobals.ActiveVessel;
        return FlightGlobals.ready && active != null && active.GetInstanceID() != previousFlight;
    }

    private IEnumerator AfterSceneLoad(GameScenes scene, int previousFlight, int generation)
    {
        float expires = Time.realtimeSinceStartup + 60;
        do
        {
            yield return null;
            if (generation != sceneGeneration || Time.realtimeSinceStartup >= expires) yield break;
        }
        while (!SceneReady(scene, previousFlight));

        object pool = poolInstance.GetValue(null);
        var workers = (Thread[])threads.GetValue(pool);
        if (workers.Length == 0) yield break;
        var work = (ICollection)queuedWork.GetValue(pool);
        var mainWork = (ICollection)mainThreadWork.GetValue(pool);
        float retryUntil = Time.realtimeSinceStartup + 2;
        do
        {
            yield return null;
            if (generation != sceneGeneration) yield break;
            var batch = TryQueue(pool, workers, work, mainWork);
            if (batch == null) continue;
            while (batch.Completed < workers.Length)
            {
                if (generation != sceneGeneration || Time.realtimeSinceStartup >= retryUntil) yield break;
                yield return null;
            }
            if (batch.Visited == workers.Length)
            {
                CompletedSweeps++;
                WorstWorkerMs = Math.Max(WorstWorkerMs, batch.Milliseconds);
                batch.Dispose();
                yield break;
            }
            IncompleteSweeps++;
            batch.Dispose();
        }
        while (Time.realtimeSinceStartup < retryUntil);
    }

    private CleanWork TryQueue(object pool, Thread[] workers, ICollection work, ICollection mainWork)
    {
        if (!Monitor.TryEnter(pool)) return null;
        long start = Stopwatch.GetTimestamp();
        try
        {
            if (work.Count != 0 || !Monitor.TryEnter(mainWork)) return null;
            try
            {
                if (mainWork.Count != 0) return null;
                foreach (var worker in workers)
                    if ((worker.ThreadState & ThreadState.WaitSleepJoin) == 0) return null;
                var batch = new CleanWork(workers.Length);
                var arguments = new object[] { new Action(batch.Visit) };
                for (int i = 0; i < workers.Length; i++) enqueue.Invoke(pool, arguments);
                WorstEnqueueMs = Math.Max(WorstEnqueueMs, (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency);
                return batch;
            }
            finally
            {
                Monitor.Exit(mainWork);
            }
        }
        finally
        {
            Monitor.Exit(pool);
        }
    }

    private sealed class CleanWork : IDisposable
    {
        private readonly ManualResetEventSlim ready = new ManualResetEventSlim(false);
        private readonly HashSet<int> visited = new HashSet<int>();
        private readonly int workers;
        private readonly long started = Stopwatch.GetTimestamp();
        private long ended;
        private int completed;

        internal CleanWork(int workers) { this.workers = workers; }
        internal int Completed { get { return Volatile.Read(ref completed); } }
        internal int Visited { get { lock (visited) return visited.Count; } }
        internal double Milliseconds { get { return (Interlocked.Read(ref ended) - started) * 1000.0 / Stopwatch.Frequency; } }

        internal void Visit()
        {
            lock (visited)
            {
                visited.Add(Thread.CurrentThread.ManagedThreadId);
                if (visited.Count == workers) ready.Set();
            }
            // Never make the game thread wait for a worker. If the pool was
            // not really idle, let the other callbacks pass and try later.
            if (!ready.Wait(15)) ready.Set();
            Interlocked.Exchange(ref ended, Stopwatch.GetTimestamp());
            Interlocked.Increment(ref completed);
        }

        public void Dispose() { ready.Dispose(); }
    }
}
