using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using KSP.UI;
using UnityEngine;
using Object = UnityEngine.Object;

namespace StockOverEngineering
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class FlightUiLifecycle : MonoBehaviour
    {
        const string Owner = "StockOverEngineering.Stock.FlightUiLifecycle";
        static int destroyed;

        void Awake()
        {
            var dependency = Path.Combine(KSPUtil.ApplicationRootPath, "GameData", "000_Harmony", "0Harmony.dll");
            try
            {
                Assembly.LoadFrom(dependency);
                Install();
                Debug.Log("[StockOverEngineering] flight-ui-lifecycle Installed");
                Application.quitting += Report;
            }
            catch (Exception error)
            {
                Debug.LogWarning("[StockOverEngineering] flight-ui-lifecycle unavailable: " + error.Message);
            }
            Destroy(this);
        }

        static void Install()
        {
#if KOE_RETOOLED
            if (!Koe.Retooled.RetooledRuntime.IsReviewedAssembly(typeof(UIMasterController).Assembly))
#else
            if (typeof(UIMasterController).Module.ModuleVersionId != new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba"))
#endif
                throw new NotSupportedException("UI scene cleanup has not been reviewed for this game assembly");
            var target = AccessTools.DeclaredMethod(typeof(UIMasterController), "OnSceneChange");
            if (target == null || Harmony.GetPatchInfo(target) != null)
                throw new NotSupportedException("UI scene cleanup unavailable or already patched");

            var harmony = new Harmony(Owner);
            try
            {
                harmony.Patch(target, transpiler: new HarmonyMethod(typeof(FlightUiLifecycle), "Rewrite"));
            }
            catch
            {
                harmony.UnpatchAll(Owner);
                throw;
            }
        }

        static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> source)
        {
            var deferred = AccessTools.DeclaredMethod(typeof(Object), "Destroy", new[] { typeof(Object) });
            var immediate = AccessTools.DeclaredMethod(typeof(FlightUiLifecycle), "DestroySceneUi");
            var code = new List<CodeInstruction>();
            int count = 0;
            foreach (var instruction in source)
            {
                var copy = new CodeInstruction(instruction);
                if (copy.Calls(deferred))
                {
                    copy.opcode = OpCodes.Call;
                    copy.operand = immediate;
                    count++;
                }
                code.Add(copy);
            }
            if (count != 2)
                throw new NotSupportedException("Expected tooltip and canvas destruction in the scene-change callback");
            return code;
        }

        static void DestroySceneUi(Object value)
        {
            if (value == null) return;
            Object.DestroyImmediate(value);
            destroyed++;
        }

        static void Report()
        {
            Debug.Log("[StockOverEngineering] flight-ui-lifecycle destroyed=" + destroyed);
        }
    }
}
