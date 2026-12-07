using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using HarmonyLib;
using UnityEngine;

internal static unsafe class RegisteredParticleShift
{
    private static readonly bool Supported = CheckLayout();
    private static string results;
    private static Vector3[] expected;
    private static long batches, shifted;
    private static int checkedParticles;
    private static bool failed;
    [ThreadStatic] private static ParticleSystem.Particle[] shiftedOnRead;
    private const string NativeIo = "SoeParticleCopyTrace.dll";

    [DllImport(NativeIo, CallingConvention = CallingConvention.Cdecl)]
    private static extern void begin_registered_shift(int count, double x, double y, double z);
    [DllImport(NativeIo, CallingConvention = CallingConvention.Cdecl)]
    private static extern int end_registered_shift();

    private static ParticleSystem.Particle[] ReadAndShift(ParticleSystem system, int count, Vector3d offset)
    {
        shiftedOnRead = null;
        if (count < 16 || count > 512) return system.GetParticleBuffer();
        begin_registered_shift(count, offset.x, offset.y, offset.z);
        ParticleSystem.Particle[] buffer = null;
        try
        {
            buffer = system.GetParticleBuffer();
            return buffer;
        }
        finally
        {
            if (end_registered_shift() != 0) shiftedOnRead = buffer;
        }
    }

    internal static void EnableVerification(string output)
    {
        if (results != null || string.IsNullOrEmpty(output)) return;
        results = output;
        expected = new Vector3[4096];
        Application.quitting += Save;
    }

    private static void Save()
    {
        File.WriteAllText(results, "batches,particles,verified,mismatches\n" +
            string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3}\n",
                batches, shifted, checkedParticles, failed ? 1 : 0));
    }

    private static bool CheckLayout()
    {
        var item = new ParticleSystem.Particle();
        item.position = new Vector3(17, 29, 43);
        float* xyz = (float*)&item;
        return xyz[0] == 17 && xyz[1] == 29 && xyz[2] == 43;
    }

    internal static bool TrySubtract(ParticleSystem.Particle[] particles, int count, Vector3d offset)
    {
        if (shiftedOnRead != null)
        {
            bool fused = ReferenceEquals(particles, shiftedOnRead);
            shiftedOnRead = null;
            if (fused) return true;
        }
        if (!Supported || failed || particles == null || count <= 0 || count > particles.Length) return false;
        bool verify = expected != null && count <= expected.Length;
        if (verify)
            for (int i = count - 1; i >= 0; --i)
                expected[i] = (Vector3d)particles[i].position - offset;
        double x = offset.x, y = offset.y, z = offset.z;
        fixed (ParticleSystem.Particle* first = particles)
        {
            ParticleSystem.Particle* item = first + count;
            do
            {
                float* xyz = (float*)--item;
                xyz[0] = (float)((double)xyz[0] - x);
                xyz[1] = (float)((double)xyz[1] - y);
                xyz[2] = (float)((double)xyz[2] - z);
            } while (item != first);
        }
        if (results != null)
        {
            ++batches;
            shifted += count;
        }
        if (verify) CheckResult(particles, count);
        return true;
    }

    private static void CheckResult(ParticleSystem.Particle[] particles, int count)
    {
        for (int i = count - 1; i >= 0; --i)
        {
            var actual = particles[i].position;
            var reference = expected[i];
            float* a = (float*)&actual;
            float* b = (float*)&reference;
            if (*(int*)a == *(int*)b && ((int*)a)[1] == ((int*)b)[1] && ((int*)a)[2] == ((int*)b)[2])
                continue;
            for (int j = count - 1; j >= 0; --j) particles[j].position = expected[j];
            expected = null;
            failed = true;
            Debug.LogError("[SOE RegisteredParticleShift] Coordinates differ. Stock results restored.");
            return;
        }
        checkedParticles += count;
        if (checkedParticles >= 4096)
        {
            expected = null;
            Debug.Log("[SOE RegisteredParticleShift] Matched stock XYZ for " + checkedParticles + " particles");
        }
    }

    internal static bool TryInsert(List<CodeInstruction> body, ILGenerator il, bool? enableFused = null)
    {
        var field = AccessTools.DeclaredField(typeof(FloatingOrigin), "particleSystems");
        var offset = AccessTools.DeclaredField(typeof(FloatingOrigin), "offsetNonKrakensbane");
        var buffer = AccessTools.DeclaredMethod(typeof(ParticleSystemExt), "GetParticleBuffer");
        var write = AccessTools.DeclaredMethod(typeof(ParticleSystem), "SetParticles",
            new[] { typeof(ParticleSystem.Particle[]), typeof(int) });
        if (field == null || offset == null || buffer == null || write == null) return false;
        int section = body.FindIndex(i => i.LoadsField(field));
        if (section < 0) return false;
        int read = body.FindIndex(section, i => i.Calls(buffer));
        int finish = body.FindIndex(section, i => i.Calls(write)) - 3;
        int start = read + 9;
        if (read < section || finish <= start + 12 || body[read + 6].opcode != OpCodes.Ble_S ||
            !body[read + 3].IsStloc() || !body[start].IsLdloc() || !body[start + 1].IsStloc() ||
            body[start + 2].opcode != OpCodes.Br_S || !body[start + 3].IsLdloc() ||
            !body[finish + 1].IsLdloc() || !body[finish + 2].IsLdloc() ||
            !Equals(body[start].operand, body[finish + 2].operand) ||
            !Equals(body[start + 3].operand, body[read + 3].operand) ||
            !Equals(body[start + 3].operand, body[finish + 1].operand)) return false;
        int loadOffset = body.FindIndex(start + 4, i => i.LoadsField(offset));
        if (loadOffset < start + 4 || loadOffset >= finish || body[loadOffset - 1].opcode != OpCodes.Ldarg_0 ||
            body[start].labels.Count != 0 || body[finish].labels.Count != 0 ||
            body[start].blocks.Count != 0 || body[finish].blocks.Count != 0) return false;
        bool fuse = enableFused ?? OriginPhaseTrace.RegisteredFusedActive;
        if (fuse && (body[read].labels.Count != 0 || body[read].blocks.Count != 0)) return false;

        var written = il.DefineLabel();
        body[finish].labels.Add(written);
        body[read + 6].opcode = OpCodes.Ble;
        var readCount = new CodeInstruction(body[start].opcode, body[start].operand);
        body.InsertRange(start, new[] {
            new CodeInstruction(body[finish + 1].opcode, body[finish + 1].operand),
            new CodeInstruction(body[start].opcode, body[start].operand),
            new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, offset),
            new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(RegisteredParticleShift), "TrySubtract")),
            new CodeInstruction(OpCodes.Brtrue, written)
        });
        if (fuse)
        {
            body[read].operand = AccessTools.DeclaredMethod(typeof(RegisteredParticleShift), "ReadAndShift");
            body.InsertRange(read, new[] { readCount, new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, offset) });
        }
        return true;
    }
}
