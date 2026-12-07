using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using HarmonyLib;
using Parallax;
using UnityEngine;

internal static class ParallaxUvPoolLimit
{
    const string Owner = "soe.experimental.parallax-uv-pool";
    const int IdleCapacity = 750;

    internal static void Install()
    {
        var harmony = new Harmony(Owner);
        try
        {
            var type = typeof(PQSMod_Parallax);
            harmony.Patch(AccessTools.DeclaredMethod(type, "DetermineRequirements"),
                transpiler: Hook("TopUp"), postfix: Hook("Report"));
            harmony.Patch(AccessTools.DeclaredMethod(type, "OnQuadDestroy"),
                transpiler: Hook("LimitReturns"));
            int dropped = 0;
            while (PQSMod_Parallax.uvPool.Count > IdleCapacity)
            {
                PQSMod_Parallax.uvPool.Dequeue();
                dropped++;
            }
            Debug.Log("[SOE Parallax UV Pool] idle capacity=" + IdleCapacity + " discarded=" + dropped);
        }
        catch (Exception exception)
        {
            harmony.UnpatchAll(Owner);
            Debug.LogException(exception);
        }
    }

    static HarmonyMethod Hook(string method)
    {
        return new HarmonyMethod(typeof(ParallaxUvPoolLimit), method);
    }

    static IEnumerable<CodeInstruction> TopUp(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var matches = code.Where(item => item.opcode == OpCodes.Ldc_I4 &&
                                          Equals(item.operand, IdleCapacity)).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException("Unexpected Parallax UV reservation count");
        matches[0].opcode = OpCodes.Call;
        matches[0].operand = AccessTools.DeclaredMethod(typeof(ParallaxUvPoolLimit), "MissingIdle");
        return code;
    }

    static IEnumerable<CodeInstruction> LimitReturns(IEnumerable<CodeInstruction> instructions)
    {
        var code = instructions.ToList();
        var enqueue = AccessTools.DeclaredMethod(typeof(Queue<Vector3[]>), "Enqueue");
        var matches = code.Where(item => item.Calls(enqueue)).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException("Unexpected Parallax UV return count");
        matches[0].opcode = OpCodes.Call;
        matches[0].operand = AccessTools.DeclaredMethod(typeof(ParallaxUvPoolLimit), "Return");
        return code;
    }

    static int MissingIdle()
    {
        return Math.Max(0, IdleCapacity - PQSMod_Parallax.uvPool.Count);
    }

    static void Return(Queue<Vector3[]> pool, Vector3[] data)
    {
        if (pool.Count < IdleCapacity)
            pool.Enqueue(data);
    }

    static void Report(PQSMod_Parallax __instance)
    {
        Debug.Log("[SOE Parallax UV Pool] body=" + __instance.sphere.name +
                  " idle=" + PQSMod_Parallax.uvPool.Count +
                  " assigned=" + PQSMod_Parallax.quadPlanetUVs.Count);
    }
}
