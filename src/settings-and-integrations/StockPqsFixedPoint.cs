using System;
using System.Diagnostics;
using HarmonyLib;
using Debug = UnityEngine.Debug;

internal static class StockPqsFixedPoint
{
    static Action<PQS> createQuads;
    static System.Reflection.MethodInfo subdivisionInit;

    internal static void Install(Harmony harmony)
    {
        var create = AccessTools.DeclaredMethod(typeof(PQS), "CreateQuads");
        var initialize = AccessTools.DeclaredMethod(typeof(PQS), "UpdateQuadsInit");
        subdivisionInit = AccessTools.DeclaredMethod(typeof(PQ), "UpdateSubdivisionInit");
        if (create == null || initialize == null || subdivisionInit == null)
            throw new MissingMethodException("Stock PQS startup traversal");
        createQuads = (Action<PQS>)Delegate.CreateDelegate(typeof(Action<PQS>), create);
        harmony.Patch(initialize, prefix: new HarmonyMethod(typeof(StockPqsFixedPoint), "Initialize"));
    }

    static bool Initialize(PQS __instance)
    {
        if (Harmony.GetPatchInfo(subdivisionInit) != null)
            return true;

        var timer = Stopwatch.StartNew();
        createQuads(__instance);
        __instance.isThinking = true;
        __instance.quadAllowBuild = false;
        int stable = 0;
        int passes = 0;
        while (stable < 10)
        {
            int previousCount = __instance.quadCount;
            bool couldChange = false;
            for (int index = 5; index >= 0; index--)
                couldChange |= Visit(__instance.quads[index]);
            ++passes;
            // Every leaf was evaluated against this fixed target. With no
            // mutation or callbacks, another traversal has the same result.
            if (!couldChange)
                break;
            stable = previousCount >= __instance.quadCount ? stable + 1 : 0;
        }

        __instance.quadAllowBuild = true;
        for (int index = 5; index >= 0; index--)
            __instance.quads[index].UpdateSubdivision();
        __instance.isThinking = false;
        Debug.Log("[SOE PQS init] " + __instance.name + " passes=" + passes + " quads=" + __instance.quadCount +
                  " ms=" + timer.Elapsed.TotalMilliseconds.ToString("F2"));
        return false;
    }

    static bool Visit(PQ quad)
    {
        quad.UpdateTargetRelativity();
        var sphere = quad.sphereRoot;
        if (quad.isSubdivided)
        {
            if (quad.subdivision > sphere.minLevel &&
                (quad.subdivision > sphere.maxLevel ||
                 quad.gcDist > sphere.collapseThresholds[quad.subdivision] * quad.subdivideThresholdFactor))
            {
                quad.Collapse();
                return true;
            }
            bool couldChange = false;
            for (int i = 0; i < 4; i++)
                if (quad.subNodes[i] != null)
                    couldChange |= Visit(quad.subNodes[i]);
            return couldChange;
        }
        if (quad.gcDist < sphere.subdivisionThresholds[quad.subdivision] * quad.subdivideThresholdFactor &&
            quad.subdivision < sphere.maxLevel)
        {
            quad.Subdivide();
            return true;
        }
        var update = quad.onUpdate;
        if (update == null)
            return false;
        update(quad);
        return true;
    }
}
