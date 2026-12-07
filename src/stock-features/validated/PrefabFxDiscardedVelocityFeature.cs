using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using HarmonyLib;
using UnityEngine;

public static class PrefabFxDiscardedVelocityFeature
{
    const string Owner = "soe.stock.prefab-fx-discarded-velocity";
    const string PlayerHash = "E661981F033E2F1D32DB6E44D43C0E0C1783B4CB3115CAF393E7722673473317";
    const string ParticleModuleHash = "7619B5D776A37422110011CDC00FDC162753FD684E224638B5B0EE07F07952B4";
    const string MethodHash = "CF3E8DCAB9598841EBF919559282B66FEE698B4ED3EF8A3CDD81C94901707005";
    const int Start = 136;
    const int End = 181;
    static MethodInfo target;
    static Harmony harmony;
    static bool enabled;
    static bool trackApplications;
    static bool constructLifetime;
    static long applications;

    public static string Install()
    {
        return InstallForPlayer(Path.Combine(Path.GetDirectoryName(Application.dataPath), "UnityPlayer.dll"));
    }

    public static string InstallForPlayer(string playerPath)
    {
        if (!FileMatches(playerPath, PlayerHash) ||
            !FileMatches(typeof(ParticleSystem).Assembly.Location, ParticleModuleHash))
            return "Unrecognized Unity particle getter implementation";
        var method = AccessTools.DeclaredMethod(typeof(PrefabParticleFX), "OnEvent", new[] { typeof(float) });
        if (method == null || IsPatched(method) || HasOtherGetterPatches())
            return "Prefab effect method missing or owned by another plugin";
        using (var hash = SHA256.Create())
        {
            if (Hex(hash.ComputeHash(method.GetMethodBody().GetILAsByteArray())) != MethodHash)
                return "Unrecognized prefab effect method";
        }
        var original = PatchProcessor.GetOriginalInstructions(method);
        if (!Matches(original))
            return "Unrecognized discarded transform block";
        constructLifetime = Environment.GetEnvironmentVariable("SOE_PREFAB_FX_LIFETIME") == "1";
        if (constructLifetime && RewriteLifetime(new List<CodeInstruction>(Rewrite(original))).Count != 128)
            return "Unrecognized prefab lifetime writes";
        target = method;
        harmony = new Harmony(Owner);
        trackApplications = Environment.GetEnvironmentVariable("SOE_PREFAB_FX_TRACK") == "1";
        return "Installed";
    }

    public static void SetEnabled(bool value)
    {
        if (enabled == value) return;
        if (value)
        {
            if (target == null || IsPatched(target) || HasOtherGetterPatches())
                throw new InvalidOperationException("The stock prefab effect is unavailable");
            harmony.Patch(target, transpiler: new HarmonyMethod(typeof(PrefabFxDiscardedVelocityFeature), "RewriteInstalled"));
        }
        else
            harmony.Unpatch(target, HarmonyPatchType.Transpiler, Owner);
        enabled = value;
    }

    public static string Backend()
    {
        return constructLifetime ? "Prefab velocity reads removed; two-constant lifetime constructed directly" :
            "Prefab velocity reads removed";
    }
    public static long Applications() { return applications; }
    public static long[] ReadCounters() { return new long[4]; }
    static void CountApplication() { ++applications; }

    static bool IsPatched(MethodBase method)
    {
        var info = Harmony.GetPatchInfo(method);
        return info != null && info.Owners.Count != 0;
    }

    static string Hex(byte[] bytes)
    {
        return BitConverter.ToString(bytes).Replace("-", "");
    }

    static bool FileMatches(string path, string expected)
    {
        if (!File.Exists(path)) return false;
        using (var hash = SHA256.Create())
        using (var source = File.OpenRead(path))
            return Hex(hash.ComputeHash(source)) == expected;
    }

