using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Reflection.Emit;
using Firefly;
using HarmonyLib;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace FireflyIdleFix
{
    internal static class FireflyBoundsMeshes
    {
        internal static void Bind()
        {
            var candidate = AccessTools.Method(typeof(AtmoFxModule), "CalculateVesselBounds",
                new[] { typeof(AtmoFxVessel), typeof(Vessel), typeof(bool) });
            if (candidate == null) return;
            bool measure = Environment.GetEnvironmentVariable("KOE_MEASURE_FIREFLY_BOUNDS") == "1";
            bool enabled = Environment.GetEnvironmentVariable("KOE_FIREFLY_SHARED_MESH_DISABLE") != "1";
            if (!measure && !enabled) return;
            const string owner = "koe.firefly.bounds-mesh";
            var harmony = new Harmony(owner);
            try
            {
                harmony.Patch(candidate,
                    prefix: measure ? new HarmonyMethod(typeof(FireflyBoundsMeshes), "Begin") : null,
                    postfix: measure ? new HarmonyMethod(typeof(FireflyBoundsMeshes), "Report") : null,
                    transpiler: enabled ? new HarmonyMethod(typeof(FireflyBoundsMeshes), "UseSharedMesh") : null);
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(owner);
                Debug.LogWarning("[KOE Firefly] Original bounds mesh access retained. " + error.Message);
            }
        }

        private static IEnumerable<CodeInstruction> UseSharedMesh(IEnumerable<CodeInstruction> body)
        {
            var instructions = body.ToList();
            var instanced = AccessTools.PropertyGetter(typeof(MeshFilter), "mesh");
            var shared = AccessTools.PropertyGetter(typeof(MeshFilter), "sharedMesh");
            var bounds = AccessTools.PropertyGetter(typeof(Mesh), "bounds");
            var equality = AccessTools.Method(typeof(UnityEngine.Object), "op_Equality",
                new[] { typeof(UnityEngine.Object), typeof(UnityEngine.Object) });
            int checks = 0, reads = 0;
            for (int i = 0; i < instructions.Count; i++)
            {
                if (!instructions[i].Calls(instanced)) continue;
                if (i + 1 < instructions.Count && instructions[i + 1].Calls(bounds))
                    reads++;
                else if (i + 2 < instructions.Count && instructions[i + 1].opcode == OpCodes.Ldnull &&
                    instructions[i + 2].Calls(equality))
                    checks++;
                else throw new NotSupportedException("A mesh clone has consumers beyond presence and bounds.");
                instructions[i].operand = shared;
            }
            if (checks != 1 || reads != 1)
                throw new NotSupportedException("Firefly no longer uses the reviewed pair of bounds reads.");
            return instructions;
        }

        private static void Begin(out long __state)
        {
            __state = Stopwatch.GetTimestamp();
        }

        private static void Report(AtmoFxVessel __0, bool __result, long __state)
        {
            double milliseconds = (Stopwatch.GetTimestamp() - __state) * 1000d / Stopwatch.Frequency;
            Debug.Log("[KOE Firefly] Bounds success=" + __result + " ms=" +
                milliseconds.ToString("F3", CultureInfo.InvariantCulture) + " min=" + Exact(__0.vesselMinCorner) +
                " max=" + Exact(__0.vesselMaxCorner) + " radius=" +
                __0.vesselBoundRadius.ToString("R", CultureInfo.InvariantCulture));
        }

        private static string Exact(Vector3 value)
        {
            return string.Join(",", new[] { value.x, value.y, value.z }.Select(
                coordinate => coordinate.ToString("R", CultureInfo.InvariantCulture)).ToArray());
        }
    }
}
