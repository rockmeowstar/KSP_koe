using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    internal sealed class PlanetShineLighting : MonoBehaviour
    {
        private static FieldInfo lightsField;
        private static bool patchFailed;

        internal static bool Supported
        {
            get
            {
                FieldInfo field;
                return !patchFailed && Resolve(out field) != null;
            }
        }

        private void Awake()
        {
#if KOE_RETOOLED
            if (!Koe.Retooled.RetooledRuntime.IsReviewedManagedAssembly(typeof(Versioning).Assembly))
            {
                Destroy(this);
                return;
            }
#endif
            if (StartupOptions.Enabled(StartupOptions.PlanetShineLighting))
            {
                FieldInfo field;
                MethodInfo update = Resolve(out field);
                if (update != null)
                {
                    lightsField = field;
                    try
                    {
                        new Harmony("koe.planetshine.reflected-light").Patch(update,
                            postfix: new HarmonyMethod(typeof(PlanetShineLighting), "AfterAlbedo"));
                        Debug.Log("[KOE PlanetShine] Single-source reflected lighting installed.");
                    }
                    catch (Exception error)
                    {
                        patchFailed = true;
                        Debug.LogWarning("[KOE PlanetShine] Reflected light hook unavailable: " + error);
                    }
                }
            }
            Destroy(this);
        }

        private static MethodInfo Resolve(out FieldInfo field)
        {
            field = null;
            var assembly = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(item => item.GetName().Name == "PlanetShine");
            var type = assembly == null ? null : assembly.GetType("PlanetShine.PlanetShine", false);
            if (type == null) return null;
            const BindingFlags visibility = BindingFlags.Public | BindingFlags.NonPublic;
            field = type.GetField("albedoLights", visibility | BindingFlags.Static);
            var method = type.GetMethod("UpdateAlbedoLights", visibility | BindingFlags.Instance,
                null, Type.EmptyTypes, null);
            return field != null && field.FieldType == typeof(GameObject[]) && method != null &&
                method.ReturnType == typeof(void) && method.GetMethodBody() != null ? method : null;
        }

        private static void AfterAlbedo()
        {
            var sources = (GameObject[])lightsField.GetValue(null);
            if (sources == null || sources.Length < 2) return;
            Light leader = null;
            Vector3 weighted = Vector3.zero;
            int count = 0;
            foreach (var source in sources)
            {
                Light light;
                if (!TryGetSource(source, out light)) continue;
                if (light.type != LightType.Directional ||
                    (leader != null && (light.color != leader.color || light.cullingMask != leader.cullingMask ||
                     light.shadows != leader.shadows || light.shadowStrength != leader.shadowStrength)))
                    return;
                if (leader == null) leader = light;
                ++count;
                weighted += light.intensity * light.transform.forward;
            }
            if (count < 2) return;
            float magnitude = weighted.magnitude;
            if (!(magnitude > 0f) || float.IsInfinity(magnitude)) return;
            foreach (var source in sources)
            {
                Light light;
                if (TryGetSource(source, out light) && light != leader)
                    light.enabled = false;
            }
            leader.intensity = magnitude;
            leader.transform.forward = weighted / magnitude;
        }

        private static bool TryGetSource(GameObject source, out Light light)
        {
            light = null;
            return source != null && source.TryGetComponent(out light) &&
                light.isActiveAndEnabled && light.intensity > 0f;
        }
    }
}
