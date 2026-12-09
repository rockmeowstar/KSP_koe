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
#if KOE_RETOOLED
        try
        {
            ILGenerator generator;
            var original = PatchProcessor.GetOriginalInstructions(target, out generator);
            Rewrite(original, generator);
        }
        catch (InvalidOperationException error)
        {
            return error.Message;
        }
#endif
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
#if KOE_RETOOLED
        if (!MatchesRetooledLoop(code, first, second, loadCount, loadItem) ||
            !MatchesRetooledAccessors(resources, count, item, dict, list, listCount, listItem))
            throw new InvalidOperationException("Unexpected Retooled resource-mass loop");
#else
        if (first <= 0 || second <= first || loadItem <= second || loadCount != first + 3 ||
            code.FindAll(i => i.Calls(resources)).Count != 2 || code.FindAll(i => i.Calls(count)).Count != 1 ||
            code.FindAll(i => i.Calls(item)).Count != 1 || code[first + 1].opcode != OpCodes.Dup ||
            code[first + 2].opcode != OpCodes.Pop ||
            code[second - 1].opcode != OpCodes.Ldarg_0 || code[second].labels.Count != 0 ||
            code[second].blocks.Count != 0)
            throw new InvalidOperationException("Unexpected stock resource-mass loop");
#endif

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

#if KOE_RETOOLED
    static readonly OpCode[] RetooledLoop =
    {
        OpCodes.Ldc_R4, OpCodes.Stloc_0, OpCodes.Ldarg_1, OpCodes.Ldc_R8, OpCodes.Stind_R8,
        OpCodes.Ldarg_0, OpCodes.Call, OpCodes.Callvirt, OpCodes.Stloc_1, OpCodes.Br_S,
        OpCodes.Ldarg_0, OpCodes.Call, OpCodes.Ldloc_1, OpCodes.Callvirt, OpCodes.Stloc_2,
        OpCodes.Ldloc_2, OpCodes.Ldfld, OpCodes.Conv_R4, OpCodes.Ldloc_2, OpCodes.Ldfld,
        OpCodes.Callvirt, OpCodes.Mul, OpCodes.Stloc_3, OpCodes.Ldloc_0, OpCodes.Ldloc_3,
        OpCodes.Add, OpCodes.Stloc_0, OpCodes.Ldarg_1, OpCodes.Ldarg_1, OpCodes.Ldind_R8,
        OpCodes.Ldloc_3, OpCodes.Ldloc_2, OpCodes.Ldfld, OpCodes.Callvirt, OpCodes.Mul,
        OpCodes.Conv_R8, OpCodes.Add, OpCodes.Stind_R8, OpCodes.Ldloc_1, OpCodes.Dup,
        OpCodes.Ldc_I4_1, OpCodes.Sub, OpCodes.Stloc_1, OpCodes.Ldc_I4_0, OpCodes.Bgt_S,
        OpCodes.Ldloc_0, OpCodes.Ret
    };

    static bool MatchesRetooledLoop(List<CodeInstruction> code, int first, int second, int loadCount, int loadItem)
    {
        if (first != 6 || second != 11 || loadCount != 7 || loadItem != 13 || code.Count != RetooledLoop.Length)
            return false;
        for (int i = 0; i < code.Count; i++)
            if (code[i].opcode != RetooledLoop[i] || code[i].blocks.Count != 0 ||
                (i != 0 && i != 10 && i != 38 && code[i].labels.Count != 0))
                return false;

        var type = typeof(PartResource);
        var definition = typeof(PartResourceDefinition);
        var info = AccessTools.DeclaredField(type, "info");
        var density = AccessTools.DeclaredPropertyGetter(definition, "density");
        var heat = AccessTools.DeclaredPropertyGetter(definition, "specificHeatCapacity");
        return Equals(code[0].operand, 0f) && Equals(code[3].operand, 0d) &&
            code[9].operand is Label && code[44].operand is Label &&
            code[38].labels.Contains((Label)code[9].operand) && code[10].labels.Contains((Label)code[44].operand) &&
            code[16].LoadsField(AccessTools.DeclaredField(type, "amount")) &&
            code[19].LoadsField(info) && code[32].LoadsField(info) &&
            code[20].Calls(density) && code[33].Calls(heat) &&
            Harmony.GetPatchInfo(density) == null && Harmony.GetPatchInfo(heat) == null;
    }

    static bool MatchesRetooledAccessors(MethodInfo resources, MethodInfo count, MethodInfo item, FieldInfo dict,
        MethodInfo values, MethodInfo listCount, MethodInfo listItem)
    {
        var dictionary = dict.FieldType;
        var orderedList = AccessTools.DeclaredField(dictionary, "list");
        var dictionaryCount = AccessTools.DeclaredPropertyGetter(dictionary, "Count");
        var at = AccessTools.DeclaredMethod(dictionary, "At", new[] { typeof(int) });
        var resourceField = AccessTools.DeclaredField(typeof(Part), "_resources");
        return orderedList != null && resourceField != null && dictionaryCount != null && at != null &&
            MatchesRetooledAccessor(resources, resourceField, null, false) &&
            MatchesRetooledAccessor(count, dict, dictionaryCount, false) &&
            MatchesRetooledAccessor(item, dict, at, true) &&
            MatchesRetooledAccessor(values, orderedList, null, false) &&
            MatchesRetooledAccessor(dictionaryCount, orderedList, listCount, false) &&
            MatchesRetooledAccessor(at, orderedList, listItem, true);
    }

    static bool MatchesRetooledAccessor(MethodInfo method, FieldInfo field, MethodInfo getter, bool passesIndex)
    {
        if (Harmony.GetPatchInfo(method) != null)
            return false;
        var code = PatchProcessor.GetOriginalInstructions(method);
        int callIndex = passesIndex ? 3 : 2;
        int end = getter == null ? 2 : callIndex + 1;
        return code.Count == end + 1 && code[0].opcode == OpCodes.Ldarg_0 &&
            code[1].opcode == OpCodes.Ldfld && code[1].LoadsField(field) &&
            (!passesIndex || code[2].opcode == OpCodes.Ldarg_1) &&
            (getter == null || (code[callIndex].opcode == OpCodes.Callvirt && code[callIndex].Calls(getter))) &&
            code[end].opcode == OpCodes.Ret;
    }
#endif
}
