using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class PartSetReclamation
{
    const BindingFlags Fields = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;
    static FieldInfo vessel, parts, ship;
    static SubscriptionList flowState, flowMode;
    static string log;
    static readonly FlightListener listener = new FlightListener();

    sealed class FlightListener
    {
        internal void OnReady() { Prune("flight-ready"); }
    }

    sealed class SubscriptionList
    {
        readonly object owner;
        readonly IList entries;
        readonly FieldInfo originator, firing;
        readonly Action<int, int> removeRange;
        readonly string callback;
        readonly FieldInfo handler;

        internal SubscriptionList(object owner, string callback)
        {
            this.owner = owner;
            this.callback = callback;
            Type type = owner.GetType();
            entries = (IList)type.GetField("events", Fields).GetValue(owner);
            firing = type.GetField("numEventsFiring", Fields);
            Type entryType = entries.GetType().GetGenericArguments()[0];
            originator = entryType.GetField("originator", Fields);
            handler = entryType.GetField("evt", Fields);
            removeRange = (Action<int, int>)Delegate.CreateDelegate(typeof(Action<int, int>), entries,
                entries.GetType().GetMethod("RemoveRange", new[] { typeof(int), typeof(int) }));
            if (firing == null || originator == null || handler == null)
                throw new InvalidOperationException("Unsupported GameEvents subscription layout");
        }

        internal int Count { get { return entries.Count; } }

        internal int Prune()
        {
            return (int)firing.GetValue(owner) == 0 ? Compact(entries, IsObsolete, removeRange) : 0;
        }

        bool IsObsolete(object entry)
        {
            var set = originator.GetValue(entry) as PartSet;
            if (set == null || set.GetType() != typeof(PartSet)) return false;
            var subscribed = (Delegate)handler.GetValue(entry);
            if (subscribed.Method.DeclaringType != typeof(PartSet) || subscribed.Method.Name != callback ||
                !DestroyedOwner(set)) return false;
            // The stock finalizer only removes these two subscriptions, on the GC thread.
            GC.SuppressFinalize(set);
            return true;
        }
    }

    public static string Install(string outputPath)
    {
        var hook = typeof(PartSet).GetMethod("HookEvents", Fields);
        if (hook == null || Harmony.GetPatchInfo(hook) != null)
            return "PartSet.HookEvents is unavailable or another plugin owns its lifecycle";
        vessel = typeof(PartSet).GetField("vessel", Fields);
        parts = typeof(PartSet).GetField("targetParts", Fields);
        ship = typeof(PartSet).GetField("ship", Fields);
        if (vessel == null || vessel.FieldType != typeof(Vessel) || parts == null ||
            parts.FieldType != typeof(HashSet<Part>) || ship == null || ship.FieldType != typeof(ShipConstruct))
            return "Unsupported stock PartSet owner layout";
        flowState = new SubscriptionList(GameEvents.onPartResourceFlowStateChange, "OnFlowStateChange");
        flowMode = new SubscriptionList(GameEvents.onPartResourceFlowModeChange, "OnFlowModeChange");
        log = outputPath;
        SceneManager.sceneLoaded += AfterSceneLoad;
        GameEvents.onFlightReady.Add(listener.OnReady);
        return "Installed";
    }

    static bool DestroyedOwner(PartSet set)
    {
        var owner = (Vessel)vessel.GetValue(set);
        if (!ReferenceEquals(owner, null)) return owner == null;
        if (ship.GetValue(set) != null) return false;
        var targets = (HashSet<Part>)parts.GetValue(set);
        if (targets == null || targets.Count == 0) return false;
        bool hasOwner = false;
        foreach (var part in targets)
        {
            if (part != null) return false;
            hasOwner |= !ReferenceEquals(part, null);
        }
        return hasOwner;
    }

    static void AfterSceneLoad(Scene scene, LoadSceneMode mode) { Prune("scene-" + scene.buildIndex); }

    static void Prune(string stage)
    {
        var start = Stopwatch.GetTimestamp();
        int state = flowState.Prune();
        int mode = flowMode.Prune();
        using (var writer = File.AppendText(log))
            writer.WriteLine(String.Format(CultureInfo.InvariantCulture, "{0}\t{1}\t{2}\t{3}\t{4}\t{5:F3}",
                stage, state, mode, flowState.Count, flowMode.Count,
                (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency));
    }

    public static int Compact(IList list, Predicate<object> remove, Action<int, int> removeRange)
    {
        int count = list.Count;
        int write = 0;
        for (int read = 0; read < count; read++)
        {
            var entry = list[read];
            if (remove(entry)) continue;
            if (write != read) list[write] = entry;
            write++;
        }
        int removed = count - write;
        if (removed != 0) removeRange(write, removed);
        return removed;
    }
}
