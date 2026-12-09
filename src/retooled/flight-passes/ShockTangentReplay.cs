using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using Koe.Retooled;

internal static class ShockTangentReplay
{
    private static double sink;

    private static void Main(string[] args)
    {
        var recorded = new List<double>();
        for (int i = 2; i < args.Length; i++)
            ReadCapture(args[i], recorded);
        if (recorded.Count == 0)
            throw new InvalidDataException("No recorded angles");

        double[] coneAngles = new double[345 * 500];
        double[] stockResults = new double[coneAngles.Length];
        ReadCones(coneAngles, stockResults);
        VerifyInstallation(args[0], coneAngles, stockResults);

        var limits = new[] { 0.0, BitConverter.Int64BitsToDouble(long.MinValue), double.Epsilon, -double.Epsilon,
            Math.PI / 2, -Math.PI / 2, double.MaxValue, double.NaN, double.PositiveInfinity, double.NegativeInfinity };
        foreach (double angle in limits)
            Check(angle, Bits(Math.Tan(angle)));

        var distinct = new double[coneAngles.Length];
        for (int i = 0; i < distinct.Length; i++)
            distinct[i] = 0.1 + (1.4 / distinct.Length) * i;
        foreach (double angle in distinct)
            Check(angle, Bits(Math.Tan(angle)));

        using (var report = File.CreateText(args[1]))
        {
            report.WriteLine("dataset\tpair\tstock_ns\tcandidate_ns");
            Measure(report, "retail-recorded", recorded.ToArray());
            Measure(report, "rc41-cone-fixture", coneAngles);
            Measure(report, "distinct-angle-control", distinct);
        }
        Console.WriteLine("Exact parity across {0} recorded, {1} RC41 fixture and {2} control/edge angles ({3:R}).",
            recorded.Count, coneAngles.Length, distinct.Length + limits.Length, sink);
    }

    private static void ReadCapture(string path, List<double> angles)
    {
        using (var reader = new BinaryReader(File.OpenRead(path)))
        {
            if (reader.ReadInt32() != 0x31534853 || (reader.BaseStream.Length - 4) % 24 != 0)
                throw new InvalidDataException("Unexpected capture format: " + path);
            while (reader.BaseStream.Position < reader.BaseStream.Length)
            {
                double angle = reader.ReadDouble();
                long expected = reader.ReadInt64();
                if (reader.ReadInt64() != expected || Bits(Math.Tan(angle)) != expected)
                    throw new InvalidDataException("Captured tangent mismatch");
                Check(angle, expected);
                angles.Add(angle);
            }
        }
    }

    private static void Check(double angle, long expected)
    {
        if (Bits(ShockTangentCache.Tan(angle)) != expected || Bits(ShockTangentCache.Tan(angle)) != expected)
            throw new InvalidDataException("Tangent mismatch: " + angle);
    }

    private static long Bits(double value) { return BitConverter.DoubleToInt64Bits(value); }

    private static void VerifyInstallation(string path, double[] stockAngles, double[] stockResults)
    {
        var feature = Assembly.LoadFrom(path).GetType("Koe.Retooled.RetooledShockTangent", true);
        MethodInfo install = feature.GetMethod("Install");
        var cache = feature.Assembly.GetType("Koe.Retooled.ShockTangentCache", true);
        var used = cache.GetField("current", BindingFlags.NonPublic | BindingFlags.Static);
        string options = Path.GetTempFileName();
        try
        {
            Expect(install, options, "Enable flight-shock-tangent=true to test");
            File.WriteAllText(options, "flight-shock-tangent=true\n");
            Expect(install, options, "Installed");
            Expect(install, options, "Existing convection patch");
            var patchedAngles = new double[stockAngles.Length];
            var patchedResults = new double[stockResults.Length];
            ReadCones(patchedAngles, patchedResults);
            if (used.GetValue(null) == null)
                throw new InvalidOperationException("RC41 cone setup did not execute the installed cache");
            for (int i = 0; i < stockAngles.Length; i++)
            {
                if (Bits(stockAngles[i]) != Bits(patchedAngles[i]) || Bits(stockResults[i]) != Bits(patchedResults[i]))
                    throw new InvalidDataException("Patched RC41 cone changed at " + i);
                Check(stockAngles[i], Bits(stockResults[i]));
            }
        }
        finally { File.Delete(options); }
    }

    private static void Expect(MethodInfo install, string options, string expected)
    {
        object result = install.Invoke(null, new object[] { options });
        if (!Equals(result, expected))
            throw new InvalidOperationException("Unexpected install result: " + result);
    }

    private static void ReadCones(double[] angles, double[] results)
    {
        // Only the two multipliers are read by Setup. The regular constructor requires a Unity Part.
        var thermal = (PartThermalData)FormatterServices.GetUninitializedObject(typeof(PartThermalData));
        var part = new OcclusionData(thermal) { projectedRadius = 0.5, maximumDot = 1000 };
        for (int i = 0; i < angles.Length; i++)
        {
            int slot = i % 345;
            double mach = 1.1 + (i / 345) * 0.02;
            double root = Math.Sqrt(mach);
            part.invFineness = slot % 4 == 0 ? (slot % 11) * 0.025 : 1.25;
            thermal.convectionTempMultiplier = thermal.convectionCoeffMultiplier = 1.0;
            part.convCone.Setup(part, root, Math.Asin(1.0 / root), 0.7957 * (1.0 - 1.0 / (mach * root)));
            angles[i] = part.convCone.shockAngle;
            results[i] = part.convCone.shockTan;
        }
    }

    private static void Measure(StreamWriter report, string name, double[] angles)
    {
        Stock(angles);
        Candidate(angles);
        for (int pair = 0; pair < 50; pair++)
        {
            double stock, candidate;
            if ((pair & 1) == 0)
            {
                stock = Stock(angles);
                candidate = Candidate(angles);
            }
            else
            {
                candidate = Candidate(angles);
                stock = Stock(angles);
            }
            report.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0}\t{1}\t{2:R}\t{3:R}",
                name, pair, stock, candidate));
        }
    }

    private static double Stock(double[] angles)
    {
        double sum = 0;
        long start = Stopwatch.GetTimestamp();
        foreach (double angle in angles)
            sum += Math.Tan(angle);
        sink = sum;
        return (Stopwatch.GetTimestamp() - start) * (1e9 / Stopwatch.Frequency) / angles.Length;
    }

    private static double Candidate(double[] angles)
    {
        double sum = 0;
        long start = Stopwatch.GetTimestamp();
        foreach (double angle in angles)
            sum += ShockTangentCache.Tan(angle);
        sink = sum;
        return (Stopwatch.GetTimestamp() - start) * (1e9 / Stopwatch.Frequency) / angles.Length;
    }
}
