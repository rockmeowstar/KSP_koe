// Compile with the game's framework references and 0Harmony.dll. Run once per runtime.
// Arguments are the Managed directory, Harmony directory and matching KOE settings assembly.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Collections.Generic;
using HarmonyLib;

internal static class TestCrewMass
{
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.AssemblyResolve += (sender, e) => {
            string filename = new AssemblyName(e.Name).Name + ".dll";
            foreach (string dir in args.Take(2)) {
                var path = Path.Combine(dir, filename);
                if (File.Exists(path)) return Assembly.LoadFrom(path);
            }
            return null;
        };
        var game = Assembly.LoadFrom(Path.Combine(args[0], "Assembly-CSharp.dll"));
        var menu = Assembly.LoadFrom(args[2]);
        Test(game.GetType("ProtoCrewMember", true), menu.GetType("Soe.Menu.CrewResourceMassOptimization", true));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void Test(Type crew, Type patch)
    {
        var source = PatchProcessor.GetOriginalInstructions(AccessTools.DeclaredMethod(crew, "ResourceMass", Type.EmptyTypes));
        var rewrite = AccessTools.DeclaredMethod(patch, "Rewrite");
        var output = (List<CodeInstruction>)rewrite.Invoke(null, new object[] { source });
        if (output.Count(i => i.Calls(AccessTools.DeclaredMethod(patch, "Sum"))) != 1 ||
            output.Count(i => i.Calls(AccessTools.DeclaredPropertyGetter(crew.Assembly.GetType("Part"), "Resources"))) != 1)
            throw new Exception("Expected one resource list read and one sum.");
        var labels = new HashSet<Label>(output.SelectMany(i => i.labels));
        foreach (var item in output) {
            if (item.operand is Label label && !labels.Contains(label)) throw new Exception("Dangling branch");
            if (item.operand is Label[] targets && targets.Any(t => !labels.Contains(t))) throw new Exception("Dangling switch");
        }
        source.RemoveAt(source.FindIndex(i => i.opcode == OpCodes.Mul));
        try { rewrite.Invoke(null, new object[] { source }); throw new Exception("Changed method accepted"); }
        catch (TargetInvocationException e) when (e.InnerException is NotSupportedException) { }
        Console.WriteLine("Crew resource loop and fallback passed for " + crew.Module.ModuleVersionId);
    }
}
