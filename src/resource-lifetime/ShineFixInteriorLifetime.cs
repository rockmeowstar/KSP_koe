using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KerbalOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    internal sealed class ShineFixInteriorLifetime : MonoBehaviour
    {
        private const string LogPrefix = "[KOE ShineFix Interior]";
        private readonly List<Part> retiredParts = new List<Part>();
        private readonly List<ModuleColorChanger> retiredColours = new List<ModuleColorChanger>();
        private FieldInfo current, watches, colours, interiorView, dirtyParts, crewOnlyParts;
        private MethodInfo unwatch;
        private bool subscribed;

        private void Awake()
        {
#if KOE_RETOOLED
            if (!Soe.Menu.StartupOptions.Enabled("loading"))
            {
                Destroy(this);
                return;
            }
#endif
            Type interior = null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (assembly.GetName().Name != "ShineFix.Dynamic") continue;
                interior = assembly.GetType("ShineFix.InteriorEvents", false);
                break;
            }
            if (interior == null)
            {
                Destroy(this);
                return;
            }

            const BindingFlags instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            current = interior.GetField("current", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            watches = interior.GetField("watches", instance);
            colours = interior.GetField("colours", instance);
            interiorView = interior.GetField("view", instance);
            if (interiorView != null && interiorView.FieldType.FullName == "ShineFix.InteriorView")
            {
                dirtyParts = OptionalPartSet(interiorView.FieldType, "dirtyParts", instance);
                crewOnlyParts = OptionalPartSet(interiorView.FieldType, "crewOnlyParts", instance);
            }
            unwatch = interior.GetMethod("Unwatch", instance, null, new[] { typeof(Part) }, null);
            if (current == null || current.FieldType != interior || !DictionaryWithKey(watches, typeof(Part)) ||
                !DictionaryWithKey(colours, typeof(ModuleColorChanger)) || unwatch == null ||
                unwatch.ReturnType != typeof(void))
            {
                Debug.LogWarning(LogPrefix + " Watcher contract unavailable.");
                Destroy(this);
                return;
            }

            DontDestroyOnLoad(gameObject);
            SceneManager.sceneUnloaded += SceneUnloaded;
            subscribed = true;
            Debug.Log(LogPrefix + " Watcher retirement installed.");
        }

        private static bool DictionaryWithKey(FieldInfo field, Type key)
        {
            return field != null && field.FieldType.IsGenericType &&
                   field.FieldType.GetGenericTypeDefinition() == typeof(Dictionary<,>) &&
                   field.FieldType.GetGenericArguments()[0] == key;
        }

        private static FieldInfo OptionalPartSet(Type owner, string name, BindingFlags flags)
        {
            var field = owner.GetField(name, flags);
            return field != null && field.FieldType == typeof(HashSet<Part>) ? field : null;
        }

        private static int RetirePartSet(object view, FieldInfo field)
        {
            if (view == null || field == null) return 0;
            var parts = (HashSet<Part>)field.GetValue(view);
            return parts == null ? 0 : parts.RemoveWhere(IsRetired);
        }

        private static bool IsRetired(Part part)
        {
            return part == null;
        }

        private void SceneUnloaded(Scene scene)
        {
            var owner = current.GetValue(null) as MonoBehaviour;
            if (owner == null) return;
            try
            {
                var parts = (IDictionary)watches.GetValue(owner);
                var states = (IDictionary)colours.GetValue(owner);
                if (parts == null || states == null) return;

                foreach (Part part in parts.Keys)
                    if (part == null) retiredParts.Add(part);
                foreach (ModuleColorChanger module in states.Keys)
                    if (module == null) retiredColours.Add(module);

                if (retiredParts.Count > 0)
                {
                    // Use ShineFix's removal method to unsubscribe the scalar watches as well.
                    var removeWatch = (Action<Part>)Delegate.CreateDelegate(typeof(Action<Part>), owner, unwatch);
                    foreach (var part in retiredParts) removeWatch(part);
                }
                foreach (var module in retiredColours) states.Remove(module);

                object view = interiorView == null ? null : interiorView.GetValue(owner);
                int dirty = RetirePartSet(view, dirtyParts);
                int crew = RetirePartSet(view, crewOnlyParts);
                if (retiredParts.Count != 0 || retiredColours.Count != 0 || dirty != 0 || crew != 0)
                    Debug.Log(LogPrefix + " Retired " + retiredParts.Count + " part watches and " +
                              retiredColours.Count + " colour states, " + dirty + " dirty and " +
                              crew + " crew refresh entries after unloading " + scene.name + ".");
            }
            catch (Exception error)
            {
                Debug.LogWarning(LogPrefix + " Watcher retirement encountered " + error);
            }
            finally
            {
                retiredParts.Clear();
                retiredColours.Clear();
            }
        }

        private void OnDestroy()
        {
            if (subscribed) SceneManager.sceneUnloaded -= SceneUnloaded;
        }
    }
}
