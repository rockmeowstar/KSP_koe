using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace EveCurveBakeFix
{
    public static class EveCurveKernel
    {
        const string Id = "local.kerbaloverengineering.eve-curve-bake";
        static MethodInfo target, clone;
        static FieldInfo resolution, input, output;
        static int mode, rejected;
        static bool active;
        static int compatible = 1;
        static MethodInfo[] critical;
        static Action<string, string> emit;
        static readonly ConcurrentBag<Color[]> buffers = new ConcurrentBag<Color[]>();
        public static long Columns, Checks, Mismatches, Fallback, RemovedLerps, OriginalTicks, FastTicks;
        public struct ColumnState
        {
            public long Start;
            public Color[] Oracle, Output;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        public static void OriginalColumn(object instance, int x)
        {
            throw new NotImplementedException("Reverse patch not installed");
        }

        public static MethodInfo Target
        {
            get
            {
                return target;
            }
        }

        public static void Apply(Assembly assembly, int selectedMode, Action<string, string> report, bool profileBake = true)
        {
            if (active)
                throw new InvalidOperationException("Curve experiment already initialized");
            if (selectedMode < 1 || selectedMode > 3)
                throw new ArgumentOutOfRangeException("selectedMode");
            var volume = assembly.GetType("Atmosphere.CloudsRaymarchedVolume", true);
            var closure = volume.GetNestedTypes(BindingFlags.NonPublic | BindingFlags.Public)
                .Single(t => AccessTools.DeclaredMethod(t, "<BakeCurvesTexture>b__0") != null);
            target = AccessTools.DeclaredMethod(closure, "<BakeCurvesTexture>b__0");
            var body = target.GetMethodBody();
            if (target.IsStatic || target.ReturnType != typeof(void) || target.GetParameters().Length != 1
                || target.GetParameters()[0].ParameterType != typeof(int) || body.ExceptionHandlingClauses.Count != 0)
                throw new NotSupportedException("Cannot find the interpolation calls expected in EVE's curve-column baker.");
            var methods = new List<MethodInfo>();
            foreach (var getter in new[]
            {
                assembly.GetType("Atmosphere.CloudType", true).GetProperty("NoiseEdgeHardness").GetGetMethod(),
                assembly.GetType("Atmosphere.CloudType", true).GetProperty("Density").GetGetMethod()
            }

            )
            {
                var bytes = getter.GetMethodBody().GetILAsByteArray();
                if (bytes.Length != 7 || bytes[0] != 2 || bytes[1] != 0x7b || bytes[6] != 0x2a || Harmony.GetPatchInfo(getter) != null)
                    throw new NotSupportedException("Curve getter is not unmodified field access");
                methods.Add(getter);
            }

            foreach (var name in new[]
            {
                "Lerp",
                "Clamp01",
                "Max"
            }

            )
            {
                var args = name == "Lerp" ? new[]
                {
                    typeof(float),
                    typeof(float),
                    typeof(float)
                }

                : name == "Max" ? new[]
                {
                    typeof(float),
                    typeof(float)
                }

                : new[]
                {
                    typeof(float)
                };
                var method = typeof(Mathf).GetMethod(name, args);
                if (Harmony.GetPatchInfo(method) != null)
                    throw new NotSupportedException("Mathf is already patched");
                methods.Add(method);
            }

            critical = methods.ToArray();
            if (Harmony.GetPatchInfo(target) != null)
                throw new NotSupportedException("Curve column is already patched");
            resolution = AccessTools.Field(closure, "resolution");
            input = AccessTools.Field(closure, "curvesColors");
            output = AccessTools.Field(closure, "accumulatedVerticalCoverageColors");
            if (resolution == null
                || resolution.FieldType != typeof(int)
                || input == null
                || input.FieldType != typeof(Color[])
                || output == null
                || output.FieldType != typeof(Color[]))
                throw new NotSupportedException("EVE's curve baker must expose a resolution and two Color[] fields.");
            clone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);
            if (selectedMode != 1)
            {
                var validation = new DynamicMethod("KOE_ValidateCurveHoist", typeof(void), Type.EmptyTypes).GetILGenerator();
                Transpile(PatchProcessor.GetOriginalInstructions(target, validation), validation).ToList();
            }
            mode = selectedMode;
            emit = report;
            var harmony = new Harmony(Id);
            try
            {
                harmony.CreateReversePatcher(target, new HarmonyMethod(typeof(EveCurveKernel), "OriginalColumn")).Patch(HarmonyReversePatchType.Original);
                harmony.Patch(
                    target,
                    new HarmonyMethod(typeof(EveCurveKernel), "Begin"),
                    new HarmonyMethod(typeof(EveCurveKernel), "End"),
                    selectedMode == 1 ? null : new HarmonyMethod(typeof(EveCurveKernel), "Transpile")
                );
                if (profileBake)
                    harmony.Patch(
                        AccessTools.DeclaredMethod(volume, "BakeCurvesTexture"),
                        new HarmonyMethod(typeof(EveCurveKernel), "BakeBegin"),
                        null,
                        null,
                        new HarmonyMethod(typeof(EveCurveKernel), "BakeEnd")
                    );
                active = true;
            }
            catch
            {
                harmony.UnpatchAll(Id);
                throw;
            }
        }

        public static bool Begin(object __instance, int x, out ColumnState __state)
        {
            __state = new ColumnState();
            var colors = (Color[])input.GetValue(__instance);
            var result = (Color[])output.GetValue(__instance);
            if (Interlocked.CompareExchange(ref rejected, 0, 0) != 0
                || Interlocked.CompareExchange(ref compatible, 0, 0) == 0
                || (int)resolution.GetValue(__instance) != 128
                || x < 0
                || x >= 128
                || colors == null
                || colors.Length < 16384
                || result == null
                || result.Length < 16384)
            {
                Interlocked.Increment(ref Fallback);
                OriginalColumn(__instance, x);
                return false;
            }

            Interlocked.Increment(ref Columns);
            if (mode == 2)
            {
                Color[] oracle;
                if (!buffers.TryTake(out oracle))
                    oracle = new Color[16384];
                var other = clone.Invoke(__instance, null);
                output.SetValue(other, oracle);
                long start = Stopwatch.GetTimestamp();
                OriginalColumn(other, x);
                Interlocked.Add(ref OriginalTicks, Stopwatch.GetTimestamp() - start);
                __state.Oracle = oracle;
                __state.Output = result;
            }

            __state.Start = Stopwatch.GetTimestamp();
            return true;
        }

        public static unsafe void End(int x, ColumnState __state)
        {
            if (__state.Start == 0)
                return;
            long ticks = Stopwatch.GetTimestamp() - __state.Start;
            if (mode == 1)
            {
                Interlocked.Add(ref OriginalTicks, ticks);
                return;
            }

            Interlocked.Add(ref FastTicks, ticks);
            Interlocked.Add(ref RemovedLerps, 2L * (16384 - 1));
            if (__state.Oracle == null)
                return;
            bool mismatch = false;
            fixed (Color* actual = __state.Output, oracle = __state.Oracle)
            {
                var a = (uint*)actual;
                var b = (uint*)oracle;
                for (int y = 0; y < 128; y++)
                    for (int c = 0; c < 4; c++)
                    {
                        int index = 4 * (x + y * 128) + c;
                        if (a[index] != b[index])
                            mismatch = true;
                    }

                if (mismatch)
                    for (int y = 0; y < 128; y++)
                        for (int c = 0; c < 4; c++)
                        {
                            int index = 4 * (x + y * 128) + c;
                            a[index] = b[index];
                        }
            }

            Interlocked.Increment(ref Checks);
            if (mismatch)
            {
                Interlocked.Increment(ref Mismatches);
                Interlocked.Exchange(ref rejected, 1);
            }

            buffers.Add(__state.Oracle);
        }

        public static void BakeBegin(out long __state)
        {
            Interlocked.Exchange(ref compatible, critical.All(m => Harmony.GetPatchInfo(m) == null) ? 1 : 0);
            __state = Stopwatch.GetTimestamp();
        }

        public static Exception BakeEnd(long __state, Exception __exception)
        {
            if (emit != null)
                emit(
                    "EVE_CURVE_BAKE",
                    "seconds=" + ((Stopwatch.GetTimestamp() - __state) / (double)Stopwatch.Frequency).ToString("F6", System.Globalization.CultureInfo.InvariantCulture)
                    + "; exception=" + (__exception == null ? "none" : __exception.GetType().Name)
                );
            return __exception;
        }

        public static void Report()
        {
            if (emit != null)
                emit(
                    "EVE_CURVE_COUNTERS",
                    "mode=" + mode
                    + "; columns=" + Columns
                    + "; checks=" + Checks
                    + "; mismatches=" + Mismatches
                    + "; fallback=" + Fallback
                    + "; removedLerps=" + RemovedLerps
                    + "; originalSeconds=" + (OriginalTicks / (double)Stopwatch.Frequency).ToString("F6", System.Globalization.CultureInfo.InvariantCulture)
                    + "; fastSeconds=" + (FastTicks / (double)Stopwatch.Frequency).ToString("F6", System.Globalization.CultureInfo.InvariantCulture)
                    + "; rejected=" + rejected
                );
        }

        public static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> source, ILGenerator generator)
        {
            var code = source.Select(c => new CodeInstruction(c)).ToList();
            var lerps = code.Select((c, i) => new { c, i }).Where(site => site.c.Calls(critical[2])).Select(site => site.i).ToArray();
            if (lerps.Length != 2 || lerps[0] < 23 || lerps[1] < 13 || lerps[0] + 1 >= code.Count
                || lerps[1] + 1 >= code.Count)
                throw new NotSupportedException("Expected two cloud column interpolations.");
            int first = lerps[0] - 23, last = lerps[0] + 2;
            int density = lerps[1] - 13, densityEnd = lerps[1] + 1;
            int lower = CloudValue(code, first + 1, critical[0]);
            int upper = CloudValue(code, first + 12, critical[0]);
            int blend = LoadLocal(code[lerps[0] - 1]);
            if (last >= density || lower < 0 || upper < 0 || blend < 0
                || !HardnessClamp(code, first) || !HardnessClamp(code, first + 11)
                || CloudValue(code, density, critical[1]) != lower
                || CloudValue(code, density + 6, critical[1]) != upper
                || LoadLocal(code[lerps[1] - 1]) != blend
                || StoreLocal(code[last - 1]) < 0 || code[densityEnd].opcode != OpCodes.Mul)
                throw new NotSupportedException("Cloud column interpolation operands changed.");
            int insert = code.FindIndex(c => StoreLocal(c) == blend) + 1;
            if (insert < 1 || insert + 2 >= first || !code[insert].LoadsConstant(0L)
                || StoreLocal(code[insert + 1]) < 0 || code[insert + 2].opcode.FlowControl != FlowControl.Branch
                || new[] { lower, upper }.Any(index => code.FindIndex(c => StoreLocal(c) == index) < 0
                    || code.FindIndex(c => StoreLocal(c) == index) >= insert)
                || code.Skip(insert).Any(c => WritesLocal(c, lower, upper, blend)))
                throw new NotSupportedException("Cloud interpolation inputs are no longer invariant.");
            var cloudTypes = (FieldInfo)code[first + 3].operand;
            var vectorCalls = new HashSet<MethodBase>(critical)
            {
                cloudTypes.FieldType.GetMethod("get_Item"),
                typeof(Color).GetConstructor(new[] { typeof(float), typeof(float), typeof(float), typeof(float) })
            };
            var erosion = cloudTypes.DeclaringType.Assembly.GetType("Atmosphere.NoiseWrapper", true)
                .GetProperty("ErosionDepth").GetGetMethod();
            if (Harmony.GetPatchInfo(erosion) != null)
                throw new NotSupportedException("Cloud erosion is already patched.");
            vectorCalls.Add(erosion);
            foreach (var instruction in code.Skip(insert))
            {
                var op = instruction.opcode;
                var call = instruction.operand as MethodBase;
                if (op == OpCodes.Stfld || op == OpCodes.Stsfld || op == OpCodes.Ldflda
                    || op == OpCodes.Starg || op == OpCodes.Starg_S || op == OpCodes.Calli
                    || (call != null && !vectorCalls.Contains(call)))
                    throw new NotSupportedException("Cloud column contains an unrecognized operation.");
            }
            var moved = code.GetRange(first, last - first).Concat(code.GetRange(density, densityEnd - density)).ToList();
            if (moved.Any(c => c.labels.Count != 0 || c.blocks.Count != 0)
                || code.Take(insert + 2).Any(c => c.labels.Count != 0 || c.blocks.Count != 0
                    || c.opcode.FlowControl == FlowControl.Branch || c.opcode.FlowControl == FlowControl.Cond_Branch))
                throw new NotSupportedException("Curve hoist crosses a branch");
            var local = generator.DeclareLocal(typeof(float));
            var prefix = new List<CodeInstruction>();
            prefix.AddRange(code.GetRange(first, last - first).Select(c => new CodeInstruction(c)));
            prefix.AddRange(code.GetRange(density, densityEnd - density).Select(c => new CodeInstruction(c)));
            prefix.Add(new CodeInstruction(OpCodes.Stloc, local));
            for (int i = 0; i < code.Count; i++)
            {
                if (i == insert)
                    foreach (var instruction in prefix)
                        yield return instruction;
                if (i == density)
                {
                    yield return new CodeInstruction(OpCodes.Ldloc, local);
                    i = densityEnd - 1;
                    continue;
                }

                if (i == first)
                {
                    i = last - 1;
                    continue;
                }

                yield return code[i];
            }
        }

        static bool WritesLocal(CodeInstruction instruction, params int[] inputs)
        {
            int index = instruction.opcode == OpCodes.Ldloca || instruction.opcode == OpCodes.Ldloca_S
                ? OperandLocal(instruction) : StoreLocal(instruction);
            return inputs.Contains(index);
        }

        static int LoadLocal(CodeInstruction c)
        {
            if (c.opcode == OpCodes.Ldloc || c.opcode == OpCodes.Ldloc_S || c.opcode == OpCodes.Ldloc_0
                || c.opcode == OpCodes.Ldloc_1 || c.opcode == OpCodes.Ldloc_2 || c.opcode == OpCodes.Ldloc_3)
                return c.opcode == OpCodes.Ldloc_0 ? 0 : c.opcode == OpCodes.Ldloc_1 ? 1
                    : c.opcode == OpCodes.Ldloc_2 ? 2 : c.opcode == OpCodes.Ldloc_3 ? 3 : OperandLocal(c);
            return -1;
        }

        static int StoreLocal(CodeInstruction c)
        {
            if (!c.IsStloc()) return -1;
            return c.opcode == OpCodes.Stloc_0 ? 0 : c.opcode == OpCodes.Stloc_1 ? 1
                : c.opcode == OpCodes.Stloc_2 ? 2 : c.opcode == OpCodes.Stloc_3 ? 3 : OperandLocal(c);
        }

        static int OperandLocal(CodeInstruction c)
        {
            var local = c.operand as LocalVariableInfo;
            return local != null ? local.LocalIndex : Convert.ToInt32(c.operand);
        }

        static int CloudValue(List<CodeInstruction> code, int start, MethodInfo getter)
        {
            var owner = code[start + 1].operand as FieldInfo;
            var types = code[start + 2].operand as FieldInfo;
            var item = code[start + 4].operand as MethodInfo;
            if (code[start].opcode != OpCodes.Ldarg_0 || code[start + 1].opcode != OpCodes.Ldfld
                || code[start + 2].opcode != OpCodes.Ldfld || owner == null || types == null
                || owner.DeclaringType != target.DeclaringType || owner.FieldType != types.DeclaringType
                || types.Name != "cloudTypes" || item == null || item.DeclaringType != types.FieldType
                || item.Name != "get_Item" || !code[start + 4].Calls(item) || !code[start + 5].Calls(getter))
                return -1;
            return LoadLocal(code[start + 3]);
        }

        static bool HardnessClamp(List<CodeInstruction> code, int start)
        {
            return code[start].LoadsConstant(1.0f) && code[start + 7].opcode == OpCodes.Sub
                && code[start + 8].LoadsConstant(1e-10f)
                && code[start + 9].Calls(critical[4]) && code[start + 10].Calls(critical[3]);
        }
    }
}
