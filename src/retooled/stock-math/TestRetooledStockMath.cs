using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Serialization;
using HarmonyLib;
using UnityEngine;

internal static class TestRetooledStockMath
{
    private static int Main(string[] arguments)
    {
        if (arguments.Length != 1)
            return 2;
        string managed = arguments[0];
        AppDomain.CurrentDomain.AssemblyResolve += (sender, request) =>
        {
            string path = Path.Combine(managed, new AssemblyName(request.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        CheckBuoyancy();
        CheckResourceMass();
        return 0;
    }

    private static void CheckBuoyancy()
    {
        var target = AccessTools.DeclaredMethod(typeof(PartBuoyancy), "FixedUpdate");
        var feature = typeof(BuoyancyPoseFeature);
        var position = AccessTools.DeclaredPropertyGetter(typeof(Transform), "position");
        var rotation = AccessTools.DeclaredPropertyGetter(typeof(Transform), "rotation");
        var pose = AccessTools.DeclaredMethod(typeof(Transform), "GetPositionAndRotation",
            new[] { typeof(Vector3).MakeByRefType(), typeof(Quaternion).MakeByRefType() });
        var buoyancy = AccessTools.DeclaredField(typeof(PartBuoyancy), "centerOfBuoyancy");
        var displacement = AccessTools.DeclaredField(typeof(PartBuoyancy), "centerOfDisplacement");
        ILGenerator generator;
        var stock = PatchProcessor.GetOriginalInstructions(target, out generator);
        var enabled = AccessTools.DeclaredField(feature, "enabled");
        var capture = AccessTools.DeclaredField(feature, "capture");
        using (var writer = new BinaryWriter(new MemoryStream()))
        {
            for (int mode = 0; mode < 3; mode++)
            {
                enabled.SetValue(null, mode != 0);
                capture.SetValue(null, mode == 2 ? writer : null);
                var candidate = Rewrite(feature, PatchProcessor.GetOriginalInstructions(target, out generator), generator);
                int replaced = mode == 1 ? 2 : 0;
                Require(candidate.Count(x => x.Calls(position)) == stock.Count(x => x.Calls(position)) - replaced &&
                    candidate.Count(x => x.Calls(rotation)) == stock.Count(x => x.Calls(rotation)) - replaced &&
                    candidate.Count(x => x.Calls(pose)) == (mode == 1 ? 1 : 0) &&
                    candidate.Count(x => x.StoresField(buoyancy)) == 1 &&
                    candidate.Count(x => x.StoresField(displacement)) == 1, "Unexpected buoyancy rewrite");
            }
        }
        enabled.SetValue(null, false);
        capture.SetValue(null, null);
        var changed = PatchProcessor.GetOriginalInstructions(target, out generator);
        int center = changed.FindIndex(x => x.StoresField(buoyancy));
        changed[center - 11].opcode = OpCodes.Nop;
        AssertRejected(feature, changed, generator);
        Require(BuoyancyPoseFeature.Install() == "Installed", "Buoyancy preflight failed");
        Console.WriteLine("Buoyancy RC41 IL: stock, candidate and capture passed; changed IL rejected");
    }

    private static void CheckResourceMass()
    {
        Environment.SetEnvironmentVariable("KOE_RESOURCE_MASS_REPLAY", "1");
        var target = AccessTools.DeclaredMethod(typeof(Part), "GetResourceMass", new[] { typeof(double).MakeByRefType() });
        var feature = typeof(ResourceMassFeature);
        ILGenerator generator;
        var stock = PatchProcessor.GetOriginalInstructions(target, out generator);
        var item = AccessTools.DeclaredMethod(typeof(PartResourceList), "get_Item", new[] { typeof(int) });
        var listItem = typeof(List<PartResource>).GetProperty("Item").GetGetMethod();
        var candidate = Rewrite(feature, PatchProcessor.GetOriginalInstructions(target, out generator), generator);
        Require(stock.Count(x => x.Calls(item)) == 1 && candidate.Count(x => x.Calls(item)) == 0 &&
            candidate.Count(x => x.Calls(listItem)) == 1, "Unexpected resource-mass rewrite");
        stock[stock.FindIndex(x => x.Calls(item)) - 1].opcode = OpCodes.Ldloc_0;
        AssertRejected(feature, stock, generator);
        Require(ResourceMassFeature.Install() == "Installed", "Resource mass preflight failed");

        var inputs = new[]
        {
            CreatePart(),
            CreatePart(7.5),
            CreatePart(1e15, 3.25, -1e15, 2.5, 1e-6),
            CreatePart(0.0, -0.0, double.Epsilon),
            CreatePart(1e28, -1e16, 3e-14, -42.0),
            CreatePart(double.NaN, double.PositiveInfinity, double.NegativeInfinity)
        };
        var expected = inputs.Select(part => ReadMass(target, part)).ToArray();
        ResourceMassFeature.SetEnabled(true);
        for (int i = 0; i < inputs.Length; i++)
            Require(ReadMass(target, inputs[i]).SequenceEqual(expected[i]), "Resource mass or heat bits changed");
        ResourceMassFeature.SetEnabled(false);
        for (int i = 0; i < inputs.Length; i++)
            Require(ReadMass(target, inputs[i]).SequenceEqual(expected[i]), "Resource rollback changed mass or heat");
        Console.WriteLine("Resource mass RC41: changed IL rejected, {0} cases passed bitwise and after rollback", inputs.Length);
    }

    private static Part CreatePart(params double[] amounts)
    {
        var part = (Part)FormatterServices.GetUninitializedObject(typeof(Part));
        var resources = new PartResourceList(part);
        var density = AccessTools.DeclaredField(typeof(PartResourceDefinition), "_density");
        var capacity = AccessTools.DeclaredField(typeof(PartResourceDefinition), "_specificHeatCapacity");
        for (int i = 0; i < amounts.Length; i++)
        {
            var definition = new PartResourceDefinition();
            density.SetValue(definition, i % 3 == 0 ? 0.001f : -0.024f);
            capacity.SetValue(definition, 0.9f + 0.01f * i);
            resources.dict.Add(i * 11, new PartResource(part) { info = definition, amount = amounts[i] });
        }
        AccessTools.DeclaredField(typeof(Part), "_resources").SetValue(part, resources);
        return part;
    }

    private static byte[] ReadMass(MethodInfo method, Part part)
    {
        object[] arguments = { 0d };
        float mass = (float)method.Invoke(part, arguments);
        return BitConverter.GetBytes(mass).Concat(BitConverter.GetBytes((double)arguments[0])).ToArray();
    }

    private static List<CodeInstruction> Rewrite(Type feature, List<CodeInstruction> body, ILGenerator generator)
    {
        var rewrite = AccessTools.DeclaredMethod(feature, "Rewrite");
        return ((IEnumerable<CodeInstruction>)rewrite.Invoke(null, new object[] { body, generator })).ToList();
    }

    private static void AssertRejected(Type feature, List<CodeInstruction> body, ILGenerator generator)
    {
        try { Rewrite(feature, body, generator); }
        catch (TargetInvocationException error)
        {
            if (error.InnerException is InvalidOperationException)
                return;
            throw;
        }
        throw new InvalidOperationException("Changed RC41 method was accepted");
    }

    private static void Require(bool accepted, string message)
    {
        if (!accepted) throw new InvalidOperationException(message);
    }
}
