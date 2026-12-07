using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Soe.Menu
{
    internal static class CloudMaterialMatrices
    {
        internal static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> source, ILGenerator generator)
        {
            var code = source.Select(instruction => new CodeInstruction(instruction)).ToList();
            var readMatrix = typeof(Camera).GetProperty("cameraToWorldMatrix").GetGetMethod();
            var writeMatrix = typeof(Material).GetMethod("SetMatrix", new[] { typeof(int), typeof(Matrix4x4) });
            var sites = new List<int>();
            for (int index = 3; index + 1 < code.Count; index++)
                if (code[index].Calls(readMatrix) &&
                    (Property(code[index - 3], "get_CameraToWorld_PROPERTY") ||
                     Property(code[index - 3], "get_GPUCameraToWorld_PROPERTY")))
                    sites.Add(index);
            if (sites.Count != 4) throw new NotSupportedException("Expected two pairs of cloud material camera reads.");

            RewritePair(code, generator, readMatrix, writeMatrix, sites[2], sites[3], true);
            RewritePair(code, generator, readMatrix, writeMatrix, sites[0], sites[1], false);
            return code;
        }

        private static void RewritePair(List<CodeInstruction> code, ILGenerator generator, MethodInfo readMatrix,
                                        MethodInfo writeMatrix, int first, int second, bool reconstruction)
        {
            var camera = code[first - 1].operand as FieldInfo;
            if (second != first + (reconstruction ? 7 : 6) || camera == null || camera.FieldType != typeof(Camera) ||
                !Equals(camera, code[second - 1].operand) || code[first - 1].opcode != OpCodes.Ldfld ||
                code[second - 1].opcode != OpCodes.Ldfld ||
                code[first - 2].opcode != OpCodes.Ldarg_0 || code[second - 2].opcode != OpCodes.Ldarg_0 ||
                !code[first].Calls(readMatrix) || !code[second].Calls(readMatrix) ||
                !Property(code[first - 3], "get_CameraToWorld_PROPERTY") ||
                !Property(code[second - 3], "get_GPUCameraToWorld_PROPERTY") ||
                !code[first + 1].Calls(writeMatrix) || second + 2 >= code.Count ||
                !Conversion(code[second + 1]) || !code[second + 2].Calls(writeMatrix))
                throw new NotSupportedException("The EVE material camera setup changed.");
            if (reconstruction && (code[first + 2].opcode != OpCodes.Ldarg_0 ||
                code[first + 3].opcode != OpCodes.Ldfld ||
                !Equals(code[first + 3].operand, code[first - 4].operand)))
                throw new NotSupportedException("The reconstructed cloud material owner changed.");

            for (int index = first; index <= second; index++)
                if (code[index].labels.Count != 0 || code[index].blocks.Count != 0)
                    throw new NotSupportedException("The EVE camera setup now crosses a control-flow boundary.");

            var matrix = generator.DeclareLocal(typeof(Matrix4x4));
            Remove(code[second - 2]);
            Remove(code[second - 1]);
            code[second].opcode = OpCodes.Ldloc;
            code[second].operand = matrix;
            code.Insert(first + 1, new CodeInstruction(OpCodes.Dup));
            code.Insert(first + 2, new CodeInstruction(OpCodes.Stloc, matrix));
        }

        private static void Remove(CodeInstruction instruction)
        {
            instruction.opcode = OpCodes.Nop;
            instruction.operand = null;
        }

        private static bool Property(CodeInstruction instruction, string name)
        {
            var getter = instruction.operand as MethodInfo;
            return getter != null && getter.IsStatic && getter.Name == name &&
                getter.DeclaringType.FullName == "Utils.ShaderProperties" &&
                Harmony.GetPatchInfo(getter) == null;
        }

        private static bool Conversion(CodeInstruction instruction)
        {
            var method = instruction.operand as MethodInfo;
            return method != null && method.IsStatic && method.Name == "GetGPUCameraToWorldMatrix" &&
                method.DeclaringType.FullName == "Utils.Tools" && Harmony.GetPatchInfo(method) == null;
        }
    }
}
