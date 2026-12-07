using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using HarmonyLib;
using UnityEngine;
#if KOE_WATERFALL_DISPATCH_EARLY_OUT
using Soe.Menu;
#endif

namespace WaterfallWork
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class WaterfallPerformance : MonoBehaviour
    {
#if KOE_WATERFALL_DISPATCH_EARLY_OUT
        private const string PatchOwner = "koe.waterfall.dispatch-early-out";
        private const string BatchOwner = "koe.waterfall.material-batch";

        private void Awake()
        {
            try
            {
                if (!StartupOptions.Enabled(StartupOptions.WaterfallEffects)) return;
                var effect = AccessTools.TypeByName("Waterfall.WaterfallEffect");
                if (effect == null) return;
                var integrator = effect.Assembly.GetType("Waterfall.EffectIntegrator", false);
                var update = AccessTools.DeclaredMethod(effect, "Update", new[] { typeof(ulong).MakeByRefType() });
                var dispatch = effect.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
                    .SingleOrDefault(method => method.Name == "UpdateIntegratorArray" && method.IsGenericMethodDefinition);
                if (integrator == null || update == null || dispatch == null) return;
                dispatch = dispatch.MakeGenericMethod(integrator);
                if (!CompatibleOwners(update) || !CompatibleOwners(dispatch)) return;

                SkipEmptyDirectList(PatchProcessor.GetOriginalInstructions(update));
                SkipEmptyDisabledSet(PatchProcessor.GetOriginalInstructions(dispatch));
                var harmony = new Harmony(PatchOwner);
                InstallAfterBatch(harmony, update, "SkipEmptyDirectList");
                InstallAfterBatch(harmony, dispatch, "SkipEmptyDisabledSet");
                Debug.Log("[KOE Waterfall] Skips empty direct modifiers and empty disabled-transform lookups.");
            }
            catch (Exception error)
            {
                new Harmony(PatchOwner).UnpatchAll(PatchOwner);
                Debug.LogWarning("[KOE Waterfall] Dispatch early exits unavailable: " + error.Message);
            }
            finally
            {
                Destroy(this);
            }
        }

        private static bool CompatibleOwners(MethodBase method)
        {
            var installed = Harmony.GetPatchInfo(method);
            return installed == null || installed.Owners.All(owner => owner == BatchOwner);
        }

        private static void InstallAfterBatch(Harmony harmony, MethodInfo method, string name)
        {
            var transpiler = new HarmonyMethod(typeof(WaterfallPerformance), name) { priority = Priority.Last };
            harmony.Patch(method, transpiler: transpiler);
        }
#else
        private const string PatchOwner = "soe.waterfall.modifier-performance";
        private const string VerifiedWaterfall =
            "E68EC4B2CD7F65637A815B782F729BA7395ED78A2CDE19DFD2D819E9A9913F0D";

        private void Awake()
        {
            try
            {
                var integrator = AccessTools.TypeByName("Waterfall.EffectIntegrator_Float");
                if (integrator == null || !Matches(integrator.Assembly)) return;
                var harmony = new Harmony(PatchOwner);
                var effect = integrator.Assembly.GetType("Waterfall.WaterfallEffect", true);
                var effectIntegrator = integrator.Assembly.GetType("Waterfall.EffectIntegrator", true);
                Install(harmony, AccessTools.DeclaredMethod(integrator, "Update", Type.EmptyTypes), "CopyFloatInitialValues");
                var vectorIntegrator = integrator.Assembly.GetType("Waterfall.EffectIntegrator_Vector3", true);
                var colorIntegrator = integrator.Assembly.GetType("Waterfall.EffectIntegrator_Color", true);
                Install(harmony, AccessTools.DeclaredMethod(vectorIntegrator, "Update", Type.EmptyTypes), "CopyVectorInitialValues");
                Install(harmony, AccessTools.DeclaredMethod(colorIntegrator, "Update", Type.EmptyTypes), "CopyColorInitialValues");
                Install(harmony, AccessTools.DeclaredMethod(integrator, "Update", Type.EmptyTypes), "IntegrateOneFloat");
                Install(harmony, AccessTools.DeclaredMethod(effect, "Update", new[] { typeof(ulong).MakeByRefType() }), "SkipEmptyDirectList");
                var dispatch = effect.GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
                    .Single(method => method.Name == "UpdateIntegratorArray" && method.IsGenericMethodDefinition);
                Install(harmony, dispatch.MakeGenericMethod(effectIntegrator), "SkipEmptyDisabledSet");
            }
            catch (Exception error)
            {
                Debug.LogException(error);
            }
            finally
            {
                Destroy(this);
            }
        }

        private static void Install(Harmony harmony, MethodInfo method, string transpiler)
        {
            try
            {
                harmony.Patch(method, transpiler: new HarmonyMethod(typeof(WaterfallPerformance), transpiler));
                Debug.Log("[SOE Waterfall Performance] " + transpiler + " installed");
            }
            catch (Exception error)
            {
                Debug.LogError("[SOE Waterfall Performance] " + transpiler + " failed: " + error);
            }
        }

        private static bool Matches(Assembly assembly)
        {
            using (var stream = File.OpenRead(assembly.Location))
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "") == VerifiedWaterfall;
        }

        private static IEnumerable<CodeInstruction> CopyFloatInitialValues(IEnumerable<CodeInstruction> instructions)
        {
            return ReplaceCopy(instructions, AccessTools.DeclaredMethod(typeof(FloatInitialCopy), "Copy"));
        }

        private static IEnumerable<CodeInstruction> CopyVectorInitialValues(IEnumerable<CodeInstruction> instructions)
        {
            return ReplaceCopy(instructions, ValueCopy(typeof(Vector3)));
        }

        private static IEnumerable<CodeInstruction> CopyColorInitialValues(IEnumerable<CodeInstruction> instructions)
        {
            return ReplaceCopy(instructions, ValueCopy(typeof(Color)));
        }

        private static MethodInfo ValueCopy(Type item)
        {
            return AccessTools.DeclaredMethod(typeof(WaterfallNumericKernels), "CopyInitialValues").MakeGenericMethod(item);
        }

        private static IEnumerable<CodeInstruction> ReplaceCopy(IEnumerable<CodeInstruction> instructions, MethodInfo replacement)
        {
            var source = AccessTools.DeclaredMethod(typeof(Array), "Copy", new[] { typeof(Array), typeof(Array), typeof(int) });
            var code = instructions.ToList();
            code.Single(instruction => instruction.Calls(source)).operand = replacement;
            return code;
        }

        private static IEnumerable<CodeInstruction> IntegrateOneFloat(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var call = code.Single(instruction =>
            {
                var method = instruction.operand as MethodInfo;
                return instruction.opcode == OpCodes.Call && method != null &&
                    method.Name == "Integrate" && method.DeclaringType.FullName == "Waterfall.EffectIntegrator" &&
                    method.GetParameters().Select(parameter => parameter.ParameterType.FullName)
                        .SequenceEqual(new[] { "Waterfall.EffectModifierMode", typeof(float[]).FullName, typeof(float[]).FullName });
            });
            call.operand = AccessTools.DeclaredMethod(typeof(WaterfallNumericKernels), "IntegrateScalars");
            return code;
        }
