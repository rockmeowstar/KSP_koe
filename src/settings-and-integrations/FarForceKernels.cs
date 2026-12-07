using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Soe.Menu
{
    internal static class FarForceKernels
    {
        private const string Owner = "koe.far.force-kernels";

        internal static void Install(Assembly assembly)
        {
            var type = assembly.GetType("FerramAerospaceResearch.FARAeroComponents.FARAeroPartModule", false);
            if (type == null) return;
            var accumulate = AccessTools.DeclaredMethod(type, "AddLocalForceAndTorque",
                new[] { typeof(Vector3), typeof(Vector3), typeof(Vector3) });
            var scale = AccessTools.DeclaredMethod(type, "ApplyForces", Type.EmptyTypes);
            Install(accumulate, "Accumulate", "7A814B56715B9286AD25A8EB735B38D7BECC62AA980953A5FF7BE84C219C51F8");
            Install(scale, "ScalePressure", "1CA01A5229C79275784A11C1D3D62864C6AFD5F92DED8EC610E2A25939B3F705");
        }

        private static void Install(MethodInfo target, string rewrite, string fingerprint)
        {
            if (!MethodContract.Matches(target, fingerprint)) return;
            string id = Owner + "." + rewrite;
            var harmony = new Harmony(id);
            try
            {
                harmony.Patch(target, transpiler: new HarmonyMethod(typeof(FarForceKernels), rewrite));
                Debug.Log("[KOE FAR] Installed " + target.Name + " numeric kernel.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(id);
                Debug.LogWarning("[KOE FAR] Retained " + target.Name + ": " + error);
            }
        }

        private static IEnumerable<CodeInstruction> Accumulate(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var type = original.DeclaringType;
            var code = instructions.ToList();
            if (code.Count < 4 || code[0].opcode != OpCodes.Ldarg_3 || code[1].opcode != OpCodes.Ldarg_0 ||
                code[2].opcode != OpCodes.Call || !code[3].LoadsField(AccessTools.Field(typeof(Part), "CoMOffset")) ||
                code.Any(instruction => instruction.labels.Count != 0 || instruction.blocks.Count != 0))
                throw new InvalidOperationException("Unexpected FAR force accumulation flow.");
            return OutputReferences(type).Concat(new[] {
                new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Ldarg_2),
                code[0], code[1], code[2], code[3],
                new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(FarForceAtoms), "Accumulate")),
                new CodeInstruction(OpCodes.Ret)
            }).ToArray();
        }

        private static IEnumerable<CodeInstruction> ScalePressure(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var type = original.DeclaringType;
            var direction = AccessTools.Field(type, "partLocalVelNorm");
            var torque = AccessTools.Field(type, "partLocalTorque");
            var code = instructions.ToList();
            int start = code.FindIndex(instruction => instruction.LoadsField(direction)) - 1;
            if (start < 0 || code[start].opcode != OpCodes.Ldarg_0)
                throw new InvalidOperationException("Missing FAR pressure entry.");
            int end = code.FindIndex(start + 1, instruction => instruction.StoresField(torque));
            if (end <= start || code[start].blocks.Count != 0 ||
                code.Skip(start + 1).Take(end - start).Any(instruction => instruction.labels.Count != 0 ||
                                                                        instruction.blocks.Count != 0))
                throw new InvalidOperationException("Unexpected FAR pressure control flow.");
            var getPart = AccessTools.PropertyGetter(typeof(PartModule), "part");
            var replacement = OutputReferences(type).Concat(new[] {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, direction),
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Call, getPart),
                new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(typeof(Part), "dragScalar")),
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Call, getPart),
                new CodeInstruction(OpCodes.Ldfld, AccessTools.Field(typeof(Part), "bodyLiftScalar")),
                new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(FarForceAtoms), "ScalePressure"))
            }).ToArray();
            replacement[0].labels.AddRange(code[start].labels);
            code.RemoveRange(start, end - start + 1);
            code.InsertRange(start, replacement);
            return code;
        }

        private static IEnumerable<CodeInstruction> OutputReferences(Type type)
        {
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            yield return new CodeInstruction(OpCodes.Ldflda, AccessTools.Field(type, "partLocalForce"));
            yield return new CodeInstruction(OpCodes.Ldarg_0);
            yield return new CodeInstruction(OpCodes.Ldflda, AccessTools.Field(type, "partLocalTorque"));
        }
    }
}
