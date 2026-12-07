using System;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Debug = UnityEngine.Debug;

// Schedule the same Kopernicus texture handles before their first blocking read.
internal sealed class StockPqsMapPrewarm
{
    const string Log = "[SOE PQS map prewarm] ";
    readonly Type handlerType;
    readonly MethodInfo preload;
    readonly MethodInfo updateUnload;
    readonly MethodInfo startUnload;
    CelestialBody cued;

    internal StockPqsMapPrewarm(Harmony harmony)
    {
        handlerType = AccessTools.TypeByName("Kopernicus.OnDemand.PQSMod_OnDemandHandler");
        if (handlerType == null)
            throw new MissingMemberException("Kopernicus PQS on-demand handler");
        preload = Required("PreloadMapSOs");
        updateUnload = Required("UpdateUnloadTime");
        startUnload = Required("StartMapSOUnload");
        harmony.Patch(Required("LoadMapSOs"),
                      prefix: new HarmonyMethod(typeof(StockPqsMapPrewarm), "BeforeLoad"),
                      postfix: new HarmonyMethod(typeof(StockPqsMapPrewarm), "AfterLoad"));
    }

    MethodInfo Required(string name)
    {
        var method = AccessTools.DeclaredMethod(handlerType, name);
        if (method == null)
            throw new MissingMethodException(handlerType.FullName, name);
        return method;
    }

    internal void Cue(CelestialBody body)
    {
        if (cued == body)
            return;
        cued = body;
        if (body == null || body.pqsController == null || body.pqsController.isActive)
            return;
        foreach (var component in body.pqsController.GetComponentsInChildren(handlerType, true))
        {
            var handler = component as PQSMod;
            if (handler == null || handler.sphere != body.pqsController || !handler.modEnabled)
                continue;
            var timer = Stopwatch.StartNew();
            try
            {
                preload.Invoke(handler, null);
                // Use Kopernicus's own lease for a prediction that the craft misses.
                updateUnload.Invoke(handler, null);
                startUnload.Invoke(handler, null);
                Debug.Log(Log + body.bodyName + " submittedMs=" + timer.Elapsed.TotalMilliseconds.ToString("F2"));
            }
            catch (TargetInvocationException error)
            {
                Debug.LogException(error.InnerException ?? error);
            }
        }
    }

    static void BeforeLoad(out long __state)
    {
        __state = Stopwatch.GetTimestamp();
    }

    static void AfterLoad(PQSMod __instance, long __state)
    {
        double elapsed = (Stopwatch.GetTimestamp() - __state) * 1000.0 / Stopwatch.Frequency;
        if (elapsed >= 0.5)
            Debug.Log(Log + __instance.sphere.name + " bindMs=" + elapsed.ToString("F2"));
    }
}
