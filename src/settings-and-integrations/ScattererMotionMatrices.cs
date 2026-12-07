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
    public sealed class ScattererMotionMatrices : MonoBehaviour
    {
        private const string PatchId = "StockOverEngineering.Scatterer.MotionMatrix";
        internal static string UnavailableReason { get; private set; }

        private void Awake()
        {
            Harmony harmony = null;
            try
            {
                var taa = AccessTools.TypeByName("Scatterer.TemporalAntiAliasing");
                if (taa == null)
                {
                    UnavailableReason = "Requires Scatterer temporal anti-aliasing.";
                    return;
                }
                if (!StartupOptions.Enabled(StartupOptions.ScattererMotionMatrices)) return;
                var update = AccessTools.DeclaredMethod(taa, "UpdateVesselRendererMotionModes", Type.EmptyTypes);
                var compare = AccessTools.DeclaredMethod(taa, "HasModelMatrixChanged",
                    new[] { typeof(Matrix4x4), typeof(Matrix4x4) });
                if (update == null ||
                    !MethodContract.Matches(compare, "A73349575F9DB746355D38A7244F5671653BE07C8817A8FCB7C03C5509425CA2") ||
                    Harmony.GetPatchInfo(update) != null ||
                    Harmony.GetPatchInfo(compare) != null)
                    throw new NotSupportedException("A different Scatterer vessel-motion path is active.");
                harmony = new Harmony(PatchId);
                harmony.Patch(update, transpiler: new HarmonyMethod(typeof(ScattererMotionMatrices), "ReplaceComparison"));
                Debug.Log("[SOE Scatterer Motion] Uses direct matrix field comparisons.");
            }
            catch (Exception error)
            {
                if (harmony != null) harmony.UnpatchAll(PatchId);
                UnavailableReason = error.Message;
                Debug.LogWarning("[SOE Scatterer Motion] " + error.Message);
            }
            finally
            {
                StartupOptions.Disarm(this);
            }
        }

        private static unsafe IEnumerable<CodeInstruction> ReplaceComparison(IEnumerable<CodeInstruction> instructions,
                                                                      MethodBase original)
        {
            var compare = AccessTools.DeclaredMethod(original.DeclaringType, "HasModelMatrixChanged",
                new[] { typeof(Matrix4x4), typeof(Matrix4x4) });
            var code = instructions.Select(instruction => new CodeInstruction(instruction)).ToList();
            var site = code.Single(instruction => instruction.Calls(compare));
            string kernel = "TranslationFirst";
            if (IntPtr.Size == 8 && sizeof(Matrix4x4) == 64)
            {
                kernel = "TranslationAndBits";
                int index = code.IndexOf(site);
                if (index >= 3 && code[index - 3].opcode == OpCodes.Ldloc_S &&
                    code[index - 3].operand is LocalBuilder && ((LocalBuilder)code[index - 3].operand).LocalType == typeof(Matrix4x4) &&
                    code[index - 1].opcode == OpCodes.Ldfld && code[index - 1].operand is FieldInfo &&
                    ((FieldInfo)code[index - 1].operand).FieldType == typeof(Matrix4x4) &&
                    !((FieldInfo)code[index - 1].operand).DeclaringType.IsValueType &&
                    !((FieldInfo)code[index - 1].operand).IsInitOnly &&
                    code.Skip(index - 2).Take(3).All(step => step.labels.Count == 0 && step.blocks.Count == 0))
                {
                    code[index - 3].opcode = OpCodes.Ldloca_S;
                    code[index - 1].opcode = OpCodes.Ldflda;
                    kernel = "TranslationAndBitsByReference";
                }
            }
            site.operand = AccessTools.DeclaredMethod(typeof(ScattererMotionKernel), kernel);
            return code;
        }
    }
}
