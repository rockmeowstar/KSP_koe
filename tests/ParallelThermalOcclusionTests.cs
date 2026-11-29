using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using HarmonyLib;
using KoeParallelThermalOcclusion;
using UnityEngine;

static class ParallelThermalOcclusionTests
{
    static int checks;

    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (sender, request) =>
        {
            string name = new AssemblyName(request.Name).Name + ".dll";
            foreach (string directory in new[] { "KSP_x64_Data/Managed", "GameData/000_Harmony" })
            {
                string path = Path.Combine(args[0], directory, name);
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            return null;
        };
        Run();
    }

    static void Check(bool value, string message)
    {
        checks++;
        if (!value) throw new InvalidOperationException(message);
    }

    static void Run()
    {
        Check(OverlapBatch.WorkerLimit(4) == 1 && OverlapBatch.WorkerLimit(7) == 1, "Low core counts use stock");
        Check(OverlapBatch.WorkerLimit(8) == 6 && OverlapBatch.WorkerLimit(24) == 8, "Eight-core and larger systems have capped concurrency");
        foreach (string name in new[] { "UpdateOcclusionSolar", "UpdateOcclusionBody" })
        {
            var target = AccessTools.DeclaredMethod(typeof(FlightIntegrator), name);
            var stock = PatchProcessor.GetOriginalInstructions(target);
            var patched = Bootstrap.Rewrite(stock, target);
            Check(patched.Count == stock.Count + 10, "One conditional reduction path was inserted");
            Check(patched.Count(i => i.Calls(AccessTools.DeclaredMethod(typeof(Bootstrap), "TryRun"))) == 1, "Reduction call missing");
            Check(patched.Count(i => i.Calls(AccessTools.DeclaredMethod(typeof(OcclusionData), "GetCylinderOcclusion"))) == 1,
                "Stock loop must remain available");
            var branchLabels = new HashSet<Label>(patched.SelectMany(instruction => instruction.labels));
            Check(patched.All(instruction => !(instruction.operand is Label) || branchLabels.Contains((Label)instruction.operand)),
                "A branch target was lost");
            bool rejected = false;
            try { Bootstrap.Rewrite(new CodeInstruction[0], target); }
            catch (NotSupportedException) { rejected = true; }
            Check(rejected, "Unrecognized occlusion layout accepted");
        }

        var rectangle = (OverlapBatch.Rectangle)Delegate.CreateDelegate(typeof(OverlapBatch.Rectangle),
            AccessTools.DeclaredMethod(typeof(OcclusionData), "RectRectIntersection"));
        var batch = new OverlapBatch(6, rectangle);
        foreach (bool solar in new[] { true, false })
        {
            CheckReduction(64, solar, 0, batch, false);
            CheckReduction(640, solar, 1, batch, false);
            CheckReduction(640, solar, 0, batch, true);
            CheckReduction(1400, solar, 2, batch, true);
        }
        Console.WriteLine("Parallel thermal occlusion: " + checks + " checks passed against stock KSP geometry and IL.");
    }

    static T New<T>() { return (T)FormatterServices.GetUninitializedObject(typeof(T)); }

    static List<OcclusionData> Create(int size, int layout)
    {
        var random = new System.Random(947);
        var parts = new List<OcclusionData>(size);
        for (int i = 0; i < size; i++)
        {
            float x = layout == 1 ? 0f : i * 3.4f;
            float y = (float)random.NextDouble() * 2;
            float radius = layout == 1 ? 10f : (float)random.NextDouble() * 1.6f;
            if (layout == 2 && i % 9 == 0) x = (i + 1) * 3.4f;
            var data = New<OcclusionData>();
            data.ptd = New<PartThermalData>();
            data.sunCyl = New<OcclusionCylinder>();
            data.bodyCyl = New<OcclusionCylinder>();
            data.center = new Vector2(x, y);
            data.extents = new Vector2(radius, radius);
            data.minExtents = new Vector2(x - radius, y - radius);
            data.maxExtents = new Vector2(x + radius, y + radius);
            parts.Add(data);
        }
        return parts;
    }

    static void CheckReduction(int size, bool solar, int layout, OverlapBatch batch, bool expectWorkers)
    {
        var stock = Create(size, layout);
        var parallel = Create(size, layout);
        var stockCylinders = new OcclusionCylinder[size];
        var parallelCylinders = new OcclusionCylinder[size];
        stockCylinders[0] = SetUpFirst(stock, solar);
        parallelCylinders[0] = SetUpFirst(parallel, solar);
        int stockCount = 1, parallelCount = 1;
        for (int row = size - 2; row >= 0; row--)
        {
            var part = stock[row];
            double multiplier = 1;
            for (int column = 0; column < stockCount; column++)
            {
                multiplier -= part.GetCylinderOcclusion(stockCylinders[column]);
                if (multiplier <= 0.001) { multiplier = 0; break; }
            }
            if (solar) part.ptd.sunAreaMultiplier = multiplier;
            else part.ptd.bodyAreaMultiplier = multiplier;
            if (multiplier > 0)
            {
                var cylinder = solar ? part.sunCyl : part.bodyCyl;
                cylinder.Setup(part);
                stockCylinders[stockCount++] = cylinder;
            }
        }

        long before = batch.CompletedBatches;
        Bootstrap.Reduce(parallel, size - 1, parallelCylinders, ref parallelCount, solar, batch);
        Check((batch.CompletedBatches > before) == expectWorkers, "Incorrect worker activation for layout " + layout);
        Check(parallelCount == stockCount, "Occluder count changed");
        for (int i = 0; i < size; i++)
        {
            var expected = stock[i].ptd;
            var actual = parallel[i].ptd;
            Check(BitConverter.DoubleToInt64Bits(expected.sunAreaMultiplier) == BitConverter.DoubleToInt64Bits(actual.sunAreaMultiplier),
                "Sun exposure changed at " + i);
            Check(BitConverter.DoubleToInt64Bits(expected.bodyAreaMultiplier) == BitConverter.DoubleToInt64Bits(actual.bodyAreaMultiplier),
                "Body exposure changed at " + i);
        }
        for (int i = 0; i < stockCount; i++)
            Check(stock.IndexOf(stockCylinders[i].part) == parallel.IndexOf(parallelCylinders[i].part), "Occluder order changed");
    }

    static OcclusionCylinder SetUpFirst(List<OcclusionData> parts, bool solar)
    {
        var target = parts[parts.Count - 1];
        var cylinder = solar ? target.sunCyl : target.bodyCyl;
        cylinder.Setup(target);
        return cylinder;
    }
}
