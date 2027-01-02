using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class ScattererEvaPortrait : MonoBehaviour
    {
        private const string Owner = "koe.scatterer.eva-portrait";

        // An external-seat Kerbal is a part of the aircraft. The active vessel
        // need not be an EVA vessel and is not the owner of every portrait.
        private static readonly List<KerbalEVA> Walkers = new List<KerbalEVA>();
        private static readonly List<Kerbal> Crew = new List<Kerbal>();

        private void Awake()
        {
            Harmony harmony = null;
            try
            {
                var scatter = AccessTools.TypeByName("Scatterer.ScatteringCommandBuffer");
                if (scatter == null) return;
                var assembly = scatter.Assembly;
                var version = assembly.GetName().Version;
                if (version != new Version(0, 878, 0, 0) && version != new Version(0, 908, 0, 0)) return;

                var lighting = EnableMethod(scatter);
                var water = EnableMethod(assembly.GetType("Scatterer.OceanCommandBuffer"));
                var copyType = assembly.GetType("Scatterer.ScreenCopyCommandBuffer");
                var copy = copyType == null ? null : AccessTools.DeclaredMethod(copyType,
                    "EnableScreenCopyForFrame", new[] { typeof(Camera) });
                if (lighting == null || water == null || copy == null || !copy.IsStatic ||
                    copy.ReturnType != typeof(void)) return;

                harmony = new Harmony(Owner);
                Track(harmony, typeof(KerbalEVA), nameof(WatchEva), nameof(ForgetEva));
                Track(harmony, typeof(Kerbal), nameof(WatchCrew), nameof(ForgetCrew));
                var guard = Prefix(nameof(AllowScattering));
                harmony.Patch(lighting, prefix: guard);
                harmony.Patch(water, prefix: guard);
                harmony.Patch(copy, prefix: Prefix(nameof(AllowCapture)));
                Debug.Log("[KOE Scatterer] Portrait cameras isolated from scattering, screen copy and ocean passes.");
            }
            catch (Exception error)
            {
                if (harmony != null) harmony.UnpatchAll(Owner);
                Debug.LogWarning("[KOE Scatterer] Portrait isolation unavailable: " + error.Message);
            }
            finally { Destroy(this); }
        }

        private static MethodInfo EnableMethod(Type type)
        {
            if (type == null) return null;
            var method = AccessTools.DeclaredMethod(type, "EnableForThisFrame", Type.EmptyTypes);
            var camera = AccessTools.DeclaredField(type, "targetCamera");
            return method != null && !method.IsStatic && method.ReturnType == typeof(void) &&
                camera != null && !camera.IsStatic && camera.FieldType == typeof(Camera) ? method : null;
        }

        private static HarmonyMethod Prefix(string name)
        {
            return new HarmonyMethod(typeof(ScattererEvaPortrait), name);
        }

        private static void Track(Harmony harmony, Type type, string start, string stop)
        {
            var refresh = AccessTools.DeclaredMethod(type, "kerbalAvatarUpdateCycle", Type.EmptyTypes);
            var close = AccessTools.DeclaredMethod(type, "OnDestroy", Type.EmptyTypes);
            if (refresh == null || refresh.IsStatic || refresh.ReturnType != typeof(System.Collections.IEnumerator) ||
                close == null || close.IsStatic || close.ReturnType != typeof(void))
                throw new NotSupportedException("Unexpected portrait lifetime on " + type.Name);

            // Register the owner when KSP creates the coroutine, never patch its
            // MoveNext or replace the stock RenderTexture or camera transforms.
            harmony.Patch(refresh, prefix: Prefix(start));
            harmony.Patch(close, prefix: Prefix(stop));
        }

        private static void WatchEva(KerbalEVA __instance)
        {
            if (!Walkers.Contains(__instance)) Walkers.Add(__instance);
        }

        private static void ForgetEva(KerbalEVA __instance) => Walkers.Remove(__instance);

        private static void WatchCrew(Kerbal __instance)
        {
            if (!Crew.Contains(__instance)) Crew.Add(__instance);
        }

        private static void ForgetCrew(Kerbal __instance) => Crew.Remove(__instance);

        private static bool AllowScattering(Camera ___targetCamera) => AllowCapture(___targetCamera);

        private static bool AllowCapture(Camera __0)
        {
            if (__0 == null) return true;
            var target = __0.targetTexture;
            if (target == null) return true;
            for (int i = 0; i < Walkers.Count; i++)
            {
                var eva = Walkers[i];
                if (eva != null && eva.AvatarTexture == target && (__0 == eva.kerbalCam00 ||
                    __0 == eva.kerbalCam01 || __0 == eva.kerbalCamAtmos ||
                    __0 == eva.kerbalCamSkyBox || __0 == eva.kerbalPortraitCamera)) return false;
            }
            for (int i = 0; i < Crew.Count; i++)
            {
                var kerbal = Crew[i];
                if (kerbal != null && kerbal.avatarTexture == target && kerbal.kerbalCam == __0)
                    return false;
            }
            return true;
        }
    }
}
