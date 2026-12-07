using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Debug = UnityEngine.Debug;

internal static class StockPqsFarBuildBudget
{
    const string Owner = "soe.experimental.stock-pqs-far-build";
    const string Log = "[SOE PQS Far Build] ";
    static Dictionary<PQS, Build> pending;
    static FieldInfo thinking;
    static Build initialising;

    internal static void Install()
    {
        var harmony = new Harmony(Owner);
        try
        {
            thinking = AccessTools.DeclaredField(typeof(PQS), "isThinking");
            if (thinking == null || thinking.FieldType != typeof(bool))
                throw new MissingFieldException("PQS", "isThinking");
            pending = new Dictionary<PQS, Build>();
            harmony.Patch(Required("UpdateQuadsInit"), prefix: Hook("BeginInit"),
                          transpiler: Hook("ReplaceRootBuild"), finalizer: Hook("EndInit"));
            harmony.Patch(Required("UpdateQuads"), prefix: Hook("Advance"));
            harmony.Patch(Required("ResetSphere"), prefix: Hook("Cancel"));
        }
        catch (Exception exception)
        {
            harmony.UnpatchAll(Owner);
            pending = null;
            Debug.LogException(exception);
        }
    }

    internal static void Clear()
    {
        if (pending != null)
            pending.Clear();
    }

    internal static void RunAhead()
    {
        if (pending == null || pending.Count == 0)
            return;
        var body = FlightGlobals.currentMainBody;
        if (body != null && body.pqsController != null && pending.ContainsKey(body.pqsController))
            Advance(body.pqsController);
    }

    internal static bool HasPending(PQS sphere)
    {
        return pending != null && sphere != null && pending.ContainsKey(sphere);
    }

    static MethodInfo Required(string name)
    {
        var method = AccessTools.DeclaredMethod(typeof(PQS), name);
        if (method == null)
            throw new MissingMethodException("PQS", name);
        return method;
    }

    static HarmonyMethod Hook(string name)
    {
        return new HarmonyMethod(typeof(StockPqsFarBuildBudget), name);
    }

    static bool Eligible(PQS sphere)
    {
        if (!HighLogic.LoadedSceneIsFlight || !FlightGlobals.ready || MapView.MapIsEnabled ||
            TimeWarp.CurrentRate != 1)
            return false;
        var vessel = FlightGlobals.ActiveVessel;
        var body = vessel == null ? null : vessel.mainBody;
        if (body == null || body != FlightGlobals.currentMainBody || body.pqsController != sphere)
            return false;
        double distance = body.Radius + Math.Max(1000000d, body.Radius * 3d);
        var camera = FlightCamera.fetch;
        return (vessel.GetWorldPos3D() - body.position).sqrMagnitude > distance * distance && camera != null &&
               (camera.transform.position - vessel.transform.position).sqrMagnitude < 100000f * 100000f;
    }

    static void BeginInit(PQS __instance, out Build __state)
    {
        __state = initialising;
        Cancel(__instance);
        initialising = Eligible(__instance) ? new Build(__instance) : null;
    }

    static Exception EndInit(Build __state, Exception __exception)
    {
        var batch = initialising;
        initialising = __state;
        if (__exception == null && batch != null && batch.Count != 0)
        {
            batch.StartFrame = Time.frameCount;
            batch.Generation = batch.Sphere.quads;
            pending[batch.Sphere] = batch;
            Debug.Log(Log + batch.Sphere.name + " pendingRoots=" + batch.Count);
        }
        return __exception;
    }

    static IEnumerable<CodeInstruction> ReplaceRootBuild(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var stock = AccessTools.DeclaredMethod(typeof(PQ), "UpdateSubdivision");
        var replacement = AccessTools.DeclaredMethod(typeof(StockPqsFarBuildBudget), "QueueOrBuild");
        var matches = code.Where(item => item.Calls(stock)).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException("Unexpected stock PQS root build call count: " + matches.Length);
        matches[0].opcode = OpCodes.Call;
        matches[0].operand = replacement;
        return code;
    }

    static void QueueOrBuild(PQ quad)
    {
        var batch = initialising;
        if (batch == null || quad == null || quad.sphereRoot != batch.Sphere)
        {
            quad.UpdateSubdivision();
            return;
        }
        batch.Roots[batch.Count++] = quad;
    }

    static bool Advance(PQS __instance)
    {
        Build batch;
        if (!pending.TryGetValue(__instance, out batch))
            return true;
        if (!ReferenceEquals(batch.Generation, __instance.quads))
        {
            Cancel(__instance);
            return true;
        }
        if (batch.Frame == Time.frameCount)
            return false;
        bool completeNow = !Eligible(__instance);
        int frameAge = Time.frameCount - batch.StartFrame;
        if (!completeNow && (frameAge <= 2 || (frameAge <= 15 && Time.unscaledDeltaTime > .025f)))
            return false;
        batch.Frame = Time.frameCount;
        long start = Stopwatch.GetTimestamp();
        bool wasThinking = (bool)thinking.GetValue(__instance);
        thinking.SetValue(__instance, true);
        try
        {
            do
            {
                var root = batch.Roots[batch.Next++];
                if (root != null && root.sphereRoot == __instance && root.isActive)
                    root.UpdateSubdivision();
            } while (completeNow && batch.Next < batch.Count && IsPending(batch));
        }
        catch
        {
            if (IsPending(batch))
                pending.Remove(__instance);
            throw;
        }
        finally
        {
            // Stock PQS.Update treats a thinking flag left between frames as
            // an interrupted build and restarts the entire sphere.
            thinking.SetValue(__instance, wasThinking);
        }
        batch.PeakMs = Math.Max(batch.PeakMs, (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency);
        if (batch.Next == batch.Count && IsPending(batch))
        {
            pending.Remove(__instance);
            Debug.Log(Log + __instance.name + " processedRoots=" + batch.Count +
                      " peakMs=" + batch.PeakMs.ToString("F2") + " sync=" + completeNow);
        }
        return false;
    }

    static bool IsPending(Build batch)
    {
        Build current;
        return pending.TryGetValue(batch.Sphere, out current) && ReferenceEquals(current, batch);
    }

    static void Cancel(PQS __instance)
    {
        if (pending.Remove(__instance))
            Debug.Log(Log + __instance.name + " cancelled old roots");
    }

    sealed class Build
    {
        internal readonly PQS Sphere;
        internal readonly PQ[] Roots = new PQ[6];
        internal PQ[] Generation;
        internal int Count, Next;
        internal int StartFrame;
        internal int Frame = -1;
        internal double PeakMs;

        internal Build(PQS sphere)
        {
            Sphere = sphere;
        }
    }
}
