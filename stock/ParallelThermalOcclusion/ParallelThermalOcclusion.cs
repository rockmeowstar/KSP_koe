using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace KoeParallelThermalOcclusion
{
    public sealed class Bootstrap : MonoBehaviour
    {
        const string Id = "KerbalOverEngineering.Stock.ParallelThermalOcclusion";
        static readonly Guid Supported = new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba");
        static readonly MethodInfo rectangle = AccessTools.DeclaredMethod(typeof(OcclusionData), "RectRectIntersection");
        static readonly MethodInfo overlap = AccessTools.DeclaredMethod(typeof(OcclusionData), "GetCylinderOcclusion");
        static readonly MethodInfo setup = AccessTools.DeclaredMethod(typeof(OcclusionCylinder), "Setup");
        static readonly MethodInfo run = AccessTools.DeclaredMethod(typeof(Bootstrap), "TryRun");
        static readonly int workers = OverlapBatch.WorkerLimit(Environment.ProcessorCount);
        static OverlapBatch.Rectangle intersect;
        static bool workerFailed;
        static bool loggedFirstBatch;
        [ThreadStatic] static OverlapBatch scratch;

        public void Awake()
        {
            if (workers > 1) GameEvents.onLevelWasLoadedGUIReady.Add(Install);
            else Destroy(gameObject);
        }

        void Install(GameScenes scene)
        {
            if (scene != GameScenes.FLIGHT) return;
            GameEvents.onLevelWasLoadedGUIReady.Remove(Install);
            var harmony = new Harmony(Id);
            try
            {
                if (typeof(FlightIntegrator).Module.ModuleVersionId != Supported || rectangle == null
                    || overlap == null || setup == null || IsPatched(rectangle) || IsPatched(overlap) || IsPatched(setup))
                    throw new NotSupportedException("Stock thermal occlusion is unavailable or patched by another mod");

                intersect = (OverlapBatch.Rectangle)Delegate.CreateDelegate(typeof(OverlapBatch.Rectangle), rectangle);
                int count = 0;
                foreach (string name in new[] { "UpdateOcclusionSolar", "UpdateOcclusionBody" })
                {
                    var method = AccessTools.DeclaredMethod(typeof(FlightIntegrator), name);
                    if (method == null || IsPatched(method)) continue;
                    Rewrite(PatchProcessor.GetOriginalInstructions(method), method);
                    harmony.Patch(method, transpiler: new HarmonyMethod(typeof(Bootstrap), "Rewrite"));
                    count++;
                }

                Debug.Log(count == 0
                    ? "[KOE ParallelThermalOcclusion] Another mod owns the stock occlusion passes."
                    : "[KOE ParallelThermalOcclusion] Ready for large vessels, up to " + workers + " concurrent tasks.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Id);
                Debug.LogWarning("[KOE ParallelThermalOcclusion] Stock occlusion retained: " + error.Message);
            }
            Destroy(gameObject);
        }

        static bool IsPatched(MethodBase method)
        {
            var patches = Harmony.GetPatchInfo(method);
            return patches != null && patches.Owners.Count != 0;
        }

        internal static List<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> input, MethodBase __originalMethod)
        {
            var il = input.Select(instruction => new CodeInstruction(instruction)).ToList();
            bool solar = __originalMethod.Name == "UpdateOcclusionSolar";
            string suffix = solar ? "Sun" : "Body";
            var targets = AccessTools.DeclaredField(typeof(FlightIntegrator), "occlusion" + suffix);
            var cylinders = AccessTools.DeclaredField(typeof(FlightIntegrator), "occluders" + suffix);
            var count = AccessTools.DeclaredField(typeof(FlightIntegrator), "occluders" + suffix + "Count");
            if (targets == null || cylinders == null || count == null)
                throw new NotSupportedException("Stock occlusion fields are unavailable");
            int insert = il.FindIndex(instruction => instruction.StoresField(count));
            if (insert < 3 || insert + 4 >= il.Count
                || il[insert - 1].opcode != OpCodes.Ldc_I4_1 || il[insert - 2].opcode != OpCodes.Ldarg_0
                || il[insert - 3].opcode != OpCodes.Stelem_Ref || !il[insert + 1].IsLdloc()
                || !il[insert + 2].IsStloc() || !(il[insert + 3].operand is Label)
                || il[insert + 3].opcode.FlowControl != FlowControl.Branch || il[insert + 3].labels.Count != 0
                || il.Count(instruction => instruction.Calls(overlap)) != 1
                || il.Count(instruction => instruction.opcode == OpCodes.Ret) != 1
                || il.Any(instruction => instruction.blocks.Count != 0))
                throw new NotSupportedException("Unexpected stock occlusion loop: " + __originalMethod.Name);

            // Keep stock projection, sorting and the first occluder. Skip only the remaining reduction on success.
            var stockLoop = (Label)il[insert + 3].operand;
            il.InsertRange(insert + 4, new[]
            {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, targets),
                new CodeInstruction(il[insert + 1].opcode, il[insert + 1].operand),
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, cylinders),
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldflda, count),
                new CodeInstruction(solar ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0),
                new CodeInstruction(OpCodes.Call, run),
                new CodeInstruction(OpCodes.Brfalse, stockLoop),
                new CodeInstruction(OpCodes.Ret)
            });
            il.RemoveAt(insert + 3);
            return il;
        }

        static bool TryRun(List<OcclusionData> targets, int last, OcclusionCylinder[] cylinders, ref int count, bool solar)
        {
            if (workerFailed || GameSettings.FI_LOG_TEMP_ERROR || targets == null || cylinders == null
                || last < 3 * OverlapBatch.MinColumns || last >= targets.Count || last >= cylinders.Length || count != 1)
                return false;

            if (scratch == null) scratch = new OverlapBatch(workers, intersect);
            Reduce(targets, last, cylinders, ref count, solar, scratch);
            if (!loggedFirstBatch && scratch.CompletedBatches != 0)
            {
                loggedFirstBatch = true;
                Debug.Log("[KOE ParallelThermalOcclusion] First worker batch completed for a vessel with " + (last + 1) + " thermal parts.");
            }
            return true;
        }

        internal static void Reduce(List<OcclusionData> targets, int last, OcclusionCylinder[] cylinders, ref int count,
            bool solar, OverlapBatch batch)
        {
            int previousChecks = 0;
            for (int start = last - 1; start >= 0;)
            {
                int columns = Math.Min(Math.Min(count, previousChecks), OverlapBatch.MaxColumns);
                int rows = Math.Min(OverlapBatch.Rows, start + 1);
                if (workerFailed || columns < OverlapBatch.MinColumns || rows < OverlapBatch.Rows)
                {
                    previousChecks = Apply(targets[start], cylinders, ref count, solar, null, 0, 0);
                    start--;
                    continue;
                }

                for (int row = 0; row < rows; row++)
                {
                    var target = targets[start - row];
                    batch.Targets[row] = new OverlapBatch.Bounds { Min = target.minExtents, Max = target.maxExtents };
                }
                for (int column = 0; column < columns; column++)
                {
                    var cylinder = cylinders[column];
                    batch.Cylinders[column] = new OverlapBatch.Cylinder { Offset = cylinder.offset, Extents = cylinder.extents };
                }

                double[] results = batch.Results;
                try { batch.Compute(rows, columns); }
                catch (AggregateException error)
                {
                    workerFailed = true;
                    results = null;
                    Debug.LogWarning("[KOE ParallelThermalOcclusion] Worker batch disabled: " + error.GetBaseException().Message);
                }

                int checks = 0;
                for (int row = 0; row < rows; row++)
                    checks += Apply(targets[start - row], cylinders, ref count, solar, results, row * OverlapBatch.MaxColumns, columns);
                previousChecks = checks / rows;
                start -= rows;
            }
        }

        static int Apply(OcclusionData target, OcclusionCylinder[] cylinders, ref int count, bool solar,
            double[] results, int offset, int columns)
        {
            double multiplier = 1;
            int column = 0;
            while (column < count)
            {
                double value = results != null && column < columns
                    ? results[offset + column] : target.GetCylinderOcclusion(cylinders[column]);
                column++;
                multiplier -= value;
                if (multiplier <= 0.001)
                {
                    multiplier = 0;
                    break;
                }
            }

            if (solar) target.ptd.sunAreaMultiplier = multiplier;
            else target.ptd.bodyAreaMultiplier = multiplier;
            if (multiplier > 0)
            {
                var cylinder = solar ? target.sunCyl : target.bodyCyl;
                cylinder.Setup(target);
                cylinders[count++] = cylinder;
            }
            return column;
        }
    }
}
