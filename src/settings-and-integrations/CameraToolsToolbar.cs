using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using KSP.UI.Screens;

namespace Soe.Menu
{
    internal static class CameraToolsToolbar
    {
        private static readonly Lazy<bool> reviewed = new Lazy<bool>(ReviewCallbacks);
        private static Type ownerType;
        private static FieldInfo added, singleton;
        private static FieldInfo[] callbacks;
        private static MethodInfo toggle, dummy;
        private static ApplicationLauncher launcher;
        private static ApplicationLauncherButton button;

        internal static bool Supported { get { return reviewed.Value; } }

        private static bool ReviewCallbacks()
        {
            var type = AccessTools.TypeByName("CameraTools.CamTools");
            if (type == null) return false;
            return MethodContract.Matches(AccessTools.DeclaredMethod(type, "AddToolbarButton", Type.EmptyTypes),
                       "D1CBD1E59EB2BAE8E7B2EBADB1CAE5FA2ECBEBC9B4A1A401CB58D9452DC34598") &&
                   MethodContract.Matches(AccessTools.DeclaredMethod(type, "OnDestroy", Type.EmptyTypes),
                       "607719987FABEDA525DD3CB28B059F304DC3327A6A5BF0E8E394E585E291D9B0");
        }

        internal static void Install(Harmony harmony)
        {
            ownerType = AccessTools.TypeByName("CameraTools.CamTools");
            var add = OptionalInteriorPatches.Target(ownerType, "AddToolbarButton");
            var destroy = OptionalInteriorPatches.Target(ownerType, "OnDestroy");
            added = AccessTools.Field(ownerType, "hasAddedButton");
            singleton = AccessTools.Field(ownerType, "fetch");
            toggle = AccessTools.DeclaredMethod(ownerType, "ToggleGui");
            dummy = AccessTools.DeclaredMethod(ownerType, "Dummy");
            if (added == null || !added.IsStatic || added.FieldType != typeof(bool)
                || singleton == null || !singleton.IsStatic || toggle == null || dummy == null)
                throw new NotSupportedException("CameraTools controller layout changed");
            var names = new[] { "onTrue", "onFalse", "onHover", "onHoverOut", "onEnable", "onDisable" };
            callbacks = Array.ConvertAll(names, name => AccessTools.Field(typeof(ApplicationLauncherButton), name));
            if (Array.Exists(callbacks, field => field == null || field.FieldType != typeof(Callback)))
                throw new NotSupportedException("CameraTools button callbacks changed");
            var type = typeof(CameraToolsToolbar);
            harmony.Patch(add, prefix: new HarmonyMethod(type, "BeforeAdd"), transpiler: new HarmonyMethod(type, "Capture"));
            harmony.Patch(destroy, finalizer: new HarmonyMethod(type, "Detach"));
        }

        private static void BeforeAdd(object __instance)
        {
            var current = ApplicationLauncher.Instance;
            if (button == null || launcher == null || current != launcher)
            {
                launcher = null;
                button = null;
                added.SetValue(null, false);
                return;
            }
            Bind(__instance);
            added.SetValue(null, true);
        }

        private static void Track(ApplicationLauncherButton created)
        {
            launcher = ApplicationLauncher.Instance;
            button = created;
        }

        private static void Bind(object owner)
        {
            for (int index = 0; index < callbacks.Length; index++)
            {
                var field = callbacks[index];
                var live = Delegate.CreateDelegate(typeof(Callback), owner, index < 2 ? toggle : dummy);
                var previous = field.GetValue(button) as Delegate;
                Delegate result = null;
                bool inserted = false;
                if (previous != null)
                {
                    foreach (var call in previous.GetInvocationList())
                    {
                        if (!ownerType.IsInstanceOfType(call.Target)) result = Delegate.Combine(result, call);
                        else if (!inserted)
                        {
                            result = Delegate.Combine(result, live);
                            inserted = true;
                        }
                    }
                }
                field.SetValue(button, inserted ? result : Delegate.Combine(result, live));
            }
        }

        private static Exception Detach(object __instance, Exception __exception)
        {
            if (button != null)
            {
                foreach (var field in callbacks)
                {
                    var previous = field.GetValue(button) as Delegate;
                    if (previous == null) continue;
                    var result = previous;
                    foreach (var call in previous.GetInvocationList())
                        if (ReferenceEquals(call.Target, __instance)) result = Delegate.Remove(result, call);
                    field.SetValue(button, result);
                }
            }
            else
            {
                launcher = null;
                button = null;
            }
            if (ReferenceEquals(singleton.GetValue(null), __instance)) singleton.SetValue(null, null);
            return __exception;
        }

        internal static IEnumerable<CodeInstruction> Capture(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            int matches = 0;
            for (int index = 0; index < code.Count; index++)
            {
                yield return code[index];
                var method = code[index].operand as MethodInfo;
                if (method == null || method.DeclaringType != typeof(ApplicationLauncher)
                    || method.Name != "AddModApplication" || method.ReturnType != typeof(ApplicationLauncherButton))
                    continue;
                if (++index == code.Count || code[index].opcode != OpCodes.Pop)
                    throw new NotSupportedException("CameraTools no longer discards the toolbar button");
                var capture = new CodeInstruction(code[index]) {
                    opcode = OpCodes.Call,
                    operand = AccessTools.Method(typeof(CameraToolsToolbar), "Track")
                };
                yield return capture;
                matches++;
            }
            if (matches != 1) throw new NotSupportedException("Expected one CameraTools button creation");
        }
    }
}
