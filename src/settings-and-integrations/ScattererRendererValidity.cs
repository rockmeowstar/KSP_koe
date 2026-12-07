using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class ScattererRendererValidity : MonoBehaviour
    {
        private const string PatchId = "StockOverEngineering.Scatterer.RendererValidity";
        private static FieldInfo nativePointer;
        internal static string UnavailableReason { get; private set; }

        private void Awake()
        {
            bool enabled = StartupOptions.Enabled(StartupOptions.ScattererRendererValidity);
            try
            {
                var assembly = AppDomain.CurrentDomain.GetAssemblies().SingleOrDefault(item =>
                    string.Equals(item.GetName().Name, "Scatterer", StringComparison.OrdinalIgnoreCase));
                var taa = assembly == null ? null : assembly.GetType("Scatterer.TemporalAntiAliasing", false);
                var update = taa == null ? null : AccessTools.DeclaredMethod(taa, "UpdateVesselRendererMotionModes", Type.EmptyTypes);
                if (update == null) throw new NotSupportedException("Requires a compatible Scatterer motion update.");
                if (!enabled) return;
                BindUnityObject();
                new Harmony(PatchId).Patch(update,
                    transpiler: new HarmonyMethod(typeof(ScattererRendererValidity), "Rewrite"));
                Debug.Log("[SOE Scatterer] Uses the verified Unity renderer liveness check.");
            }
            catch (Exception error)
            {
                UnavailableReason = error.Message;
                if (enabled)
                {
                    new Harmony(PatchId).UnpatchAll(PatchId);
                    Debug.LogWarning("[SOE Scatterer] Renderer liveness: " + error.Message);
                }
            }
            finally { StartupOptions.Disarm(this); }
        }

        internal static void BindUnityObject()
        {
            var obj = typeof(Object);
            nativePointer = AccessTools.DeclaredField(obj, "m_CachedPtr");
            var getter = AccessTools.DeclaredMethod(obj, "GetCachedPtr", Type.EmptyTypes);
            var nativeAlive = AccessTools.DeclaredMethod(obj, "IsNativeObjectAlive", new[] { obj });
            var compare = AccessTools.DeclaredMethod(obj, "CompareBaseObjects", new[] { obj, obj });
            var equality = AccessTools.DeclaredMethod(obj, "op_Equality", new[] { obj, obj });
            if (nativePointer == null || nativePointer.FieldType != typeof(IntPtr) ||
                new[] { getter, nativeAlive, compare, equality }.Any(method => method == null || Harmony.GetPatchInfo(method) != null))
                throw new NotSupportedException("Unity's object liveness implementation is unavailable or patched.");
            var get = PatchProcessor.GetOriginalInstructions(getter);
            var alive = PatchProcessor.GetOriginalInstructions(nativeAlive);
            var compareCode = PatchProcessor.GetOriginalInstructions(compare);
            var equalityCode = PatchProcessor.GetOriginalInstructions(equality);
            var zero = AccessTools.DeclaredField(typeof(IntPtr), "Zero");
            var nonzero = AccessTools.DeclaredMethod(typeof(IntPtr), "op_Inequality", new[] { typeof(IntPtr), typeof(IntPtr) });
            const string expectedCompare = "nop ldarg.0 ldnull ceq stloc.0 ldarg.1 ldnull ceq stloc.1 ldloc.1 ldloc.0 " +
                "and stloc.2 ldloc.2 brfalse.s ldc.i4.1 stloc.3 br.s ldloc.1 stloc.s ldloc.s brfalse.s ldarg.0 call ldc.i4.0 " +
                "ceq stloc.3 br.s ldloc.0 stloc.s ldloc.s brfalse.s ldarg.1 call ldc.i4.0 ceq stloc.3 br.s ldarg.0 ldarg.1 " +
                "ceq stloc.3 br.s ldloc.3 ret";
            if (get.Count != 7 || !Equals(get[2].operand, nativePointer) || get[2].opcode != OpCodes.Ldfld ||
                alive.Count != 9 || !alive[2].Calls(getter) || !Equals(alive[3].operand, zero) || !alive[4].Calls(nonzero) ||
                string.Join(" ", compareCode.Select(item => item.opcode.Name)) != expectedCompare ||
                compareCode.Count(item => item.Calls(nativeAlive)) != 2 ||
                compareCode.Count(item => item.opcode == OpCodes.Call || item.opcode == OpCodes.Callvirt) != 2 ||
                equalityCode.Count(item => item.opcode == OpCodes.Call || item.opcode == OpCodes.Callvirt) != 1 ||
                !equalityCode.Any(item => item.Calls(compare)))
                throw new NotSupportedException("Unity no longer uses the cached native pointer for null renderer comparisons.");
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> source, ILGenerator generator)
        {
            var code = source.Select(instruction => new CodeInstruction(instruction)).ToList();
            var equality = AccessTools.DeclaredMethod(typeof(Object), "op_Equality", new[] { typeof(Object), typeof(Object) });
            int index = code.FindIndex(item => item.Calls(equality));
            if (index < 2 || index + 1 >= code.Count || code.Count(item => item.Calls(equality)) != 1 ||
                code[index - 1].opcode != OpCodes.Ldnull || code[index - 2].opcode != OpCodes.Ldfld ||
                !(code[index - 2].operand is FieldInfo) || ((FieldInfo)code[index - 2].operand).FieldType != typeof(Renderer) ||
                code.Skip(index - 1).Take(2).Any(item => item.labels.Count != 0 || item.blocks.Count != 0))
                throw new NotSupportedException("Scatterer changed its renderer null check.");
            Label liveReference = generator.DefineLabel();
            Label joined = generator.DefineLabel();
            var readPointer = new CodeInstruction(OpCodes.Ldfld, nativePointer);
            readPointer.labels.Add(liveReference);
            code[index + 1].labels.Add(joined);
            code.RemoveRange(index - 1, 2);
            code.InsertRange(index - 1, new[] {
                new CodeInstruction(OpCodes.Dup), new CodeInstruction(OpCodes.Brtrue, liveReference),
                new CodeInstruction(OpCodes.Pop), new CodeInstruction(OpCodes.Ldc_I4_1),
                new CodeInstruction(OpCodes.Br, joined), readPointer, new CodeInstruction(OpCodes.Ldc_I4_0),
                new CodeInstruction(OpCodes.Conv_I), new CodeInstruction(OpCodes.Ceq)
            });
            return code;
        }
    }
}
