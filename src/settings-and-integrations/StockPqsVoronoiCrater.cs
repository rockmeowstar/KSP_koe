using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using LibNoise;
using UnityEngine;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class StockPqsVoronoiCrater : MonoBehaviour
    {
        private const string Owner = "StockOverEngineering.Stock.PqsVoronoiCrater";
        private static readonly Type[] Coordinates = { typeof(double), typeof(double), typeof(double) };
        private static readonly Type[] CellAndSeed = { typeof(int), typeof(int), typeof(int), typeof(int) };
        private static readonly Type[] Cell = { typeof(int), typeof(int), typeof(int) };

        private void Awake()
        {
            var harmony = new Harmony(Owner);
            try
            {
                if (!StartupOptions.Enabled("terrain")) return;
                var target = AccessTools.DeclaredMethod(typeof(PQSMod_VoronoiCraters), "OnVertexBuildHeight",
                    new[] { typeof(PQS.VertexBuildData) });
                var source = AccessTools.DeclaredMethod(typeof(Voronoi), "GetValue", Coordinates);
                var hash = AccessTools.DeclaredMethod(typeof(ValueNoiseBasis), "IntValueNoise", CellAndSeed);
                var withSeed = AccessTools.DeclaredMethod(typeof(ValueNoiseBasis), "ValueNoise", CellAndSeed);
                var withoutSeed = AccessTools.DeclaredMethod(typeof(ValueNoiseBasis), "ValueNoise", Cell);
                if (new[] { target, source, hash, withSeed, withoutSeed }.Any(
                        method => method == null || Harmony.GetPatchInfo(method) != null))
                    throw new NotSupportedException("The stock crater noise source is unavailable or already patched.");
                var body = PatchProcessor.GetOriginalInstructions(source);
                if (body.Count(code => code.Calls(withSeed)) != 3 || body.Count(code => code.Calls(withoutSeed)) != 1 ||
                    !HashMatches(hash) || !SampleMatches())
                    throw new NotSupportedException("The stock Voronoi noise implementation has changed.");
                harmony.Patch(target, transpiler: new HarmonyMethod(typeof(StockPqsVoronoiCrater), "UseOrderedSearch"));
                Debug.Log("[SOE PQS Voronoi] Stock crater height uses ordered, bounded cell search.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                Debug.LogWarning("[SOE PQS Voronoi] " + error.Message);
            }
            finally { StartupOptions.Disarm(this); }
        }

        private static bool HashMatches(MethodInfo target)
        {
            var body = PatchProcessor.GetOriginalInstructions(target);
            var constants = new HashSet<int>(body.Where(code => code.opcode == OpCodes.Ldc_I4)
                .Select(code => (int)code.operand));
            return new[] { 1619, 31337, 6971, 1013, 60493, 19990303, 1376312589, int.MaxValue }
                .All(constants.Contains);
        }

        private static bool SampleMatches()
        {
            double[] inputs = { -1.0, -0.8, -0.25, 0.0, 0.125, 0.5, 0.87, 1.0 };
            foreach (int seed in new[] { 0, -71231, int.MaxValue })
                foreach (bool distance in new[] { true, false })
                {
                    var source = new Voronoi(47, 0.125, seed, distance);
                    for (int i = 0; i < inputs.Length; ++i)
                    {
                        double x = inputs[i], y = inputs[(i + 3) % inputs.Length], z = inputs[(i + 5) % inputs.Length];
                        if (BitConverter.DoubleToInt64Bits(source.GetValue(x, y, z)) !=
                            BitConverter.DoubleToInt64Bits(PqsVoronoiOrdered.Evaluate(source, x, y, z))) return false;
                    }
                }
            return true;
        }

        private static IEnumerable<CodeInstruction> UseOrderedSearch(IEnumerable<CodeInstruction> source)
        {
            var original = AccessTools.DeclaredMethod(typeof(Voronoi), "GetValue", Coordinates);
            var search = AccessTools.DeclaredMethod(typeof(PqsVoronoiOrdered), "Evaluate");
            var code = source.Select(item => new CodeInstruction(item)).ToList();
            var call = code.Single(instruction => instruction.Calls(original));
            if (call.blocks.Count != 0 || call.opcode != OpCodes.Callvirt && call.opcode != OpCodes.Call)
                throw new NotSupportedException("The stock crater noise call site has changed.");
            call.opcode = OpCodes.Call;
            call.operand = search;
            return code;
        }
    }
}
