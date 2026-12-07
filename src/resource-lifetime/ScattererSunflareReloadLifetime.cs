using System;
using System.Linq;
using System.Reflection;
using Soe.Menu;
using UnityEngine;

namespace KerbalOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    internal sealed class ScattererSunflareReloadLifetime : MonoBehaviour
    {
        private Type hookType;
        private FieldInfo owner;
        private bool registered;

        private void Awake()
        {
            var assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(candidate => string.Equals(candidate.GetName().Name, "Scatterer",
                    StringComparison.OrdinalIgnoreCase));
            if (assembly == null || !StartupOptions.Enabled("loading"))
            {
                Destroy(this);
                return;
            }
            hookType = assembly.GetType("Scatterer.SunflareCameraHook", false);
            var flareType = assembly.GetType("Scatterer.SunFlare", false);
            if (hookType != null)
                owner = hookType.GetField("flare", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (hookType == null || !typeof(Behaviour).IsAssignableFrom(hookType) || flareType == null ||
                !typeof(UnityEngine.Object).IsAssignableFrom(flareType) || owner == null || owner.FieldType != flareType)
            {
                Destroy(this);
                return;
            }
            GameEvents.onFlightReady.Add(RetireOrphans);
            registered = true;
            DontDestroyOnLoad(gameObject);
        }

        private void OnDestroy()
        {
            if (registered) GameEvents.onFlightReady.Remove(RetireOrphans);
        }

        private void RetireOrphans()
        {
            int removed = 0;
            foreach (var entry in Resources.FindObjectsOfTypeAll(hookType))
            {
                var hook = entry as Behaviour;
                if (hook == null) continue;
                var flare = owner.GetValue(hook) as UnityEngine.Object;
                if (flare != null) continue;
                var scene = hook.gameObject.scene;
                if (!scene.IsValid() || !scene.isLoaded) continue;
                hook.enabled = false;
                Destroy(hook);
                ++removed;
            }
            if (removed > 0) Debug.Log("[KOE Scatterer] Removed " + removed + " sunflare camera hooks without live owners.");
        }
    }
}
