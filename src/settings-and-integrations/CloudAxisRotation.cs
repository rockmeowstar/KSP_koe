using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class CloudAxisRotation : MonoBehaviour
    {
        private const string PatchId = "StockOverEngineering.Eve.AxisRotation";
        internal static string UnavailableReason { get; private set; }

        private void Awake()
        {
            Harmony harmony = null;
            try
            {
                var type = AccessTools.TypeByName("Atmosphere.CloudsPQS");
                if (type == null)
                {
                    UnavailableReason = "Requires the EVE cloud rotation updater.";
                    return;
                }
                if (!StartupOptions.Enabled(StartupOptions.EveAxisRotation)) return;
                var update = AccessTools.DeclaredMethod(type, "Update", Type.EmptyTypes);
                var axis = AccessTools.DeclaredMethod(typeof(QuaternionD), "AngleAxis",
                    new[] { typeof(double), typeof(Vector3d) });
                if (update == null || axis == null || Harmony.GetPatchInfo(update) != null || Harmony.GetPatchInfo(axis) != null)
                    throw new NotSupportedException("A different EVE rotation path is active.");
                var expected = BitConverter.GetBytes(Math.PI / 180.0);
                var instructions = PatchProcessor.GetOriginalInstructions(axis);
                if (instructions.Count(c => c.opcode == OpCodes.Ldc_R8 && c.operand is double &&
                    BitConverter.GetBytes((double)c.operand).SequenceEqual(expected)) != 2 ||
                    !instructions.Any(c => c.Calls(typeof(Math).GetMethod("Cos", new[] { typeof(double) }))) ||
                    !instructions.Any(c => c.Calls(typeof(Math).GetMethod("Sin", new[] { typeof(double) }))))
                    throw new NotSupportedException("The stock quaternion implementation changed.");
                harmony = new Harmony(PatchId);
                harmony.Patch(update, transpiler: new HarmonyMethod(typeof(CloudAxisRotation), "Rewrite"));
                Debug.Log("[SOE EVE Axis Rotation] Uses exact unit-axis rotations at six sites.");
            }
            catch (Exception error)
            {
                if (harmony != null) harmony.UnpatchAll(PatchId);
                UnavailableReason = error.Message;
                Debug.LogWarning("[SOE EVE Axis Rotation] " + error.Message);
            }
            finally
            {
                StartupOptions.Disarm(this);
            }
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> source)
        {
            var code = source.Select(instruction => new CodeInstruction(instruction)).ToList();
            var stock = typeof(QuaternionD).GetMethod("AngleAxis", new[] { typeof(double), typeof(Vector3d) });
            var axes = new[] {
                typeof(Vector3).GetProperty("right").GetGetMethod(),
                typeof(Vector3).GetProperty("up").GetGetMethod(),
                typeof(Vector3).GetProperty("forward").GetGetMethod()
            };
            var kernel = typeof(CloudAxisKernel);
            var methods = new[] { AccessTools.DeclaredMethod(kernel, "X"), AccessTools.DeclaredMethod(kernel, "Y"),
                AccessTools.DeclaredMethod(kernel, "Z") };
            int site = 0;
            for (int index = 2; index < code.Count; ++index)
            {
                if (!code[index].Calls(stock)) continue;
                var getter = code[index - 2].operand as MethodInfo;
                var convert = code[index - 1].operand as MethodInfo;
                int direction = site % axes.Length;
                if (site >= 6 || !Equals(getter, axes[direction]) || convert == null ||
                    convert.Name != "op_Implicit" || convert.ReturnType != typeof(Vector3d) ||
                    !convert.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(new[] { typeof(Vector3) }) ||
                    Harmony.GetPatchInfo(getter) != null || Harmony.GetPatchInfo(convert) != null ||
                    code[index].labels.Count != 0 || code[index].blocks.Count != 0)
                    throw new NotSupportedException("The EVE detail rotation operands changed.");
                Remove(code[index - 2]);
                Remove(code[index - 1]);
                code[index].operand = methods[direction];
                ++site;
            }
            if (site != 6) throw new NotSupportedException("Expected six EVE detail rotation sites.");
            return code;
        }

        private static void Remove(CodeInstruction instruction)
        {
            if (instruction.labels.Count != 0 || instruction.blocks.Count != 0)
                throw new NotSupportedException("An EVE detail axis crosses a control-flow boundary.");
            instruction.opcode = OpCodes.Nop;
            instruction.operand = null;
        }
    }
}