    static bool HasOtherGetterPatches()
    {
        var module = typeof(ParticleSystem.VelocityOverLifetimeModule);
        var curve = typeof(ParticleSystem.MinMaxCurve);
        var methods = new MethodBase[]
        {
            AccessTools.PropertyGetter(typeof(ParticleSystem), "velocityOverLifetime"),
            AccessTools.PropertyGetter(module, "x"),
            AccessTools.PropertyGetter(module, "y"),
            AccessTools.PropertyGetter(module, "z"),
            AccessTools.DeclaredMethod(module, "get_x_Injected"),
            AccessTools.DeclaredMethod(module, "get_y_Injected"),
            AccessTools.DeclaredMethod(module, "get_z_Injected"),
            AccessTools.PropertySetter(curve, "constant"),
            AccessTools.PropertyGetter(typeof(ParticleSystem.MainModule), "startLifetime"),
            AccessTools.DeclaredMethod(typeof(ParticleSystem.MainModule), "get_startLifetime_Injected"),
            AccessTools.PropertySetter(curve, "constantMin"),
            AccessTools.PropertySetter(curve, "constantMax"),
            AccessTools.PropertySetter(curve, "mode"),
            AccessTools.DeclaredConstructor(curve, new[] { typeof(float), typeof(float) }),
        };
        foreach (var method in methods)
            if (method == null || IsPatched(method)) return true;
        return false;
    }

    internal static bool Matches(List<CodeInstruction> body)
    {
        var module = typeof(ParticleSystem.VelocityOverLifetimeModule);
        var curve = typeof(ParticleSystem.MinMaxCurve);
        if (body.Count != 185 ||
            !body[135].StoresField(AccessTools.DeclaredField(typeof(PrefabParticleFX), "speedPower")) ||
            !body[138].Calls(AccessTools.PropertyGetter(typeof(ParticleSystem), "velocityOverLifetime")) ||
            !body[143].Calls(AccessTools.PropertyGetter(module, "x")) ||
            !body[148].Calls(AccessTools.PropertyGetter(module, "y")) ||
            !body[153].Calls(AccessTools.PropertyGetter(module, "z")) ||
            !body[164].Calls(AccessTools.PropertySetter(curve, "constant")) ||
            !body[172].Calls(AccessTools.PropertySetter(curve, "constant")) ||
            !body[180].Calls(AccessTools.PropertySetter(curve, "constant")) ||
            !body[183].Calls(AccessTools.DeclaredMethod(typeof(ParticleSystem), "Play", Type.EmptyTypes)))
            return false;
        for (int i = Start; i < End; ++i)
            if (body[i].labels.Count != 0 || body[i].blocks.Count != 0) return false;
        return true;
    }

    internal static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> original)
    {
        var body = new List<CodeInstruction>(original);
        if (Matches(body))
            body.RemoveRange(Start, End - Start);
        return body;
    }

    internal static List<CodeInstruction> RewriteLifetime(List<CodeInstruction> body)
    {
        var curve = typeof(ParticleSystem.MinMaxCurve);
        var main = typeof(ParticleSystem.MainModule);
        if (body.Count != 140 ||
            !body[104].Calls(AccessTools.PropertyGetter(main, "startLifetime")) ||
            !body[114].Calls(AccessTools.PropertySetter(curve, "constantMin")) ||
            !body[121].Calls(AccessTools.PropertySetter(curve, "constantMax")) ||
            !body[124].Calls(AccessTools.PropertySetter(curve, "mode")) ||
            !body[127].Calls(AccessTools.PropertySetter(main, "startLifetime")))
            return body;
        for (int i = 103; i <= 126; ++i)
            if (body[i].labels.Count != 0 || body[i].blocks.Count != 0) return body;
        var replacement = new List<CodeInstruction> { body[125] };
        replacement.AddRange(body.GetRange(109, 5));
        replacement.AddRange(body.GetRange(116, 5));
        replacement.Add(new CodeInstruction(OpCodes.Newobj,
            AccessTools.DeclaredConstructor(curve, new[] { typeof(float), typeof(float) })));
        body.RemoveRange(103, 24);
        body.InsertRange(103, replacement);
        return body;
    }

    static IEnumerable<CodeInstruction> RewriteInstalled(IEnumerable<CodeInstruction> original)
    {
        var body = new List<CodeInstruction>(Rewrite(original));
        if (body.Count != 140) return body;
        if (constructLifetime)
            body = RewriteLifetime(body);
        if (trackApplications)
        {
            // The optional second splice removes twelve instructions before
            // the application counter insertion point.
            int offset = body.Count == 128 ? 12 : 0;
            body.Insert(Start - offset, new CodeInstruction(OpCodes.Call,
                AccessTools.DeclaredMethod(typeof(PrefabFxDiscardedVelocityFeature), "CountApplication")));
        }
        return body;
    }
}
