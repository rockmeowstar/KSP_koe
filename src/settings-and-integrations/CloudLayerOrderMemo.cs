using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using CloudLoopFix;
using HarmonyLib;
using UnityEngine;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class CloudLayerOrderMemo : MonoBehaviour
    {
        private const string PatchId = "StockOverEngineering.Eve.RenderLayerOrder";
        private static bool reuseOrder, reuseMatrices;
        internal static string UnavailableReason { get; private set; }
        internal static string MatrixUnavailableReason { get; private set; }

        private void Awake()
        {
            Harmony harmony = null;
            try
            {
                var renderer = AccessTools.TypeByName("Atmosphere.DeferredRaymarchedVolumetricCloudsRenderer");
                if (renderer == null)
                {
                    UnavailableReason = "Requires the EVE volumetric renderer.";
                    MatrixUnavailableReason = UnavailableReason;
                    return;
                }
                reuseOrder = StartupOptions.Enabled(StartupOptions.EveRenderLayerOrder);
                reuseMatrices = StartupOptions.Enabled(StartupOptions.EveMaterialMatrices);
                if (!reuseOrder && !reuseMatrices) return;
                string fingerprint;
                using (var sha = SHA256.Create())
                using (var stream = File.OpenRead(renderer.Assembly.Location))
                    fingerprint = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (fingerprint != "fb7a3c0fbc5503927f44cdc5cc4af7f7160baad57cd46fbdfdfc22f37f556abc")
                    throw new NotSupportedException("EVE render-layer ownership has not been reviewed.");
                var draw = AccessTools.DeclaredMethod(renderer, "HandleRenderingCommands");
                if (draw == null || Harmony.GetPatchInfo(draw) != null)
                    throw new NotSupportedException("A different EVE render-command path is active.");
                harmony = new Harmony(PatchId);
                harmony.Patch(draw, transpiler: new HarmonyMethod(typeof(CloudLayerOrderMemo), "RewriteSelected"));
                if (reuseOrder && UnavailableReason == null)
                    Debug.Log("[SOE EVE Layer Order] Reuses matching layer priority lists.");
                if (reuseMatrices && MatrixUnavailableReason == null)
                    Debug.Log("[SOE EVE Material Matrices] Reuses the camera matrix within one material setup.");
            }
            catch (Exception error)
            {
                if (harmony != null) harmony.UnpatchAll(PatchId);
                UnavailableReason = error.Message;
                MatrixUnavailableReason = UnavailableReason;
                Debug.LogWarning("[SOE EVE Layer Order] " + error.Message);
            }
            finally
            {
                StartupOptions.Disarm(this);
            }
        }

        private static IEnumerable<CodeInstruction> RewriteSelected(IEnumerable<CodeInstruction> input, ILGenerator generator)
        {
            var code = input.ToList();
            if (reuseOrder)
            {
                try
                {
                    code = Rewrite(code).ToList();
                    UnavailableReason = null;
                }
                catch (NotSupportedException error)
                {
                    UnavailableReason = error.Message;
                    Debug.LogWarning("[SOE EVE Layer Order] " + error.Message);
                }
            }
            if (reuseMatrices)
            {
                try
                {
                    code = CloudMaterialMatrices.Rewrite(code, generator).ToList();
                    MatrixUnavailableReason = null;
                }
                catch (NotSupportedException error)
                {
                    MatrixUnavailableReason = error.Message;
                    Debug.LogWarning("[SOE EVE Material Matrices] " + error.Message);
                }
            }
            return code;
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.Select(instruction => new CodeInstruction(instruction)).ToList();
            int sites = 0;
            for (int i = 0; i + 1 < code.Count; i++)
            {
                var sort = code[i].operand as MethodInfo;
                var list = code[i + 1].operand as MethodInfo;
                if (sort == null || list == null || sort.DeclaringType != typeof(Enumerable) || sort.Name != "OrderBy" ||
                    list.DeclaringType != typeof(Enumerable) || list.Name != "ToList")
                    continue;
                var types = sort.GetGenericArguments();
                if (types.Length != 2 || types[0].FullName != "Atmosphere.CloudsRaymarchedVolume" ||
                    types[1] != typeof(float) || sort.GetParameters().Length != 2 ||
                    !Equals(list.ReturnType, typeof(List<>).MakeGenericType(types[0])) ||
                    code[i + 1].labels.Count != 0 || code[i + 1].blocks.Count != 0)
                    throw new NotSupportedException("EVE render-layer ordering has changed.");
                code[i].operand = typeof(LayerOrder<>).MakeGenericType(types[0]).GetMethod("Sort");
                code[i + 1].opcode = OpCodes.Nop;
                code[i + 1].operand = null;
                sites++;
            }
            if (sites != 1) throw new NotSupportedException("Expected one EVE render-layer sort.");
            return code;
        }
    }
}
