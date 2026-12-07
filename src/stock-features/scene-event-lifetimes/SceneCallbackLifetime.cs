using System;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using KSP.UI.Screens;

public static class SceneCallbackLifetime
{
    const string Id = "koe.research.scene-callback-lifetime";
    static MethodInfo mapLateUpdate;
    static MethodInfo stageAtmosphere, stageCompleted;

    public static string Install(string unused)
    {
        return "MapView: " + InstallMapView() + Environment.NewLine + "StageGroup: " + InstallStageGroup();
    }

    static string InstallMapView()
    {
        var awake = AccessTools.DeclaredMethod(typeof(MapView), "Awake");
        var destroy = AccessTools.DeclaredMethod(typeof(MapView), "OnDestroy");
        if (awake == null || destroy == null || Harmony.GetPatchInfo(awake) != null || Harmony.GetPatchInfo(destroy) != null)
            return "MapView lifecycle unavailable or owned by another plugin";
        mapLateUpdate = FindMapCallback(awake);
        if (mapLateUpdate == null) return "Unsupported stock MapView registration layout";
        new Harmony(Id).Patch(destroy, postfix: new HarmonyMethod(typeof(SceneCallbackLifetime), "RemoveMapCallback"));
        return "Installed";
    }

    static MethodInfo FindMapCallback(MethodInfo awake)
    {
        var register = AccessTools.DeclaredMethod(typeof(TimingManager), "LateUpdateAdd");
        if (register == null) return null;
        var body = PatchProcessor.GetOriginalInstructions(awake);
        int index = body.FindIndex(i => i.Calls(register));
        if (index < 4 || index != body.FindLastIndex(i => i.Calls(register)) ||
            !body[index - 4].LoadsConstant((long)TimingManager.TimingStage.BetterLateThanNever) ||
            body[index - 3].opcode != OpCodes.Ldarg_0 || body[index - 2].opcode != OpCodes.Ldftn ||
            body[index - 1].opcode != OpCodes.Newobj ||
            !Equals(body[index - 1].operand, typeof(TimingManager.UpdateAction).GetConstructor(new[] { typeof(object), typeof(IntPtr) })))
            return null;
        var callback = body[index - 2].operand as MethodInfo;
        return callback != null && callback.DeclaringType == typeof(MapView) && !callback.IsStatic &&
            callback.GetParameters().Length == 0 && callback.ReturnType == typeof(void) ? callback : null;
    }

    static string InstallStageGroup()
    {
        var destroy = AccessTools.DeclaredMethod(typeof(StageGroup), "OnDestroy");
        if (destroy == null || Harmony.GetPatchInfo(destroy) != null)
            return "StageGroup lifecycle unavailable or owned by another plugin";
        stageAtmosphere = AccessTools.DeclaredMethod(typeof(StageGroup), "DeltaVAppAtmosphereChanged", new[] { typeof(DeltaVSituationOptions) });
        stageCompleted = AccessTools.DeclaredMethod(typeof(StageGroup), "DeltaVCalcsCompleted", Type.EmptyTypes);
        if (stageAtmosphere == null || stageCompleted == null)
            return "Unsupported stock StageGroup callbacks";
        new Harmony(Id).Patch(destroy, postfix: new HarmonyMethod(typeof(SceneCallbackLifetime), "RemoveStageCallbacks"));
        return "Installed";
    }

    static void RemoveMapCallback(MapView __instance)
    {
        var action = (TimingManager.UpdateAction)Delegate.CreateDelegate(typeof(TimingManager.UpdateAction), __instance, mapLateUpdate);
        TimingManager.LateUpdateRemove(TimingManager.TimingStage.BetterLateThanNever, action);
    }

    static void RemoveStageCallbacks(StageGroup __instance)
    {
        var atmosphere = (EventData<DeltaVSituationOptions>.OnEvent)Delegate.CreateDelegate(
            typeof(EventData<DeltaVSituationOptions>.OnEvent), __instance, stageAtmosphere);
        var completed = (EventVoid.OnEvent)Delegate.CreateDelegate(typeof(EventVoid.OnEvent), __instance, stageCompleted);
        GameEvents.onDeltaVAppAtmosphereChanged.Remove(atmosphere);
        GameEvents.onDeltaVAppInfoItemsChanged.Remove(completed);
    }
}
