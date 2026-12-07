using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

public static class OriginParticleFeature
{
    const string Id = "koe.research.floating-origin-particle";
    static MethodInfo target;
    static Harmony harmony;
    static bool enabled, patched;
    static long applications;
    static BinaryWriter capture;
    static Vector3 input;
    static int records;
    static bool verifyFixed;
    static bool sharedEffects;

    public static string Install()
    {
        sharedEffects = Environment.GetEnvironmentVariable("SOE_PARTICLE_SHARED") == "1";
        target = sharedEffects ? AccessTools.DeclaredMethod(typeof(EffectBehaviour), "OffsetParticles", new[] { typeof(Vector3d) }) :
            AccessTools.DeclaredMethod(typeof(FloatingOrigin), "setOffset", new[] { typeof(Vector3d), typeof(Vector3d) });
        if (target == null) return "Stock world-particle update unavailable";
        var existing = Harmony.GetPatchInfo(target);
        if (existing != null && (sharedEffects || existing.Owners.Count != 1 ||
            !System.Linq.Enumerable.Contains(existing.Owners, "koe.research.origin-lazy-velocity")))
            return "Unexpected owner of the world-particle update";
        verifyFixed = true;
        harmony = new Harmony(Id);
        return "Installed";
    }

    public static string Backend()
    {
        return "Correct stock world-particle position writeback in " + (sharedEffects ? "EffectBehaviour" : "FloatingOrigin");
    }
    public static long Applications() { return applications; }
    public static long[] ReadCounters() { return new[] { applications, 0L, 0L, 0L }; }

