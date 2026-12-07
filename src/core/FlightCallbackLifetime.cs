using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using KSP.UI.Screens.Flight;
using Soe.Menu;
using UnityEngine;

namespace StockOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class FlightCallbackLifetime : MonoBehaviour
    {
        private const string Owner = "StockOverEngineering.FlightCallbackLifetime";
        private static MethodInfo settingsChanged, mapExited, runwayLoaded, maneuverChanged;
        private static FieldInfo alarmTypes, alarms, spriteMap, sprites;
        private static int autopilotReleased, navBallReleased, runwayReleased, alarmsReleased;

        private void Awake()
        {
            if (StartupOptions.Enabled("loading"))
            {
                var harmony = new Harmony(Owner);
                try
                {
                    Install(harmony);
                    Application.quitting += Report;
                    Debug.Log("[SOE Flight Callbacks] Installed.");
                }
                catch (Exception error)
                {
                    harmony.UnpatchAll(Owner);
                    Debug.LogWarning("[SOE Flight Callbacks] " + error.Message);
                }
            }
            Destroy(this);
        }

        private static void Install(Harmony harmony)
        {
            if (typeof(VesselAutopilotUI).Module.ModuleVersionId != new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba"))
                throw new NotSupportedException("Stock flight subscriptions have not been reviewed for this build.");

            settingsChanged = Method(typeof(VesselAutopilotUI), "onGameParametersChanged", Type.EmptyTypes);
            mapExited = Method(typeof(NavBallToggle), "OnMapExited", Type.EmptyTypes);
            runwayLoaded = Method(typeof(RunwayCollisionHandler), "OnSectionLoaded", new[] { typeof(DestructibleBuilding) });
            maneuverChanged = Method(typeof(AlarmTypeManeuver), "OnManeuverNodeChanged",
                new[] { typeof(Vessel), typeof(PatchedConicSolver) });
            alarmTypes = AccessTools.DeclaredField(typeof(AlarmClockScenario), "alarmTypeList");
            alarms = AccessTools.DeclaredField(typeof(AlarmClockScenario), "alarms");
            spriteMap = AccessTools.DeclaredField(typeof(AlarmClockScenario), "alarmSprites");
            sprites = spriteMap == null ? null : AccessTools.DeclaredField(spriteMap.FieldType, "_sprites");
            if (alarmTypes == null || alarmTypes.FieldType != typeof(DictionaryValueList<Type, AlarmTypeBase>) ||
                alarms == null || alarms.FieldType != typeof(DictionaryValueList<uint, AlarmTypeBase>) ||
                sprites == null || sprites.FieldType != typeof(IDictionary<string, Sprite>))
                throw new NotSupportedException("Stock alarm ownership fields have changed.");

            Patch(harmony, typeof(VesselAutopilotUI), "ReleaseAutopilot");
            Patch(harmony, typeof(NavBallToggle), "ReleaseNavBall");
            Patch(harmony, typeof(RunwayCollisionHandler), "ReleaseRunway");
            Patch(harmony, typeof(AlarmClockScenario), "ReleaseAlarmScenario");
        }

        private static MethodInfo Method(Type owner, string name, Type[] arguments)
        {
            var method = AccessTools.DeclaredMethod(owner, name, arguments);
            if (method == null || method.IsStatic || method.ReturnType != typeof(void))
                throw new MissingMethodException(owner.FullName, name);
            return method;
        }

        private static void Patch(Harmony harmony, Type owner, string postfix)
        {
            harmony.Patch(Method(owner, "OnDestroy", Type.EmptyTypes),
                postfix: new HarmonyMethod(typeof(FlightCallbackLifetime), postfix));
        }

        private static void ReleaseAutopilot(VesselAutopilotUI __instance)
        {
            var callback = (EventVoid.OnEvent)Delegate.CreateDelegate(typeof(EventVoid.OnEvent), __instance, settingsChanged);
            GameEvents.OnGameSettingsApplied.Remove(callback);
            autopilotReleased++;
        }

        private static void ReleaseNavBall(NavBallToggle __instance)
        {
            var callback = (EventVoid.OnEvent)Delegate.CreateDelegate(typeof(EventVoid.OnEvent), __instance, mapExited);
            GameEvents.OnMapExited.Remove(callback);
            navBallReleased++;
        }

        private static void ReleaseRunway(RunwayCollisionHandler __instance)
        {
            var callback = (EventData<DestructibleBuilding>.OnEvent)Delegate.CreateDelegate(
                typeof(EventData<DestructibleBuilding>.OnEvent), __instance, runwayLoaded);
            DestructibleBuilding.OnLoaded.Remove(callback);
            runwayReleased++;
        }

        private static void ReleaseAlarmScenario(AlarmClockScenario __instance)
        {
            var prototypes = (DictionaryValueList<Type, AlarmTypeBase>)alarmTypes.GetValue(__instance);
            var loaded = (DictionaryValueList<uint, AlarmTypeBase>)alarms.GetValue(__instance);
            if (prototypes != null)
                foreach (var alarm in prototypes.Values) ReleaseAlarm(alarm);
            if (loaded != null)
                foreach (var alarm in loaded.Values) ReleaseAlarm(alarm);
            var map = spriteMap.GetValue(__instance);
            var icons = map == null ? null : (IDictionary<string, Sprite>)sprites.GetValue(map);
            if (icons == null) return;
            foreach (var icon in icons.Values)
                if (icon != null) Destroy(icon);
            icons.Clear();
        }

        private static void ReleaseAlarm(AlarmTypeBase alarm)
        {
            if (!(alarm is AlarmTypeManeuver)) return;
            var callback = (EventData<Vessel, PatchedConicSolver>.OnEvent)Delegate.CreateDelegate(
                typeof(EventData<Vessel, PatchedConicSolver>.OnEvent), alarm, maneuverChanged);
            GameEvents.onManeuverAdded.Remove(callback);
            GameEvents.onManeuverRemoved.Remove(callback);
            alarmsReleased++;
        }

        private static void Report()
        {
            Debug.Log("[SOE Flight Callbacks] autopilot=" + autopilotReleased + " navball=" + navBallReleased +
                " runway=" + runwayReleased + " alarms=" + alarmsReleased);
        }
    }
}
