using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class StockPqsTangentNormals : MonoBehaviour
    {
        private const string Owner = "StockOverEngineering.Stock.PqsTangentNormals";
#if !SOE_CLOUD_RELEASE
        private static readonly HashSet<int> CheckedBodies = new HashSet<int>();
#endif
        internal static string UnavailableReason { get; private set; }

        private void Awake()
        {
#if SOE_CLOUD_RELEASE
            if (!StartupOptions.Enabled("terrain"))
#else
            if (!StartupOptions.Enabled(StartupOptions.PqsTangentNormals))
#endif
            {
                StartupOptions.Disarm(this);
                return;
            }
            var harmony = new Harmony(Owner);
            try
            {
                var target = AccessTools.DeclaredMethod(typeof(PQS), "BuildTangents", new[] { typeof(PQ) });
                if (target == null || !target.IsStatic || Harmony.GetPatchInfo(target) != null)
                    throw new NotSupportedException("Stock PQS tangent building is unavailable or already patched.");
#if SOE_CLOUD_RELEASE
                harmony.Patch(target, transpiler: Patch("ReadNormalsOnce"));
#else
                bool verify = Environment.GetEnvironmentVariable("SOE_PQS_TANGENT_ORACLE") == "1";
                if (verify)
                    harmony.CreateReversePatcher(target, Patch("StockTangents")).Patch(HarmonyReversePatchType.Original);
                harmony.Patch(target, prefix: verify ? Patch("StartSample") : null,
                    postfix: verify ? Patch("VerifySample") : null, transpiler: Patch("ReadNormalsOnce"));
#endif
                Debug.Log("[SOE PQS Tangents] Reads mesh normals once per terrain quad.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                UnavailableReason = error.Message;
                Debug.LogWarning("[SOE PQS Tangents] " + error.Message);
            }
            finally { StartupOptions.Disarm(this); }
        }

        private static HarmonyMethod Patch(string name)
        {
            return new HarmonyMethod(typeof(StockPqsTangentNormals), name);
        }

        internal static IEnumerable<CodeInstruction> ReadNormalsOnce(IEnumerable<CodeInstruction> input, ILGenerator generator)
        {
            var code = input.Select(instruction => new CodeInstruction(instruction)).ToList();
            var count = AccessTools.DeclaredField(typeof(PQS), "cacheVertCount");
            var mesh = AccessTools.DeclaredField(typeof(PQ), "mesh");
            var getter = typeof(Mesh).GetProperty("normals").GetGetMethod();
            var setter = typeof(Mesh).GetProperty("tangents").GetSetMethod();
            int site = Enumerable.Range(0, code.Count).Single(index => code[index].Calls(getter));
            if (count == null || count.FieldType != typeof(int) || !count.IsStatic ||
                mesh == null || mesh.FieldType != typeof(Mesh) || site < 2 ||
                code[site - 2].opcode != OpCodes.Ldarg_0 ||
                code[site - 1].opcode != OpCodes.Ldfld || !Equals(code[site - 1].operand, mesh) ||
                code.Any(instruction => instruction.blocks.Count != 0) ||
                code.Skip(site - 1).Take(2).Any(instruction => instruction.labels.Count != 0) ||
                code.Count(instruction => instruction.Calls(setter)) != 1 ||
                code.Any(instruction => (instruction.opcode == OpCodes.Stfld && Equals(instruction.operand, mesh)) ||
                    (instruction.opcode == OpCodes.Stsfld && Equals(instruction.operand, count))))
                throw new NotSupportedException("The stock PQS normal input has changed.");
            foreach (var instruction in code.Where(item => item.opcode == OpCodes.Call || item.opcode == OpCodes.Callvirt))
            {
                var call = instruction.operand as MethodInfo;
                if (call == getter || call == setter) continue;
                if (call == null || call.DeclaringType != typeof(Vector3) ||
                    (call.Name != "get_zero" && call.Name != "OrthoNormalize" && call.Name != "Cross" && call.Name != "Dot"))
                    throw new NotSupportedException("PQS may modify the input mesh while building tangents.");
            }

            var inputNormals = generator.DeclareLocal(typeof(Vector3[]));
            var original = generator.DefineLabel();
            code[0].labels.Add(original);
            code[site - 2].opcode = OpCodes.Nop;
            code[site - 2].operand = null;
            code[site - 1].opcode = OpCodes.Nop;
            code[site - 1].operand = null;
            code[site].opcode = OpCodes.Ldloc;
            code[site].operand = inputNormals;
            code.InsertRange(0, new[] {
                new CodeInstruction(OpCodes.Ldsfld, count),
                new CodeInstruction(OpCodes.Ldc_I4_0),
                new CodeInstruction(OpCodes.Ble, original),
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, mesh),
                new CodeInstruction(OpCodes.Callvirt, getter),
                new CodeInstruction(OpCodes.Stloc, inputNormals)
            });
            return code;
        }

#if !SOE_CLOUD_RELEASE
        private static void StartSample(PQ __0, out long __state)
        {
            __state = __0.sphereRoot != null && CheckedBodies.Add(__0.sphereRoot.GetInstanceID())
                ? Stopwatch.GetTimestamp() : 0;
        }

        private static unsafe void VerifySample(PQ __0, long __state)
        {
            if (__state == 0) return;
            long fastTicks = Stopwatch.GetTimestamp() - __state;
            Vector4[] actual = __0.mesh.tangents;
            long measured = Stopwatch.GetTimestamp();
            StockTangents(__0);
            long stockTicks = Stopwatch.GetTimestamp() - measured;
            Vector4[] stock = __0.mesh.tangents;
            if (actual.Length != stock.Length)
                throw new InvalidDataException("PQS tangent length changed on " + __0.sphereRoot.name);
            fixed (Vector4* fast = actual, reference = stock)
                for (int index = 0; index < actual.Length * 4; index++)
                    if (((uint*)fast)[index] != ((uint*)reference)[index])
                        throw new InvalidDataException("PQS tangent bits changed on " + __0.sphereRoot.name);
            Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "[SOE PQS Tangents] Oracle {0}: {1} vertices, stock={2:F2} us, optimized={3:F2} us",
                __0.sphereRoot.name, actual.Length, stockTicks * 1000000.0 / Stopwatch.Frequency,
                fastTicks * 1000000.0 / Stopwatch.Frequency));
            SaveSample(__0, stock);
        }

        private static void SaveSample(PQ quad, Vector4[] tangents)
        {
            string directory = Environment.GetEnvironmentVariable("KOE_STOCK_OUTPUT");
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return;
            var normals = quad.mesh.normals;
            var bitangents = (Vector3[])AccessTools.DeclaredField(typeof(PQS), "tan2").GetValue(null);
            string name = "pqs-tangent-" + quad.sphereRoot.GetInstanceID() + ".bin";
            using (var output = new BinaryWriter(File.Create(Path.Combine(directory, name))))
            {
                output.Write(quad.sphereRoot.name);
                output.Write(tangents.Length);
                for (int i = 0; i < tangents.Length; ++i)
                {
                    output.Write(normals[i].x);
                    output.Write(normals[i].y);
                    output.Write(normals[i].z);
                    output.Write(bitangents[i].x);
                    output.Write(bitangents[i].y);
                    output.Write(bitangents[i].z);
                    output.Write(tangents[i].x);
                    output.Write(tangents[i].y);
                    output.Write(tangents[i].z);
                    output.Write(tangents[i].w);
                }
            }
        }

        private static void StockTangents(PQ quad)
        {
            throw new NotSupportedException("PQS tangent oracle is not installed.");
        }
#endif
    }
}
