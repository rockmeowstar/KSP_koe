using System;
using System.IO;
using System.Reflection;
using Firefly;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace Koe.Retooled
{
    public static class FireflyIntegration
    {
        public static void Initialize()
        {
            if (!RetooledOptions.Enabled("firefly-effects") ||
                Environment.GetEnvironmentVariable("KOE_FIREFLY_IDLE_DISABLE") == "1")
                return;
            new GameObject("KOE Retooled Firefly").AddComponent<FireflyIdleFix.Bootstrap>();
        }
    }
}

namespace Soe.Menu
{
    internal static class StartupOptions
    {
        internal const string FireflyEffects = "firefly-effects";

        internal static bool Enabled(string option)
        {
            return Koe.Retooled.RetooledOptions.Enabled(option);
        }
    }
}

namespace FireflyIdleFix
{
    public sealed partial class Bootstrap
    {
        private bool nativeDepth, portableDepth;

        private void Awake()
        {
            try
            {
                var firefly = typeof(AtmoFxModule).Assembly;
                string bundle = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/Firefly/Assets/fireflybundle.ksp");
                if ((!Koe.Retooled.RetooledRuntime.IsReviewedManagedAssembly(typeof(KSPUtil).Assembly) &&
                     !Koe.Retooled.RetooledRuntime.IsStableDistribution(typeof(KSPUtil).Assembly)) ||
                    GraphicsSettings.currentRenderPipeline != null ||
                    !Matches(firefly.Location, Firefly106Sha) || !Matches(bundle, BundleSha))
                {
                    Debug.LogWarning("[KOE Retooled Firefly] The game, renderer or effect assets differ from the reviewed inputs.");
                    Destroy(gameObject);
                    return;
                }

                Type manager = firefly.GetType("Firefly.CameraManager", true);
                var instance = manager.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
                if (instance == null)
                    throw new MissingMemberException("Firefly.CameraManager.Instance");

                FireflyBoundsMeshes.Bind();
                bool zero = Koe.Retooled.RetooledOptions.Enabled("Firefly.ZeroStrengthGate") &&
                    TryInstall("zero", harmony => BindZeroGate(harmony, manager));
                bool commands = Environment.GetEnvironmentVariable("KOE_FIREFLY_GLOBALS_DISABLE") != "1" &&
                    TryInstall("envelopes", harmony => EnvelopeCommands.Bind(harmony, manager, instance, true));
                bool trails = commands && Koe.Retooled.RetooledOptions.Enabled("Firefly.StockTrailGate") &&
                    TryInstall("stock-trails", StockTrailGate.Bind);
                gameObject.AddComponent<KerbalOverEngineering.FireflyPartialUnloadLifetime>();
                var remove = AccessTools.DeclaredMethod(typeof(AtmoFxModule), "RemoveVesselFx", new[] { typeof(bool) });
                var patches = remove == null ? null : Harmony.GetPatchInfo(remove);
                bool cleanup = patches != null && patches.Owners.Contains("koe.firefly.partial-unload-lifetime");
                string depthMode = Environment.GetEnvironmentVariable("KOE_RETOOLED_FIREFLY_NATIVE_DEPTH");
#if KOE_RETOOLED_STABLE_FIREFLY
                bool depthRequested = depthMode != "0";
#else
                bool depthRequested = depthMode == "1";
#endif
                if (depthRequested && Koe.Retooled.RetooledOptions.Enabled("rendering"))
                {
                    if (DepthLighting.SupportsUnixDepth())
                        TryInstall("portable-depth", harmony => portableDepth = DepthLighting.Bind(harmony, false));
                    else
                        TryInstall("native-depth", harmony => nativeDepth = NativeDepth.Bind(harmony));
                }
                if (portableDepth) StartCoroutine(DepthLighting.EndFrames());
                DontDestroyOnLoad(gameObject);
                Debug.Log("[KOE Retooled Firefly] zero=" + zero + " envelope reuse=" + commands +
                    " stock trails=" + trails + " partial unload cleanup=" + cleanup + " native depth=" + nativeDepth +
                    " portable depth=" + portableDepth);
            }
            catch (Exception error)
            {
                Debug.LogWarning("[KOE Retooled Firefly] Integration unavailable. " + error);
                Destroy(gameObject);
            }
        }

        private void Update()
        {
            if (portableDepth) DepthLighting.FrameStart();
        }

        private void OnDestroy()
        {
            if (portableDepth) DepthLighting.Stop();
            if (!nativeDepth) return;
            NativeDepth.Stop();
            Debug.Log("[KOE Retooled Firefly] depth scopes=" + NativeDepth.CountScopes() +
                " omissions=" + NativeDepth.CountOmissions());
        }

        private static bool TryInstall(string feature, Action<Harmony> install)
        {
            var harmony = new Harmony("koe.retooled.firefly." + feature);
            try
            {
                install(harmony);
                return true;
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(harmony.Id);
                Debug.LogWarning("[KOE Retooled Firefly] " + feature + " unavailable. " + error);
                return false;
            }
        }
    }
}
