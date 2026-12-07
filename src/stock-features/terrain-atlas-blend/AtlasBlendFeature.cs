using System;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

public static class AtlasBlendFeature
{
    const string Id = "koe.research.atlas-blend";
    static bool enabled;
    static uint calls;
    static long applications, samples, elapsed;
    static Action<MapSO, double, double> construct;

    public static string Install()
    {
        var coordinates = new[] { typeof(double), typeof(double) };
        var target = AccessTools.DeclaredMethod(typeof(CBTextureAtlasSO), "GetPixelCBTextureAtlasPoint", coordinates);
        var setup = AccessTools.DeclaredMethod(typeof(MapSO), "ConstructBilinearCoords", coordinates);
        var round = AccessTools.DeclaredMethod(typeof(Mathf), "RoundToInt", new[] { typeof(float) });
        if (target == null || setup == null || round == null ||
            Harmony.GetPatchInfo(target) != null || Harmony.GetPatchInfo(round) != null)
            return "Stock atlas blending or rounding is unavailable or already patched";
        construct = (Action<MapSO, double, double>)Delegate.CreateDelegate(typeof(Action<MapSO, double, double>), setup);
        new Harmony(Id).Patch(target, prefix: new HarmonyMethod(typeof(AtlasBlendFeature), "Prefix"),
            postfix: new HarmonyMethod(typeof(AtlasBlendFeature), "Postfix"));
        return "Installed";
    }

    public static string Backend() { return "Direct four-corner atlas blending, exact stock weights and material order"; }
    public static long Applications() { return applications; }
    public static long[] ReadCounters() { return new[] { samples, elapsed, 0L, 0L }; }
    public static void SetEnabled(bool value) { enabled = value; }

    static bool Prefix(CBTextureAtlasSO __instance, double __0, double __1,
        ref int ___minX, ref int ___maxX, ref int ___minY, ref int ___maxY,
        ref double ___centerXD, ref double ___centerYD, ref CBTextureAtlasSO.CBTextureAtlasPoint __result, out long __state)
    {
        __state = (++calls & 63) == 0 ? Stopwatch.GetTimestamp() : 0;
        if (!enabled || __instance.GetType() != typeof(CBTextureAtlasSO)) return true;
        construct(__instance, __0, __1);
        __result = AtlasBlend.Read(__instance, ___minX, ___maxX, ___minY, ___maxY, ___centerXD, ___centerYD);
        applications++;
        return false;
    }

    static void Postfix(long __state)
    {
        if (__state == 0) return;
        elapsed += Stopwatch.GetTimestamp() - __state;
        samples++;
    }
}
