using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Soe.FarVoxelPool
{
    public sealed class Bootstrap : MonoBehaviour
    {
        public static bool Available { get; private set; }

        private void Awake()
        {
            try
            {
                var far = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly =>
                    assembly.GetName().Name == "FerramAerospaceResearch");
                var voxel = far == null ? null : far.GetType("FerramAerospaceResearch.FARPartGeometry.VehicleVoxel");
                if (voxel == null) return;
                var setup = voxel.GetMethod("VoxelSetup", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                if (setup == null || Harmony.GetPatchInfo(setup) != null) return;
                Available = FindQuota(PatchProcessor.GetOriginalInstructions(setup), voxel) >= 0;
                if (!Available || !Koe.Retooled.RetooledOptions.Enabled("far-geometry")) return;
                var patch = typeof(Bootstrap).GetMethod("RentOnDemand", BindingFlags.Static | BindingFlags.NonPublic);
                new Harmony("StockOverEngineering.FAR.VoxelPool").Patch(setup, transpiler: new HarmonyMethod(patch));
            }
            catch (Exception error)
            {
                Available = false;
                Debug.LogWarning("[SOE FAR] Voxel pool kept its original initialization: " + error.Message);
            }
            finally { Destroy(gameObject); }
        }

        private static IEnumerable<CodeInstruction> RentOnDemand(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            var code = instructions.ToList();
            int quota = FindQuota(code, __originalMethod.DeclaringType);
            if (quota >= 0)
            {
                code[quota].opcode = OpCodes.Ldc_I4_0;
                code[quota].operand = null;
                Debug.Log("[SOE FAR] Voxel chunks allocated on demand.");
            }
            return code;
        }

        private static int FindQuota(IList<CodeInstruction> code, Type voxel)
        {
            const BindingFlags Fields = BindingFlags.Static | BindingFlags.NonPublic;
            var pool = voxel.GetField("clearedChunks", Fields);
            var limit = voxel.GetField("MAX_CHUNKS_IN_QUEUE", Fields);
            var highRes = voxel.GetField("useHigherResVoxels", Fields);
            var chunk = voxel.Assembly.GetType("FerramAerospaceResearch.FARPartGeometry.VoxelChunk");
            if (chunk == null || pool == null || limit == null || highRes == null ||
                pool.FieldType != typeof(Stack<>).MakeGenericType(chunk) ||
                limit.FieldType != typeof(int) || highRes.FieldType != typeof(bool))
                return -1;
            var push = pool.FieldType.GetMethod("Push", new[] { chunk });
            var trim = pool.FieldType.GetMethod("TrimExcess", Type.EmptyTypes);
            int result = -1;
            for (int i = 3; i + 19 < code.Count; i++)
            {
                if (!code[i].LoadsField(pool) || code[i + 1].opcode != OpCodes.Ldc_R8 ||
                    !Equals(code[i + 1].operand, 0d) ||
                    !code[i + 2].Calls(typeof(Vector3).GetProperty("zero").GetGetMethod()) ||
                    !code[i + 3].Calls(typeof(Vector3d).GetMethod("op_Implicit", new[] { typeof(Vector3) })) ||
                    code[i + 4].opcode != OpCodes.Ldc_I4_0 || code[i + 5].opcode != OpCodes.Ldc_I4_0 ||
                    code[i + 6].opcode != OpCodes.Ldc_I4_0 || code[i + 7].opcode != OpCodes.Ldnull ||
                    !code[i + 8].LoadsField(highRes) || code[i + 9].opcode != OpCodes.Newobj ||
                    ((ConstructorInfo)code[i + 9].operand).DeclaringType != chunk || !code[i + 10].Calls(push))
                    continue;
                if (!code[i + 11].IsLdloc() || !code[i + 12].LoadsConstant(1) || code[i + 13].opcode != OpCodes.Add ||
                    !code[i + 14].IsStloc() || !code[i + 15].IsLdloc() || !code[i + 16].LoadsField(limit) ||
                    (code[i + 17].opcode != OpCodes.Blt && code[i + 17].opcode != OpCodes.Blt_S) ||
                    !(code[i + 17].operand is Label) || !code[i].labels.Contains((Label)code[i + 17].operand) ||
                    !code[i + 18].LoadsField(pool) || !code[i + 19].Calls(trim))
                    continue;
                if (!code[i - 3].LoadsConstant(0) || !code[i - 2].IsStloc() ||
                    (code[i - 1].opcode != OpCodes.Br && code[i - 1].opcode != OpCodes.Br_S) ||
                    !(code[i - 1].operand is Label) || !code[i + 15].labels.Contains((Label)code[i - 1].operand) ||
                    !Equals(code[i - 2].operand, code[i + 14].operand) ||
                    !Equals(code[i - 2].operand, code[i + 15].operand) ||
                    !Equals(code[i + 11].operand, code[i + 15].operand))
                    continue;
                if (result >= 0) return -1;
                result = i + 16;
            }
            return result;
        }
    }
}