#endif

        private static IEnumerable<CodeInstruction> SkipEmptyDisabledSet(IEnumerable<CodeInstruction> instructions)
        {
            var contains = AccessTools.DeclaredMethod(typeof(HashSet<string>), "Contains", new[] { typeof(string) });
            var code = instructions.ToList();
            var call = code.Single(instruction => instruction.Calls(contains));
            call.opcode = OpCodes.Call;
            call.operand = AccessTools.DeclaredMethod(typeof(WaterfallLoopKernels), "ContainsDisabledTransform");
            return code;
        }

        private static IEnumerable<CodeInstruction> SkipEmptyDirectList(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            int enumerate = Enumerable.Range(0, code.Count).Single(index =>
            {
                var call = code[index].operand as MethodInfo;
                return code[index].opcode == OpCodes.Callvirt && call != null && call.Name == "GetEnumerator" &&
                    call.DeclaringType.IsGenericType && call.DeclaringType.GetGenericTypeDefinition() == typeof(List<>) &&
                    call.DeclaringType.GetGenericArguments()[0].FullName == "Waterfall.DirectModifier";
            });
            int start = enumerate - 2;
            if (start < 0) throw new InvalidOperationException("Direct modifier list access changed");
            var listField = code[start + 1].operand as FieldInfo;
            if (code[start].opcode != OpCodes.Ldarg_0 || code[start + 1].opcode != OpCodes.Ldfld ||
                listField == null || listField.Name != "directModifiers" ||
                code[start].blocks.Count != 0 || code[start + 1].blocks.Count != 0)
                throw new InvalidOperationException("Direct modifier list access changed");
            var leave = code.Skip(enumerate + 1).First(instruction =>
                instruction.opcode == OpCodes.Leave || instruction.opcode == OpCodes.Leave_S);
            var target = (Label)leave.operand;
            int resume = code.FindIndex(instruction => instruction.labels.Contains(target));
            int exit = code.IndexOf(leave);
            if (exit <= enumerate || resume <= exit + 1 || code[resume - 1].opcode != OpCodes.Endfinally)
                throw new InvalidOperationException("Direct modifier enumeration cleanup changed");
            var count = AccessTools.PropertyGetter(listField.FieldType, "Count");
            var first = new CodeInstruction(OpCodes.Ldarg_0);
            first.labels.AddRange(code[start].labels);
            code[start].labels.Clear();
            code.InsertRange(start, new[] {
                first,
                new CodeInstruction(OpCodes.Ldfld, listField),
                new CodeInstruction(OpCodes.Callvirt, count),
                new CodeInstruction(OpCodes.Brfalse, target)
            });
            return code;
        }
    }
}
