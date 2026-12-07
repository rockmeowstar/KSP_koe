using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using HarmonyLib;
using UnityEngine;

public static class ZeroForceFeature
{
    const string Owner = "koe.research.zero-accumulated-force";
    const string UnityHash = "E661981F033E2F1D32DB6E44D43C0E0C1783B4CB3115CAF393E7722673473317";
    static bool enabled;
    static uint calls;
    static long sampled, elapsed, skipped;
    static BinaryWriter writer;
    static int captured;

    public static string Install()
    {
        var target = AccessTools.DeclaredMethod(typeof(FlightIntegrator), "Integrate", new[] { typeof(Part) });
        if (target == null || Harmony.GetPatchInfo(target) != null)
            return "Stock FlightIntegrator.Integrate is unavailable or owned by a plugin";
        string player = Path.Combine(Path.GetDirectoryName(Application.dataPath), "UnityPlayer.dll");
        if (!File.Exists(player)) return "Unity player binary is unavailable";
        using (var stream = File.OpenRead(player))
        using (var sha = SHA256.Create())
            if (BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "") != UnityHash)
                return "Unity player binary differs from the verified zero-vector implementation";
        new Harmony(Owner).Patch(target, transpiler: new HarmonyMethod(typeof(ZeroForceFeature), "Rewrite"));
        return "Installed";
    }

    public static string Backend() { return "Exact zero force/torque bypass in FlightIntegrator.Integrate"; }
    public static void SetEnabled(bool value) { enabled = value; }
    public static long Applications() { return skipped; }
    public static long[] ReadCounters() { return new[] { sampled, elapsed, 0L, 0L }; }

    public static void StartCapture(string path)
    {
        writer = new BinaryWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536));
        writer.Write(0x3146465a);
        captured = 0;
    }

    public static void StopCapture()
    {
        writer.Close();
        writer = null;
    }

    static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> input)
    {
        var body = new List<CodeInstruction>(input);
        Replace(body, "AddForce", "force", "ApplyForce");
        Replace(body, "AddTorque", "torque", "ApplyTorque");
        return body;
    }

    static void Replace(List<CodeInstruction> body, string methodName, string fieldName, string replacementName)
    {
        var method = AccessTools.DeclaredMethod(typeof(Rigidbody), methodName, new[] { typeof(Vector3) });
        var field = AccessTools.DeclaredField(typeof(Part), fieldName);
        var convert = AccessTools.DeclaredMethod(typeof(Vector3d), "op_Implicit", new[] { typeof(Vector3d) });
        int i = body.FindIndex(code => code.Calls(method));
        int preceding = i - 1;
        if (preceding >= 1 && body[preceding].opcode == OpCodes.Pop && body[preceding - 1].opcode == OpCodes.Dup)
            preceding -= 2;
        if (preceding < 1 || !body[preceding].Calls(convert) || !body[preceding - 1].LoadsField(field) ||
            body.FindLastIndex(code => code.Calls(method)) != i)
            throw new InvalidOperationException("Unexpected stock callsite for accumulated " + fieldName);
        body[i].opcode = OpCodes.Call;
        body[i].operand = AccessTools.DeclaredMethod(typeof(ZeroForceFeature), replacementName);
    }

    static long Begin(Vector3 value, Rigidbody body, bool torque)
    {
        if (writer != null && captured < 65536)
        {
            writer.Write((byte)((torque ? 1 : 0) | (body != null ? 2 : 0)));
            writer.Write(value.x);
            writer.Write(value.y);
            writer.Write(value.z);
            captured++;
        }
        return (++calls & 63) == 0 ? Stopwatch.GetTimestamp() : 0;
    }

    static void End(long start)
    {
        if (start == 0) return;
        elapsed += Stopwatch.GetTimestamp() - start;
        sampled++;
    }

    static void ApplyForce(Rigidbody body, Vector3 value)
    {
        long start = Begin(value, body, false);
        if (enabled && ZeroForceMath.Zero(value) && body != null) skipped++;
        else body.AddForce(value);
        End(start);
    }

    static void ApplyTorque(Rigidbody body, Vector3 value)
    {
        long start = Begin(value, body, true);
        if (enabled && ZeroForceMath.Zero(value) && body != null) skipped++;
        else body.AddTorque(value);
        End(start);
    }
}
