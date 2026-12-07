using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Soe.Menu
{
    internal static class CloudDensityCurveLength
    {
        private const string Owner = "StockOverEngineering.Eve.DensityCurveLength";
#if !SOE_CLOUD_RELEASE
        private static bool verify;
        private static int comparisons, mismatches;
#endif

        internal static void TryInstall(Assembly atmosphere)
        {
            var volume = atmosphere.GetType("Atmosphere.CloudsRaymarchedVolume", false);
            var target = volume == null ? null : AccessTools.DeclaredMethod(volume, "EvaluateDensityValue",
                new[] { typeof(int), typeof(float), typeof(float), typeof(float) });
            if (target == null || Harmony.GetPatchInfo(target) != null) return;
            var harmony = new Harmony(Owner);
            try
            {
#if !SOE_CLOUD_RELEASE
                verify = Environment.GetEnvironmentVariable("SOE_EVE_DENSITY_COUNT_VERIFY") == "1";
#endif
                harmony.Patch(target, transpiler: new HarmonyMethod(typeof(CloudDensityCurveLength), "Rewrite"));
                Debug.Log("[SOE EVE Curve Bake] Reads the density curve key count without an array copy.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                Debug.LogWarning("[SOE EVE Curve Bake] Density curve key count uses the original path: " + error.Message);
            }
        }

        internal static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> input)
        {
            var code = input.Select(item => new CodeInstruction(item)).ToList();
            var keys = typeof(AnimationCurve).GetProperty("keys").GetGetMethod();
            var length = typeof(AnimationCurve).GetProperty("length").GetGetMethod();
            int site = Enumerable.Range(0, code.Count).Single(index => code[index].Calls(keys));
            if (site + 2 >= code.Count || code[site + 1].opcode != OpCodes.Ldlen ||
                (code[site + 2].opcode != OpCodes.Brtrue_S && code[site + 2].opcode != OpCodes.Brtrue) ||
                code[site].blocks.Count != 0 || code[site + 1].blocks.Count != 0 || code[site + 1].labels.Count != 0)
                throw new NotSupportedException("EVE no longer reads only whether the density curve is empty.");
#if !SOE_CLOUD_RELEASE
            if (verify)
            {
                code[site].opcode = OpCodes.Call;
                code[site].operand = AccessTools.DeclaredMethod(typeof(CloudDensityCurveLength), "ReadAndCompare");
            }
            else
#endif
                code[site].operand = length;
            code[site + 1].opcode = OpCodes.Nop;
            code[site + 1].operand = null;
            return code;
        }

#if !SOE_CLOUD_RELEASE
        private static int ReadAndCompare(AnimationCurve curve)
        {
            int count = curve.length;
            int sample = System.Threading.Interlocked.Increment(ref comparisons);
            if ((sample & 255) == 1)
            {
                int stock = curve.keys.Length;
                if (stock != count)
                {
                    System.Threading.Interlocked.Increment(ref mismatches);
                    return stock;
                }
            }
            return count;
        }

        internal static void Report()
        {
            if (verify)
                Debug.Log("[SOE EVE Curve Bake] Density key count checks=" +
                    ((comparisons + 255) / 256) + ", mismatches=" + mismatches);
        }
#endif
    }
}
