using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

public static class ResourceMassFeature
{
    const string Id = "koe.research.resource-mass-list";
    static MethodInfo target;
    static Harmony harmony;
    static bool enabled;
    static uint calls;
    static long samples, ticks, applications;
    static readonly bool Offline = Environment.GetEnvironmentVariable("KOE_RESOURCE_MASS_REPLAY") == "1";

    public static string Install()
    {
        target = AccessTools.DeclaredMethod(typeof(Part), "GetResourceMass", new[] { typeof(double).MakeByRefType() });
        if (target == null || Harmony.GetPatchInfo(target) != null)
            return "Stock resource-mass method unavailable or already owned";
        harmony = new Harmony(Id);
        if (!Offline)
        {
            var own = typeof(ResourceMassFeature);
            harmony.Patch(target, prefix: new HarmonyMethod(own, "Begin"), postfix: new HarmonyMethod(own, "End"));
        }
        return "Installed";
    }

    public static string Backend() { return "Keep one ordered stock resource list per mass-and-heat calculation"; }
    public static long Applications() { return applications; }
    public static long[] ReadCounters() { return new[] { samples, ticks, 0L, 0L }; }

    public static void SetEnabled(bool value)
    {
        if (enabled == value) return;
        if (value)
            harmony.Patch(target, transpiler: new HarmonyMethod(typeof(ResourceMassFeature), "Rewrite"));
        else
            harmony.Unpatch(target, HarmonyPatchType.Transpiler, Id);
        enabled = value;
    }

    static void Begin(out long __state)
    {
        if (enabled) applications++;
        __state = (++calls & 63) == 0 ? Stopwatch.GetTimestamp() : 0;
    }

    static void End(long __state)
    {
        if (__state == 0) return;
        ticks += Stopwatch.GetTimestamp() - __state;
        samples++;
    }

    static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> original, ILGenerator generator)
    {
        var code = new List<CodeInstruction>(original);
        var resources = AccessTools.DeclaredPropertyGetter(typeof(Part), "Resources");
        var count = AccessTools.DeclaredPropertyGetter(typeof(PartResourceList), "Count");
        var item = AccessTools.DeclaredMethod(typeof(PartResourceList), "get_Item", new[] { typeof(int) });
        var dict = AccessTools.DeclaredField(typeof(PartResourceList), "dict");
        var listType = typeof(List<PartResource>);
        var list = AccessTools.DeclaredPropertyGetter(typeof(DictionaryValueList<int, PartResource>), "ValuesList");
        var listCount = listType.GetProperty("Count").GetGetMethod();
        var listItem = listType.GetProperty("Item").GetGetMethod();
        if (resources == null || count == null || item == null || dict == null || list == null || list.ReturnType != listType)
            throw new InvalidOperationException("Unknown resource-list layout");

        int first = code.FindIndex(i => i.Calls(resources));
        int second = code.FindLastIndex(i => i.Calls(resources));
        int loadCount = code.FindIndex(i => i.Calls(count));
        int loadItem = code.FindIndex(i => i.Calls(item));
        if (first <= 0 || second <= first || loadItem <= second || loadCount != first + 3 ||
            code.FindAll(i => i.Calls(resources)).Count != 2 || code.FindAll(i => i.Calls(count)).Count != 1 ||
            code.FindAll(i => i.Calls(item)).Count != 1 || code[first + 1].opcode != OpCodes.Dup ||
            code[first + 2].opcode != OpCodes.Pop ||
            code[second - 1].opcode != OpCodes.Ldarg_0 || code[second].labels.Count != 0 ||
            code[second].blocks.Count != 0)
            throw new InvalidOperationException("Unexpected stock resource-mass loop");

        var stored = generator.DeclareLocal(listType);
        code[loadItem].operand = listItem;
        code[loadItem].opcode = OpCodes.Callvirt;
        code[second - 1].opcode = OpCodes.Ldloc;
        code[second - 1].operand = stored;
        code.RemoveAt(second);

        var stockCount = code[loadCount];
        var loadDict = new CodeInstruction(OpCodes.Ldfld, dict);
        loadDict.labels.AddRange(stockCount.labels);
        loadDict.blocks.AddRange(stockCount.blocks);
        code.RemoveAt(loadCount);
        code.InsertRange(loadCount, new[] {
            loadDict, new CodeInstruction(OpCodes.Callvirt, list), new CodeInstruction(OpCodes.Dup),
            new CodeInstruction(OpCodes.Stloc, stored), new CodeInstruction(OpCodes.Callvirt, listCount)
        });
        return code;
    }
}