    public static void SetEnabled(bool value)
    {
        if (patched && enabled == value) return;
        if (patched) harmony.Unpatch(target, HarmonyPatchType.All, Id);
        enabled = value;
        if (value)
        {
            var rewrite = new HarmonyMethod(typeof(OriginParticleFeature), "Rewrite");
#if PROFILE_PARTICLE_COPY
            if (sharedEffects && ParticleCopyTrace.LeanRequested && ParticleCopyTrace.EnableLean())
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(ParticleCopyTrace), "BeginShift"),
                    transpiler: rewrite, finalizer: new HarmonyMethod(typeof(ParticleCopyTrace), "EndShift"));
            else
#endif
                harmony.Patch(target, transpiler: rewrite);
        }
        patched = value;
    }

    public static void StartCapture(string path)
    {
        if (capture != null) throw new InvalidOperationException("Origin-particle capture already open");
        capture = new BinaryWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 65536));
        capture.Write(0x3153504F);
        records = 0;
        verifyFixed = true;
        if (patched) harmony.Unpatch(target, HarmonyPatchType.Transpiler, Id);
        harmony.Patch(target, transpiler: new HarmonyMethod(typeof(OriginParticleFeature), "Rewrite"));
    }

    public static void StopCapture()
    {
        capture.Dispose();
        capture = null;
        harmony.Unpatch(target, HarmonyPatchType.Transpiler, Id);
        if (patched) harmony.Patch(target, transpiler: new HarmonyMethod(typeof(OriginParticleFeature), "Rewrite"));
    }

    static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions, ILGenerator il)
    {
        var body = new List<CodeInstruction>(instructions);
        var particle = typeof(ParticleSystem.Particle);
        var get = AccessTools.PropertyGetter(particle, "position");
        var set = AccessTools.PropertySetter(particle, "position");
        int copy = body.FindIndex(i => i.opcode == OpCodes.Ldelem && Equals(i.operand, particle));
        if (copy < 2 || (!sharedEffects && copy != body.FindLastIndex(i => i.opcode == OpCodes.Ldelem && Equals(i.operand, particle))) ||
            !body[copy - 2].IsLdloc() || !body[copy - 1].IsLdloc() || !body[copy + 1].IsStloc() ||
            !body[copy + 3].Calls(get))
            throw new InvalidOperationException("Unexpected stock world-particle read");
        int save = body.FindIndex(copy + 4, i => i.Calls(set));
        if (save < 0 || save == body.FindLastIndex(i => i.Calls(set)))
            throw new InvalidOperationException("Unexpected stock world-particle writes");
        if (sharedEffects)
        {
            int second = body.FindIndex(save + 1, i => i.opcode == OpCodes.Ldelem && Equals(i.operand, particle));
            int stored = body.FindIndex(save + 1, i => i.opcode == OpCodes.Stelem && Equals(i.operand, particle));
            if (second <= save || stored <= second)
                throw new InvalidOperationException("Unexpected stock distinction between particle emitter lists");
        }
        int local = LocalIndex(body[copy + 1]);
        var addresses = new List<int>();
        for (int i = copy + 2; i < save; i++)
            if ((body[i].opcode == OpCodes.Ldloca || body[i].opcode == OpCodes.Ldloca_S) && LocalIndex(body[i]) == local)
                addresses.Add(i);
        if (addresses.Count != 2 || addresses[0] != copy + 2)
            throw new InvalidOperationException("Unexpected stock particle temporary");

        bool apply = capture != null ? verifyFixed : enabled;
        LocalBuilder reference = null;
        if (apply)
        {
            reference = il.DeclareLocal(particle.MakeByRefType());
            body[copy].opcode = OpCodes.Ldelema;
            body[copy + 1].opcode = OpCodes.Stloc;
            body[copy + 1].operand = reference;
            foreach (int index in addresses)
            {
                body[index].opcode = OpCodes.Ldloc;
                body[index].operand = reference;
            }
        }
        if (capture != null)
        {
            body.InsertRange(save + 1, new[]
            {
                new CodeInstruction(apply ? OpCodes.Ldloc : body[addresses[0]].opcode, body[addresses[0]].operand),
                new CodeInstruction(body[copy - 2].opcode, body[copy - 2].operand),
                new CodeInstruction(body[copy - 1].opcode, body[copy - 1].operand),
                new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(OriginParticleFeature), "Record"))
            });
            body.InsertRange(copy + 4, new[]
            {
                new CodeInstruction(OpCodes.Dup),
                new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(OriginParticleFeature), "Remember"))
            });
        }
        else if (apply)
            body.Insert(save + 1, new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(OriginParticleFeature), "Count")));
        if (sharedEffects && enabled)
        {
            if (ParticleShiftRewrite.TryRewrite(body, 2))
            {
                UnityEngine.Debug.Log("[SOE ParticleShift] Fused both stock world-particle loops");
#if BATCH_PARTICLE_SHIFT
                var resolve = AccessTools.DeclaredMethod(typeof(ParticleShiftMath), "Resolve");
                int site = body.FindIndex(i => i.Calls(resolve));
                if (site >= 0 && ParticleBatchIntegration.TryLoad() &&
                    ParticleBatchIntegration.TryInsert(body, il, site))
                    UnityEngine.Debug.Log("[SOE ParticleBatch] First world-particle loop patched");
                else
                    UnityEngine.Debug.LogWarning("[SOE ParticleBatch] Scalar loop retained");
#endif
#if PROFILE_PARTICLE_COPY
                if (!ParticleCopyTrace.LeanRequested && !ParticleCopyTrace.TryInsert(body))
                    UnityEngine.Debug.LogWarning("[SOE ParticleCopyTrace] Native particle tracing unavailable");
#endif
            }
            else
                UnityEngine.Debug.LogWarning("[SOE ParticleShift] Unrecognized IL; previous correction retained");
        }
        return body;
    }

    static int LocalIndex(CodeInstruction instruction)
    {
        var builder = instruction.operand as LocalBuilder;
        if (builder != null) return builder.LocalIndex;
        if (instruction.operand != null) return Convert.ToInt32(instruction.operand);
        if (instruction.opcode == OpCodes.Stloc_0) return 0;
        if (instruction.opcode == OpCodes.Stloc_1) return 1;
        if (instruction.opcode == OpCodes.Stloc_2) return 2;
        if (instruction.opcode == OpCodes.Stloc_3) return 3;
        throw new InvalidOperationException("Unexpected local operand in stock world particles");
    }

    static void Count() { applications++; }
    static void Remember(Vector3 value) { input = value; }

    static void Record(ref ParticleSystem.Particle updated, ParticleSystem.Particle[] buffer, int index)
    {
        if (records++ >= 4096) return;
        Write(input);
        Write(updated.position);
        Write(buffer[index].position);
    }

    static void Write(Vector3 value)
    {
        capture.Write(value.x);
        capture.Write(value.y);
        capture.Write(value.z);
    }
}
