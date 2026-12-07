using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

public static class ModuleSlotFeature
{
    const string Owner = "stockoverengineering.module-slot";
    static MethodInfo target;
    static Harmony harmony;
    static bool enabled;
    static long applications;

    public static string Install()
    {
        target = AccessTools.DeclaredMethod(typeof(Part), "ModulesOnUpdate", Type.EmptyTypes);
        if (target == null || Harmony.GetPatchInfo(target) != null)
            return "Stock module update is unavailable or already owned";
        harmony = new Harmony(Owner);
        return "Installed";
    }

    public static string Backend() { return "One stock slot read per OnUpdate dispatch"; }
    public static long Applications() { return applications; }
    public static long[] ReadCounters() { return new[] { 0L, 0L, 0L, 0L }; }
    static void Applied() { applications++; }

    public static void SetEnabled(bool value)
    {
        if (enabled == value) return;
        if (value)
        {
            var own = typeof(ModuleSlotFeature);
            try
            {
                harmony.Patch(target, prefix: new HarmonyMethod(own, "Applied"),
                    transpiler: new HarmonyMethod(own, "Rewrite"));
            }
            catch
            {
                harmony.UnpatchAll(Owner);
                throw;
            }
        }
        else harmony.UnpatchAll(Owner);
        enabled = value;
    }

    static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> original, ILGenerator generator)
    {
        var body = new List<CodeInstruction>(original);
        var item = AccessTools.DeclaredMethod(typeof(PartModuleList), "get_Item", new[] { typeof(int) });
        var modules = AccessTools.DeclaredField(typeof(Part), "modules");
        var update = AccessTools.DeclaredMethod(typeof(PartModule), "OnUpdate");
        var moduleEnabled = AccessTools.DeclaredField(typeof(PartModule), "isEnabled");
        var reads = body.FindAll(operation => operation.Calls(item));
        if (reads.Count != 3 || modules == null || moduleEnabled == null || update == null)
            throw new InvalidOperationException("Unexpected stock module slot layout");
        int first = body.IndexOf(reads[0]);
        int second = body.IndexOf(reads[1]);
        if (first + 3 >= second || second < 3 || second + 3 >= body.Count ||
            body[first + 1].opcode != OpCodes.Dup || body[first + 2].opcode != OpCodes.Pop ||
            !body[first + 3].LoadsField(moduleEnabled) || body[second - 3].opcode != OpCodes.Ldarg_0 ||
            !body[second - 2].LoadsField(modules) || body[second - 1].opcode != OpCodes.Ldloc_1 ||
            body[second + 1].opcode != OpCodes.Dup || body[second + 2].opcode != OpCodes.Pop ||
            !body[second + 3].Calls(update))
            throw new InvalidOperationException("Unexpected stock module update path");

        var saved = generator.DeclareLocal(typeof(PartModule));
        body[second - 3].opcode = OpCodes.Ldloc;
        body[second - 3].operand = saved;
        for (int index = second - 2; index <= second; index++)
        {
            body[index].opcode = OpCodes.Nop;
            body[index].operand = null;
        }
        body[first + 2].opcode = OpCodes.Stloc;
        body[first + 2].operand = saved;
        return body;
    }
}
