using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KerbalOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    internal sealed class KerbalEngineerReloadLifetime : MonoBehaviour
    {
        private static FieldInfo subscriptions;
        private static MethodInfo removeSubscription, sectionHandler;
        private static PropertyInfo stock, custom;
        private static Type flightDisplay, trackingDisplay;
        private static bool sectionsInitialized;
        private bool subscribed;

        private sealed class ReferenceComparer : IEqualityComparer<object>
        {
            internal static readonly ReferenceComparer Instance = new ReferenceComparer();
            public new bool Equals(object a, object b) { return ReferenceEquals(a, b); }
            public int GetHashCode(object value) { return RuntimeHelpers.GetHashCode(value); }
        }

        private sealed class LoadState
        {
            internal readonly HashSet<object> Sections = sectionsInitialized
                ? CurrentSections()
                : new HashSet<object>(ReferenceComparer.Instance);
            internal readonly HashSet<object> Listeners = new HashSet<object>(
                Subscribers().Where(IsSectionHandler).Select(callback => callback.Target), ReferenceComparer.Instance);
        }

        private void Awake()
        {
            var assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(item => item.GetName().Name == "KerbalEngineer");
            if (assembly == null || !StartupOptions.Enabled("loading"))
            {
                Destroy(this);
                return;
            }
#if KOE_RETOOLED
            InstallBodyGravityGuard(assembly);
#endif
            const BindingFlags visibility = BindingFlags.Public | BindingFlags.NonPublic;
            var displaySize = assembly.GetType("KerbalEngineer.GuiDisplaySize", false);
            var library = assembly.GetType("KerbalEngineer.Flight.Sections.SectionLibrary", false);
            var sectionType = assembly.GetType("KerbalEngineer.Flight.Sections.SectionModule", false);
            var core = assembly.GetType("KerbalEngineer.Flight.FlightEngineerCore", false);
            var changeEvent = displaySize == null ? null : displaySize.GetEvent("OnSizeChanged", visibility | BindingFlags.Static);
            subscriptions = displaySize == null ? null : displaySize.GetField("OnSizeChanged", visibility | BindingFlags.Static);
            removeSubscription = changeEvent == null ? null : changeEvent.GetRemoveMethod(true);
            sectionHandler = sectionType == null ? null : sectionType.GetMethod("OnSizeChanged",
                visibility | BindingFlags.Instance, null, Type.EmptyTypes, null);
            stock = library == null ? null : library.GetProperty("StockSections", visibility | BindingFlags.Static);
            custom = library == null ? null : library.GetProperty("CustomSections", visibility | BindingFlags.Static);
            var start = core == null ? null : core.GetMethod("Start",
                visibility | BindingFlags.Instance, null, Type.EmptyTypes, null);
            if (subscriptions == null || changeEvent == null || subscriptions.FieldType != changeEvent.EventHandlerType ||
                removeSubscription == null || sectionHandler == null || stock == null || custom == null ||
                !typeof(IEnumerable).IsAssignableFrom(stock.PropertyType) ||
                !typeof(IEnumerable).IsAssignableFrom(custom.PropertyType) ||
                start == null || start.ReturnType != typeof(void) || start.GetMethodBody() == null)
            {
                Debug.LogWarning("[KOE KerbalEngineer] Section subscription contract unavailable.");
                Destroy(this);
                return;
            }
            flightDisplay = assembly.GetType("KerbalEngineer.Flight.DisplayStack", false);
            trackingDisplay = assembly.GetType("KerbalEngineer.TrackingStation.DisplayStackTS", false);
            var harmony = new Harmony("koe.kerbalengineer.section-lifetime");
            try
            {
                // The section library initializes Unity styles during the first FlightEngineerCore.Start.
                harmony.Patch(start, prefix: new HarmonyMethod(typeof(KerbalEngineerReloadLifetime), "BeforeStart"),
                    postfix: new HarmonyMethod(typeof(KerbalEngineerReloadLifetime), "AfterStart"));
                SceneManager.sceneUnloaded += SceneUnloaded;
                subscribed = true;
                DontDestroyOnLoad(gameObject);
                Debug.Log("[KOE KerbalEngineer] Section subscription retirement installed.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(harmony.Id);
                Debug.LogWarning("[KOE KerbalEngineer] Section subscription hook unavailable: " + error);
                Destroy(this);
            }
        }

        private void OnDestroy()
        {
            if (subscribed) SceneManager.sceneUnloaded -= SceneUnloaded;
        }

#if KOE_RETOOLED
        private static void InstallBodyGravityGuard(Assembly assembly)
        {
            if (assembly.ManifestModule.ModuleVersionId != new Guid("bed0c919-4fe1-42c8-85e4-16ef04adae9a"))
                return;
            var readout = assembly.GetType("KerbalEngineer.Flight.Readouts.Body.BodyGravity", false);
            const BindingFlags declaredInstance = BindingFlags.Instance | BindingFlags.DeclaredOnly |
                BindingFlags.Public | BindingFlags.NonPublic;
            var draw = readout == null ? null : readout.GetMethods(declaredInstance).SingleOrDefault(method =>
                method.Name == "Draw" && method.ReturnType == typeof(void) && method.GetParameters().Length == 1 &&
                method.GetParameters()[0].ParameterType.FullName == "KerbalEngineer.Unity.Flight.ISectionModule");
            if (draw == null)
                return;
            var harmony = new Harmony("koe.kerbalengineer.body-gravity");
            try
            {
                harmony.Patch(draw, prefix: new HarmonyMethod(typeof(KerbalEngineerReloadLifetime),
                    "HasGravityContext"));
                Debug.Log("[KOE KerbalEngineer] Body gravity readout waits for the active vessel and body.");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(harmony.Id);
                Debug.LogWarning("[KOE KerbalEngineer] Body gravity hook unavailable: " + error.Message);
            }
        }

        private static bool HasGravityContext()
        {
            // During a reload KER can draw before FlightGlobals has published the replacement vessel.
            var vessel = FlightGlobals.ActiveVessel;
            return vessel != null && vessel.mainBody != null && FlightGlobals.currentMainBody != null;
        }
#endif

        private static void BeforeStart(out LoadState __state)
        {
            __state = new LoadState();
        }

        private static void AfterStart(LoadState __state)
        {
            HashSet<object> active;
            try { active = CurrentSections(); }
            catch (TargetInvocationException error)
            {
                Debug.LogWarning("[KOE KerbalEngineer] Section lists unavailable after flight startup: " + error.InnerException);
                return;
            }
            sectionsInitialized = true;
            int removed = 0;
            foreach (Delegate callback in Subscribers())
            {
                if (!IsSectionHandler(callback) || active.Contains(callback.Target)) continue;
                if (__state.Sections.Contains(callback.Target) || !__state.Listeners.Contains(callback.Target))
                {
                    removeSubscription.Invoke(null, new object[] { callback });
                    ++removed;
                }
            }
            if (removed > 0) Debug.Log("[KOE KerbalEngineer] Retired " + removed + " replaced section subscriptions.");
        }

        private static void SceneUnloaded(Scene scene)
        {
            int removed = 0;
            foreach (var callback in Subscribers())
            {
                var target = callback.Target as UnityEngine.Object;
                if (ReferenceEquals(target, null) || target != null) continue;
                Type type = target.GetType();
                if (type != flightDisplay && type != trackingDisplay) continue;
                removeSubscription.Invoke(null, new object[] { callback });
                ++removed;
            }
            if (removed > 0) Debug.Log("[KOE KerbalEngineer] Retired " + removed + " destroyed display subscriptions.");
        }

        private static bool IsSectionHandler(Delegate callback)
        {
            return callback.Target != null && callback.Method.Equals(sectionHandler);
        }

        private static HashSet<object> CurrentSections()
        {
            var active = new HashSet<object>(ReferenceComparer.Instance);
            foreach (PropertyInfo property in new[] { stock, custom })
            {
                var sections = property.GetValue(null, null) as IEnumerable;
                if (sections == null) continue;
                foreach (var section in sections)
                    if (section != null) active.Add(section);
            }
            return active;
        }

        private static Delegate[] Subscribers()
        {
            var current = (Delegate)subscriptions.GetValue(null);
            return current == null ? new Delegate[0] : current.GetInvocationList();
        }
    }
}
