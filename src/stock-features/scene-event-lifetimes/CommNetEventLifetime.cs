using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using CommNet;
using HarmonyLib;

public static class CommNetEventLifetime
{
    const string Id = "koe.research.commnet-lifetime";

    public static string Install(string unused)
    {
        var target = AccessTools.DeclaredMethod(typeof(CommNetVessel), "OnDestroy");
        if (target == null || Harmony.GetPatchInfo(target) != null)
            return "CommNetVessel.OnDestroy is unavailable or another plugin owns its lifecycle";
        new Harmony(Id).Patch(target, transpiler: new HarmonyMethod(typeof(CommNetEventLifetime), "Rewrite"));
        return "Installed";
    }

    static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions)
    {
        var body = new List<CodeInstruction>(instructions);
        var evt = AccessTools.DeclaredField(typeof(GameEvents), "onPlanetariumTargetChanged");
        var add = AccessTools.DeclaredMethod(typeof(EventData<MapObject>), "Add");
        var remove = AccessTools.DeclaredMethod(typeof(EventData<MapObject>), "Remove");
        var callback = AccessTools.DeclaredMethod(typeof(CommNetVessel), "OnMapFocusChange");
        int load = body.FindIndex(i => i.LoadsField(evt));
        int call = body.FindIndex(i => i.Calls(add));
        if (evt == null || add == null || remove == null || callback == null ||
            load < 0 || call <= load || body.FindLastIndex(i => i.Calls(add)) != call ||
            body.FindLastIndex(i => i.LoadsField(evt)) != load ||
            !body.GetRange(load + 1, call - load - 1).Exists(i =>
                (i.opcode == OpCodes.Ldftn || i.opcode == OpCodes.Ldvirtftn) && Equals(i.operand, callback)))
            throw new InvalidOperationException("Unexpected CommNet focus lifetime IL");
        body[call].operand = remove;
        return body;
    }
}
