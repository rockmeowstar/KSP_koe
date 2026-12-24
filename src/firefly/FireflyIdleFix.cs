using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.IO;
using Firefly;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

[assembly: AssemblyTitle("StockOverEngineering Firefly Runtime")]
[assembly: AssemblyVersion("1.2.0.0")]
namespace FireflyIdleFix
{
    // AI-generated comment: Nonpositive strength is clamped to zero by glow; both geometry passes return.
    public sealed partial class Bootstrap : MonoBehaviour
    {
        const string BundleSha = "abe1db2b133decab1c879ac03660dee919b3e245b6c659883a0ddd527ce6be28";
        const string Firefly106Sha = "91e11e3fbc41c3e56cf40745e1af7360811cf1892cf18d3bda8e4db3b9eb35ba";
        static readonly ConditionalWeakTable<AtmoFxModule, State> states = new ConditionalWeakTable<AtmoFxModule, State>();
        static PropertyInfo managerInstance;
        static MethodInfo addBuffer, removeBuffer;
        static long skipped, active;
        static bool failed;
#if !KOE_RETOOLED
        bool depthInstalled;
        bool nativeDepthInstalled;
#endif
        sealed class State
        {
            public Camera Camera;
            public CommandBuffer Buffer;
            public bool CameraEnabled;
            public object Manager;
        }

        static bool Matches(string path, string expected)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(path))
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant() == expected;
        }

#if !KOE_RETOOLED
        public void Awake()
        {
            bool effects = Soe.Menu.StartupOptions.Enabled(Soe.Menu.StartupOptions.FireflyEffects);
            bool zero = Soe.Menu.StartupOptions.Enabled("Firefly.ZeroStrengthGate");
            bool depth = Soe.Menu.StartupOptions.Enabled("Firefly.DepthLighting");
            bool depthBudget = Soe.Menu.StartupOptions.Enabled("Firefly.DepthBudget");
            bool nativeDepth = Soe.Menu.StartupOptions.Enabled("Firefly.NativeDepth") ||
                effects && Soe.Menu.StartupOptions.Enabled("rendering");
            bool globals = effects || Soe.Menu.StartupOptions.Enabled("Firefly.GlobalCommandDedup");
            bool atomic = Soe.Menu.StartupOptions.Enabled("Firefly.AtomicCalls");
            if (!zero && !depth && !depthBudget && !nativeDepth && !globals && !atomic)
            {
                Destroy(this);
                return;
            }

            if (Environment.GetEnvironmentVariable("KOE_FIREFLY_IDLE_DISABLE") == "1")
            {
                Destroy(this);
                return;
            }

            bool passExperiment = globals && Environment.GetEnvironmentVariable("KOE_FIREFLY_PASS_CULL") == "1";
#if KOE_FIREFLY_106_OPTIMIZED
            passExperiment |= effects;
#endif
            if (passExperiment && !Matches(typeof(AtmoFxModule).Assembly.Location, Firefly106Sha))
            {
                Debug.LogWarning("[KOE Firefly] Pass selection requires the reviewed Firefly 1.0.6 binary.");
                passExperiment = false;
            }
            bool sharedGlobals = globals && !passExperiment && EnvelopeGlobalDedup.Bind();
            if (effects) FireflyBoundsMeshes.Bind();
            if (!zero && !depth && !depthBudget && !nativeDepth && !passExperiment && !atomic)
            {
                Debug.Log("[KOE Firefly] Global command reuse=" + sharedGlobals);
                Destroy(this);
                return;
            }

            var harmony = new Harmony("soe.firefly.port");
            try
            {
                string root = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/Firefly");
                if (!Matches(Path.Combine(root, "Assets/fireflybundle.ksp"), BundleSha))
                    throw new NotSupportedException("Firefly shaders require a separate rendering review");
                Type manager = typeof(AtmoFxModule).Assembly.GetType("Firefly.CameraManager", true);
                if (zero)
                    BindZeroGate(harmony, manager);

                if (atomic && !zero && !sharedGlobals && !passExperiment)
                    AtomicCalls.Bind(harmony);
                if (passExperiment)
                {
                    EnvelopeCommands.Bind(harmony, manager, manager.GetProperty("Instance"), true);
                    StockTrailGate.Bind(harmony);
                }
                nativeDepthInstalled = nativeDepth && NativeDepth.Bind(harmony);
                bool unixDepth = nativeDepth && DepthLighting.SupportsUnixDepth() &&
                    Environment.GetEnvironmentVariable("KOE_UNIX_FIREFLY_DEPTH") == "1" &&
                    Matches(typeof(AtmoFxModule).Assembly.Location, Firefly106Sha);
                depthInstalled = !nativeDepthInstalled && ((!nativeDepth && (depth || depthBudget)) || unixDepth) &&
                    DepthLighting.Bind(harmony, depthBudget);
                if (depthInstalled)
                    StartCoroutine(DepthLighting.EndFrames());
                DontDestroyOnLoad(gameObject);
                Debug.Log("[SOE Firefly] zero=" + zero + " depth=" + depthInstalled + " globals=" +
                    sharedGlobals + " experimentalPasses=" + passExperiment);
            }
            catch (Exception ex)
            {
                harmony.UnpatchAll(harmony.Id);
                Debug.LogError("[FireflyIdleFix] Disabled: " + ex);
                Destroy(this);
            }
        }
