using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using Firefly;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

namespace FireflyIdleFix
{
    internal static class EnvelopeGlobalDedup
    {
        [ThreadStatic] private static Build current;
        private static bool audit;

        private struct Property
        {
            internal GlobalValue Value;
            internal bool Color;
        }

        private sealed class Build
        {
            internal CommandBuffer Buffer;
            internal int Seen;
            internal int Sent;
            internal readonly Dictionary<string, Property> Values =
                new Dictionary<string, Property>(StringComparer.Ordinal);
        }

        internal static bool Bind()
        {
            if (Environment.GetEnvironmentVariable("KOE_FIREFLY_GLOBALS_DISABLE") == "1") return false;
            const string owner = "koe.firefly.global-command-dedup";
            var harmony = new Harmony(owner);
            try
            {
                audit = Environment.GetEnvironmentVariable("KOE_MEASURE_FIREFLY_GLOBALS") == "1";
                harmony.Patch(AccessTools.Method(typeof(AtmoFxModule), "PopulateCommandBuffer"),
                    prefix: new HarmonyMethod(typeof(EnvelopeGlobalDedup), "Begin"),
                    transpiler: new HarmonyMethod(typeof(EnvelopeGlobalDedup), "Rewrite"),
                    finalizer: new HarmonyMethod(typeof(EnvelopeGlobalDedup), "End"));
                return true;
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(owner);
                Debug.LogWarning("[KOE Firefly] Original global command stream retained. " + error.Message);
                return false;
            }
        }

        private static void Begin(ref Build __state)
        {
            __state = current;
            if (current != null) current.Values.Clear();
            current = new Build();
        }

        private static Exception End(Exception __exception, Build __state)
        {
            var build = current;
            current = __state;
            if (audit && __exception == null && build != null && build.Sent > 0)
                Debug.Log("[KOE Firefly] Globals " + build.Seen + " -> " + build.Sent);
            return __exception;
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> body)
        {
            var code = body.ToList();
            var replacements = new Dictionary<MethodInfo, string>
            {
                { typeof(CommandBuffer).GetMethod("Clear", Type.EmptyTypes), "Clear" },
                { typeof(CommandBuffer).GetMethod("SetGlobalVector", new[] { typeof(string), typeof(Vector4) }), "SetVector" },
                { typeof(CommandBuffer).GetMethod("SetGlobalColor", new[] { typeof(string), typeof(Color) }), "SetColor" }
            };
            int clears = 0, draws = 0, globals = 0;
            foreach (var instruction in code)
            {
                var method = instruction.operand as MethodInfo;
                if (method == null || method.DeclaringType != typeof(CommandBuffer)) continue;
                string replacement;
                if (replacements.TryGetValue(method, out replacement))
                {
                    if (replacement == "Clear") clears++;
                    else globals++;
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = AccessTools.Method(typeof(EnvelopeGlobalDedup), replacement);
                }
                else if (method.Name == "DrawRenderer") draws++;
                else throw new NotSupportedException("Unreviewed Firefly command " + method.Name);
            }
            if (clears != 1 || draws == 0 || globals == 0)
                throw new NotSupportedException("Firefly no longer has the expected command construction.");
            return code;
        }

        private static void Clear(CommandBuffer buffer)
        {
            buffer.Clear();
            if (current == null) return;
            current.Buffer = buffer;
            current.Values.Clear();
        }

        private static void SetVector(CommandBuffer buffer, string name, Vector4 value)
        {
            if (ShouldEmit(buffer, name, value, false)) buffer.SetGlobalVector(name, value);
        }

        private static void SetColor(CommandBuffer buffer, string name, Color value)
        {
            if (ShouldEmit(buffer, name, value, true)) buffer.SetGlobalColor(name, value);
        }

        private static bool ShouldEmit(CommandBuffer buffer, string name, Vector4 value, bool color)
        {
            var build = current;
            if (build == null || name == null || !ReferenceEquals(build.Buffer, buffer)) return true;
            build.Seen++;
            var next = GlobalValue.From(value.x, value.y, value.z, value.w);
            Property previous;
            if (build.Values.TryGetValue(name, out previous) && previous.Color == color && previous.Value.Equals(next))
                return false;
            build.Values[name] = new Property { Value = next, Color = color };
            build.Sent++;
            return true;
        }
    }
}
