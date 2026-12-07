using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;
using Debug = UnityEngine.Debug;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class CloudMainMenuResidency : MonoBehaviour
{
    private sealed class MenuBody
    {
        internal int Anchor;
        internal readonly List<DeferredLayer> Layers = new List<DeferredLayer>();
    }

    private sealed class DeferredLayer
    {
        internal ConfigNode Node;
        internal int Index;
    }

    private static readonly ConditionalWeakTable<object, MenuBody> PartialBodies =
        new ConditionalWeakTable<object, MenuBody>();
    private static MethodInfo apply, unload;
    private static FieldInfo bodyObjects;
    private static bool diagnostics;

    private void Awake()
    {
        const string owner = "koe.resource-cloud-menus";
        var harmony = new Harmony(owner);
        try
        {
            if (!StartupOptions.Enabled("eve-target-lifetime")) return;
            var handler = AccessTools.TypeByName("Atmosphere.CelestialBodyCloudsHandler");
            var pqs = AccessTools.TypeByName("Atmosphere.CloudsPQS");
            if (handler == null || pqs == null) return;
            apply = AccessTools.Method(handler, "ApplyConfigNode");
            var update = AccessTools.Method(handler, "Update");
            unload = AccessTools.Method(handler, "UnloadBody");
            bodyObjects = AccessTools.Field(handler, "cloudsObjects");
            var menu = AccessTools.Method(pqs, "ApplyToMainMenu");
            if (!Supported(apply, update, menu)) return;
            diagnostics = Environment.GetEnvironmentVariable("KOE_MEASURE_CLOUD_MENU") == "1";
            harmony.Patch(apply, prefix: new HarmonyMethod(typeof(CloudMainMenuResidency), "FilterMenuLayer"));
            harmony.Patch(update, postfix: new HarmonyMethod(typeof(CloudMainMenuResidency), "PromoteOnSceneEntry"));
            harmony.Patch(unload, prefix: new HarmonyMethod(typeof(CloudMainMenuResidency), "Forget"));
            if (diagnostics)
                Debug.Log("[KOE Cloud Menu] Deferred volumetric-only layers until entering gameplay.");
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(owner);
            Debug.LogWarning("[KOE Cloud Menu] Original EVE loading retained. " + error.Message);
        }
        finally { Destroy(this); }
    }

    private static bool Supported(MethodInfo apply, MethodInfo update, MethodInfo menu)
    {
        if (apply == null || update == null || unload == null || menu == null || bodyObjects == null ||
            !typeof(IList).IsAssignableFrom(bodyObjects.FieldType) || update.ReturnType != typeof(bool))
            return false;
        var applyParameters = apply.GetParameters();
        var updateParameters = update.GetParameters();
        var unloadParameters = unload.GetParameters();
        if (applyParameters.Length != 2 || applyParameters[0].ParameterType != typeof(ConfigNode) ||
            applyParameters[1].ParameterType != bodyObjects.FieldType ||
            updateParameters.Length != 1 || unloadParameters.Length != 1 ||
            updateParameters[0].ParameterType != applyParameters[1].ParameterType ||
            updateParameters[0].ParameterType != unloadParameters[0].ParameterType)
            return false;
        var instructions = PatchProcessor.GetOriginalInstructions(menu);
        bool buildsLayer2d = instructions.Any(instruction =>
        {
            var method = instruction.operand as MethodInfo;
            return method != null && method.Name == "CloneForMainMenu" &&
                   method.DeclaringType.FullName == "Atmosphere.Clouds2D";
        });
        bool accessesVolumetrics = instructions.Any(instruction =>
        {
            var member = instruction.operand as MemberInfo;
            return member != null && (member.Name.IndexOf("volume", StringComparison.OrdinalIgnoreCase) >= 0 ||
                member.DeclaringType != null &&
                member.DeclaringType.FullName.IndexOf("Volume", StringComparison.OrdinalIgnoreCase) >= 0);
        });
        var appends = PatchProcessor.GetOriginalInstructions(apply).Count(instruction =>
        {
            var method = instruction.operand as MethodInfo;
            return method != null && method.DeclaringType == bodyObjects.FieldType && method.Name == "Add";
        });
        return buildsLayer2d && !accessesVolumetrics && appends == 2 &&
            PatchProcessor.GetOriginalInstructions(update).Any(instruction => instruction.Calls(unload));
    }

    private static bool FilterMenuLayer(object __instance, ConfigNode __0, object __1)
    {
        if (HighLogic.LoadedScene != GameScenes.MAINMENU || __0 == null || __0.HasNode("layer2D") ||
            !__0.HasNode("layerRaymarchedVolumeV5"))
            return true;
        var local = (IList)bodyObjects.GetValue(__instance);
        var global = (IList)__1;
        var body = PartialBodies.GetValue(__instance, _ => new MenuBody { Anchor = global.Count });
        body.Layers.Add(new DeferredLayer { Node = __0, Index = local.Count });
        if (diagnostics) Debug.Log("[KOE Cloud Menu] Deferred " + __0.GetValue("name"));
        return false;
    }

    private static void PromoteOnSceneEntry(object __instance, object __0, ref bool __result)
    {
        var scene = HighLogic.LoadedScene;
        if (scene != GameScenes.SPACECENTER && scene != GameScenes.FLIGHT &&
            scene != GameScenes.TRACKSTATION && scene != GameScenes.EDITOR)
            return;
        MenuBody menu;
        if (!PartialBodies.TryGetValue(__instance, out menu)) return;
        PartialBodies.Remove(__instance);
        var local = (IList)bodyObjects.GetValue(__instance);
        var global = (IList)__0;
        int added = 0;
        var timer = diagnostics ? Stopwatch.StartNew() : null;
        try
        {
            foreach (var layer in menu.Layers)
            {
                int localIndex = layer.Index + added;
                int globalIndex;
                if (localIndex < local.Count) globalIndex = global.IndexOf(local[localIndex]);
                else if (local.Count != 0)
                {
                    int previousGlobal = global.IndexOf(local[local.Count - 1]);
                    globalIndex = previousGlobal < 0 ? -1 : previousGlobal + 1;
                }
                else globalIndex = Math.Min(menu.Anchor, global.Count);
                if (globalIndex < 0 || localIndex > local.Count)
                    throw new InvalidOperationException("The loaded layers changed order.");
                int previous = local.Count;
                apply.Invoke(__instance, new object[] { layer.Node, __0 });
                if (local.Count != previous + 1 || !ReferenceEquals(local[previous], global[global.Count - 1]))
                    throw new InvalidOperationException("The EVE layer did not append to both lists.");
                var entry = local[previous];
                local.RemoveAt(previous);
                global.RemoveAt(global.Count - 1);
                local.Insert(localIndex, entry);
                global.Insert(globalIndex, entry);
                added++;
            }
            __result = true;
            if (diagnostics)
                Debug.Log("[KOE Cloud Menu] Loaded " + added + " deferred layers in " + timer.Elapsed.TotalMilliseconds +
                    " ms while retaining the visible layers.");
        }
        catch (Exception error)
        {
            unload.Invoke(__instance, new[] { __0 });
            __result = true;
            Debug.LogWarning("[KOE Cloud Menu] Rebuilding original cloud state. " + error.Message);
        }
    }

    private static void Forget(object __instance)
    {
        PartialBodies.Remove(__instance);
    }
}