#endif

        private static void BindZeroGate(Harmony harmony, Type manager)
        {
            managerInstance = manager.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
            var signature = new[] { typeof(CameraEvent), typeof(CommandBuffer) };
            addBuffer = AccessTools.Method(manager, "AddCommandBuffer", signature);
            removeBuffer = AccessTools.Method(manager, "RemoveCommandBuffer", signature);
            if (managerInstance == null || addBuffer == null || removeBuffer == null)
                throw new MissingMemberException("Firefly.CameraManager command buffer contract changed.");
            harmony.Patch(AccessTools.Method(typeof(AtmoFxModule), "UpdateMaterialProperties"),
                transpiler: new HarmonyMethod(typeof(Bootstrap), "InsertGate"));
            harmony.Patch(AccessTools.Method(typeof(AtmoFxModule), "DestroyCommandBuffer"),
                prefix: new HarmonyMethod(typeof(Bootstrap), "Destroying"));
        }

        static IEnumerable<CodeInstruction> InsertGate(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var code = instructions.ToList();
            var strength = AccessTools.Method(typeof(AtmoFxModule), "GetEntryStrength");
            if (code.Count < 4 || code[0].opcode != OpCodes.Ldarg_0 || !code[1].Calls(strength) || code[2].opcode != OpCodes.Stloc_0)
                throw new NotSupportedException("Cannot find Firefly's expected strength calculation; using its original method.");
            Label resume = generator.DefineLabel();
            code[3].labels.Add(resume);
            code.InsertRange(
                3,
                new[] {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldloc_0),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(Bootstrap), "ZeroOutput")),
                new CodeInstruction(OpCodes.Brfalse, resume),
                new CodeInstruction(OpCodes.Ret)
            }
            );
            return code;
        }

        static void Restore(AtmoFxModule module)
        {
            State s;
            if (!states.TryGetValue(module, out s))
                return;
            states.Remove(module);
            try
            {
                addBuffer.Invoke(s.Manager, new object[] { CameraEvent.AfterForwardAlpha, s.Buffer });
            }
            finally
            {
                if (s.Camera != null)
                    s.Camera.enabled = s.CameraEnabled;
            }

            Debug.Log("[FireflyIdleFix] Restored rendering");
        }

        static bool ZeroOutput(AtmoFxModule module, float strength)
        {
            try
            {
                var fx = module.fxVessel;
                if (failed
                    || !module.isLoaded
                    || fx == null
                    || module.OverridePhysics
                    || !(strength <= 0f)
                    || fx.airstreamCamera == null
                    || fx.commandBuffer == null
                    || fx.material == null
                    || fx.material.shader == null
                    || fx.material.shader.name != "Firefly/Firefly")
                {
                    Restore(module);
                    active++;
                    return false;
                }

                // AI-generated comment: Residual particles keep sampling the depth camera until their natural expiry.
                if (fx.hasParticles)
                {
                    if (!fx.areParticlesKilled)
                    {
                        Restore(module);
                        active++;
                        return false;
                    }

                    foreach (var p in fx.allParticles.Values)
                        if (p.system != null && p.system.IsAlive(true))
                        {
                            Restore(module);
                            active++;
                            return false;
                        }
                }

                State s;
                if (!states.TryGetValue(module, out s))
                {
                    object manager = managerInstance.GetValue(null, null);
                    if (manager == null || FlightCamera.fetch == null || FlightCamera.fetch.mainCamera == null
#if KOE_RETOOLED
                        || !fx.material.shader.isSupported || GraphicsSettings.currentRenderPipeline != null
#endif
                        )
                        return false;
                    s = new State
                    {
                        Camera = fx.airstreamCamera,
                        CameraEnabled = fx.airstreamCamera.enabled,
                        Buffer = fx.commandBuffer,
                        Manager = manager
                    };
                    states.Add(module, s);
                    removeBuffer.Invoke(manager, new object[] { CameraEvent.AfterForwardAlpha, s.Buffer });
                    s.Camera.enabled = false;
                    Debug.Log("[FireflyIdleFix] Suspended zero-output rendering");
                }

                skipped++;
                return true;
            }
            catch (Exception ex)
            {
                failed = true;
                try
                {
                    Restore(module);
                }
                catch
                {
                }

                Debug.LogError("[FireflyIdleFix] Original path restored after error: " + ex);
                return false;
            }
        }

        // AI-generated comment: Reload disposes/replaces the buffer but can reuse the camera. Do not reattach a dying buffer.
        static void Destroying(AtmoFxModule __instance)
        {
            State s;
            if (!states.TryGetValue(__instance, out s))
                return;
            if (s.Camera != null)
                s.Camera.enabled = s.CameraEnabled;
            states.Remove(__instance);
        }

        public void OnApplicationQuit()
        {
            Debug.Log("[FireflyIdleFix] Counters: zero-output=" + skipped + " original=" + active);
        }

#if !KOE_RETOOLED
        public void LateUpdate()
        {
            if (depthInstalled) DepthLighting.FrameStart();
        }

        public void OnDestroy()
        {
            if (depthInstalled) DepthLighting.Stop();
            if (nativeDepthInstalled) NativeDepth.Stop();
        }
#endif
    }
}
