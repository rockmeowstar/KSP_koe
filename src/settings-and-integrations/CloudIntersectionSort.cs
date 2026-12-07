using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using HarmonyLib;
using UnityEngine;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class CloudIntersectionSort : MonoBehaviour
    {
        private const string PatchId = "StockOverEngineering.Eve.IntersectionSort";
        internal static string UnavailableReason { get; private set; }

        private void Awake()
        {
            Harmony harmony = null;
            try
            {
                var renderer = AccessTools.TypeByName("Atmosphere.DeferredRaymarchedVolumetricCloudsRenderer");
                if (renderer == null)
                {
                    UnavailableReason = "Requires the EVE volumetric renderer.";
                    return;
                }
                string sha256;
                using (var sha = SHA256.Create())
                using (var stream = File.OpenRead(renderer.Assembly.Location))
                    sha256 = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
                if (sha256 != "fb7a3c0fbc5503927f44cdc5cc4af7f7160baad57cd46fbdfdfc22f37f556abc")
                    throw new NotSupportedException("The EVE intersection list's ownership has not been reviewed.");
                if (!StartupOptions.Enabled(StartupOptions.EveIntersectionSort)) return;
                var render = AccessTools.DeclaredMethod(renderer, "OnPreRender", Type.EmptyTypes);
                if (render == null || Harmony.GetPatchInfo(render) != null)
                    throw new NotSupportedException("A different EVE pre-render path is active.");
                harmony = new Harmony(PatchId);
                harmony.Patch(render, transpiler: new HarmonyMethod(typeof(CloudIntersectionSort), "Rewrite"));
                Debug.Log("[SOE EVE Sorting] Reuses the private intersection list.");
            }
            catch (Exception error)
            {
                if (harmony != null) harmony.UnpatchAll(PatchId);
                UnavailableReason = error.Message;
                if (StartupOptions.Enabled(StartupOptions.EveIntersectionSort))
                    Debug.LogWarning("[SOE EVE Sorting] " + error.Message);
            }
            finally
            {
                StartupOptions.Disarm(this);
            }
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var code = instructions.Select(instruction => new CodeInstruction(instruction)).ToList();
            var list = AccessTools.DeclaredField(original.DeclaringType, "intersections");
            int matches = 0;
            for (int i = 0; i + 2 < code.Count; i++)
            {
                var order = code[i].operand as MethodInfo;
                var materialize = code[i + 1].operand as MethodInfo;
                if (order == null || materialize == null || order.DeclaringType != typeof(Enumerable) ||
                    materialize.DeclaringType != typeof(Enumerable) || order.Name != "OrderBy" ||
                    materialize.Name != "ToList" || code[i + 2].opcode != OpCodes.Stfld ||
                    !Equals(code[i + 2].operand, list))
                    continue;
                Type[] args = order.GetGenericArguments();
                if (args.Length != 2 || args[1] != typeof(float) || !args[0].IsValueType ||
                    order.GetParameters().Length != 2 || materialize.ReturnType != list.FieldType ||
                    code[i + 1].labels.Count != 0 || code[i + 1].blocks.Count != 0)
                    throw new NotSupportedException("The EVE distance sort changed.");
                var selector = code.Take(i).LastOrDefault(instruction => instruction.opcode == OpCodes.Ldftn);
                var readDistance = selector == null ? null : selector.operand as MethodInfo;
                if (readDistance == null || Harmony.GetPatchInfo(readDistance) != null)
                    throw new NotSupportedException("The EVE distance selector is not the reviewed field read.");
                code[i].operand = typeof(CloudLayerOrderingKernel).GetMethod("Sort",
                    BindingFlags.Static | BindingFlags.NonPublic).MakeGenericMethod(args[0]);
                code[i + 1].opcode = OpCodes.Nop;
                code[i + 1].operand = null;
                matches++;
            }
            if (matches != 1) throw new NotSupportedException("Expected one private EVE intersection sort.");
            return code;
        }
    }
}
