using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class BindStockTextureAdmission
{
    static void Main(string[] args)
    {
        if (args.Length != 3)
            throw new ArgumentException("Expected original bootstrap, policy assembly and output paths");
        var source = AssemblyDefinition.ReadAssembly(args[0]);
        var policy = AssemblyDefinition.ReadAssembly(args[1]).MainModule.GetType("KoeStockTextureCatalogAdmission");
        var module = source.MainModule;
        var type = module.GetType("StockTextureCacheBootstrap");
        var awake = type.Methods.Single(method => method.Name == "Awake" && method.HasBody);
        var blacklist = type.Methods.Single(method => method.Name == "FindBlacklistedMod" && method.HasBody);
        var call = awake.Body.Instructions.Single(instruction => IsCall(instruction, type.FullName, blacklist.Name));
        if (blacklist.ReturnType.FullName != "System.String" || call.Next.OpCode.Code != Code.Stloc_S)
            throw new InvalidOperationException("Unexpected old directory blacklist contract");

        blacklist.Body.ExceptionHandlers.Clear();
        blacklist.Body.Variables.Clear();
        blacklist.Body.Instructions.Clear();
        var reject = blacklist.Body.GetILProcessor();
        reject.Append(reject.Create(OpCodes.Ldnull));
        reject.Append(reject.Create(OpCodes.Ret));

        var textureGate = awake.Body.Instructions.Single(instruction =>
            instruction.OpCode == OpCodes.Ldstr && (string)instruction.Operand == "texture-route");
        if (!IsCall(textureGate.Next, "Soe.Menu.StartupOptions", "Enabled"))
            throw new InvalidOperationException("Unexpected stock cache option gate");
        // Stock loading is the same setting whether KSPCF is present or absent.
        textureGate.Operand = "loading";

        var catalogPath = module.Import(policy.Methods.Single(method => method.Name == "CatalogPath"));
        var cleanup = module.Import(policy.Methods.Single(method => method.Name == "Cleanup"));
        Replace(awake, "stock-render-texture-catalog.tsv", 1, catalogPath);
        Replace(awake, "stock-worker-texture-catalog.tsv", 2, catalogPath);
        var il = awake.Body.GetILProcessor();
        foreach (var instruction in awake.Body.Instructions.Where(value => value.OpCode == OpCodes.Ret).ToArray())
        {
            // Preserve branch destinations by converting each existing ret in place.
            instruction.OpCode = OpCodes.Call;
            instruction.Operand = cleanup;
            il.InsertAfter(instruction, il.Create(OpCodes.Ret));
        }
        source.Write(args[2]);
    }

    static bool IsCall(Instruction instruction, string type, string method)
    {
        var reference = instruction == null ? null : instruction.Operand as MethodReference;
        return reference != null && instruction.OpCode == OpCodes.Call &&
            reference.DeclaringType.FullName == type && reference.Name == method;
    }

    static void Replace(MethodDefinition awake, string name, int expected, MethodReference path)
    {
        var sites = awake.Body.Instructions.Where(instruction =>
            instruction.OpCode == OpCodes.Ldstr && (string)instruction.Operand == name).ToArray();
        if (sites.Length != expected || sites.Any(site => !IsCall(site.Next, "System.IO.Path", "Combine") ||
            ((MethodReference)site.Next.Operand).Parameters.Count != 2))
            throw new InvalidOperationException("Unexpected path contract for " + name);
        foreach (var site in sites)
            site.Next.Operand = path;
    }
}
