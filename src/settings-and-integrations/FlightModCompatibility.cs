using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class FlightModCompatibility : MonoBehaviour
    {
        private const string FarOwner = "koe.far.vector-normalization";
        private static readonly MethodInfo StockNormalize = AccessTools.PropertyGetter(typeof(Vector3), "normalized");
        private static readonly MethodInfo FastNormalize =
            AccessTools.DeclaredMethod(typeof(FlightModCompatibility), "Normalize");
        internal static bool FarAvailable { get; private set; }
        internal static bool WaterfallAvailable { get; private set; }

#if KOE_RETOOLED
        public static void Initialize()
        {
            BindFar();
            var workerLifetime = new GameObject("KOE Retooled FAR Worker Lifetime");
            workerLifetime.AddComponent<FarWorkerLifetime>();
            new GameObject("KOE Retooled FAR Voxel Pool").AddComponent<Soe.FarVoxelPool.Bootstrap>();
        }
#else
        private void Awake()
        {
            if (StartupOptions.FarInstalled) BindFar();
            if (StartupOptions.WaterfallInstalled) BindWaterfall();
            Destroy(this);
        }

        private static void BindWaterfall()
        {
            try
            {
                var path = Path.Combine(StartupOptions.DataDirectory, "Payloads", "WaterfallMaterialBatchRuntime.dll.bin");
                var type = Assembly.LoadFrom(path).GetType("WaterfallWork.WaterfallCompatibility", true);
                type.GetMethod("Initialize").Invoke(null, null);
                WaterfallAvailable = (bool)type.GetProperty("Available").GetValue(null, null);
            }
            catch (Exception error)
            {
                Debug.LogWarning("[KOE Waterfall] Could not load integration: " + error);
            }
        }
#endif

        private static void BindFar()
        {
            var harmony = new Harmony(FarOwner);
            try
            {
                var assembly = AppDomain.CurrentDomain.GetAssemblies()
                    .First(item => item.GetName().Name == "FerramAerospaceResearch");
                if (assembly.GetType("FerramAerospaceResearch.SoePerformanceOptions", false) != null)
                {
                    FarAvailable = true;
                    return;
                }
                var section = assembly.GetType("FerramAerospaceResearch.FARAeroComponents.FARAeroSection", true);
                var context = section.GetNestedType("IForceContext", BindingFlags.Public | BindingFlags.NonPublic);
                if (context == null) throw new MissingMemberException(section.FullName, "IForceContext");
                var scalar = typeof(float);
                var method = AccessTools.DeclaredMethod(section, "CalculateAeroForces",
                    new[] { scalar, scalar, scalar, scalar, context });
                if (method == null) throw new MissingMethodException(section.FullName, "CalculateAeroForces");
                RewriteNormalization(PatchProcessor.GetOriginalInstructions(method));
#if KOE_RETOOLED
                if (Koe.Retooled.RetooledOptions.Enabled("far-aerodynamics"))
#else
                if (StartupOptions.Enabled("far-aerodynamics"))
#endif
                {
                    harmony.Patch(method, transpiler: new HarmonyMethod(typeof(FlightModCompatibility), "RewriteNormalization"));
                    FarForceKernels.Install(assembly);
                    Debug.Log("[KOE FAR] Flight and prediction normalization hooks installed.");
                }
                FarAvailable = true;
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(FarOwner);
                Debug.LogWarning("[KOE FAR] Aerodynamic calculation unchanged: " + error.Message);
            }
        }

        private static List<CodeInstruction> RewriteNormalization(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            int count = 0;
            foreach (var instruction in code)
            {
                if (instruction.opcode != OpCodes.Call || !instruction.Calls(StockNormalize)) continue;
                instruction.operand = FastNormalize;
                count++;
            }
            if (count != 2)
                throw new InvalidOperationException("Unexpected FAR section normalization sites: " + count);
            return code;
        }

        private static Vector3 Normalize(ref Vector3 vector)
        {
            return FarForceAtoms.Normalize(vector);
        }
    }
}
