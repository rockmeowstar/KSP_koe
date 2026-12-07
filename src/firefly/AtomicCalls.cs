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
    internal static class AtomicCalls
    {
        static readonly HashSet<string> MaterialProperties = new HashSet<string>(StringComparer.Ordinal)
        {
            "_AirstreamVP", "_Velocity", "_EntryStrength", "_Hdr", "_FxState", "_AngleOfAttack", "_DisableBowshock",
            "_LengthMultiplier", "_OpacityMultiplier", "_GlowMultiplier", "_WrapOpacityMultiplier",
            "_WrapFresnelModifier", "_StreakProbability", "_StreakThreshold"
        };
        static readonly HashSet<string> BufferProperties = new HashSet<string>(StringComparer.Ordinal)
        {
            "_ModelScale", "_EnvelopeScaleFactor", "_RandomnessFactor", "_GlowColor", "_HotGlowColor",
            "_PrimaryColor", "_SecondaryColor", "_TertiaryColor", "_StreakColor", "_LayerColor",
            "_LayerStreakColor", "_ShockwaveColor"
        };
        static Func<AtmoFxModule, BodyConfig> currentConfig;

        internal static void Bind(Harmony harmony)
        {
            const BindingFlags privateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
            Type type = typeof(AtmoFxModule);
            var config = type.GetMethod("GetCurrentConfig", privateInstance);
            if (config == null) throw new MissingMethodException(type.FullName, "GetCurrentConfig");
            currentConfig = (Func<AtmoFxModule, BodyConfig>)Delegate.CreateDelegate(typeof(Func<AtmoFxModule, BodyConfig>), config);
            var uniformPatch = new HarmonyMethod(typeof(AtomicCalls), "ResolveShaderProperties");
            harmony.Patch(AccessTools.Method(type, "UpdateMaterialProperties"), transpiler: uniformPatch);
            harmony.Patch(AccessTools.Method(type, "PopulateCommandBuffer"), transpiler: uniformPatch);
            harmony.Patch(AccessTools.Method(type, "GetEntryStrength"), prefix: new HarmonyMethod(typeof(AtomicCalls), "Strength"));
            harmony.Patch(AccessTools.Method(type, "GetEntryVelocity"), prefix: new HarmonyMethod(typeof(AtomicCalls), "Direction"));
            Debug.Log("[SOE Firefly Atomic] Enabled shader property IDs, strength and normalisation.");
        }

        static IEnumerable<CodeInstruction> ResolveShaderProperties(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            bool material = __originalMethod.Name == "UpdateMaterialProperties";
            Type target = material ? typeof(Material) : typeof(CommandBuffer);
            var names = material ? MaterialProperties : BufferProperties;
            var code = instructions.ToList();
            var ids = new List<CodeInstruction>();
            var calls = new List<Tuple<CodeInstruction, MethodInfo>>();
            foreach (var instruction in code)
            {
                string name = instruction.operand as string;
                if (instruction.opcode == OpCodes.Ldstr && name != null && names.Contains(name))
                    ids.Add(instruction);
                var method = instruction.operand as MethodInfo;
                if (method == null || method.DeclaringType != target || !method.Name.StartsWith("Set", StringComparison.Ordinal))
                    continue;
                var parameters = method.GetParameters();
                if (parameters.Length != 2 || parameters[0].ParameterType != typeof(string)) continue;
                var alternate = target.GetMethod(method.Name, new[] { typeof(int), parameters[1].ParameterType });
                if (alternate == null) throw new MissingMethodException(target.FullName, method.Name);
                calls.Add(Tuple.Create(instruction, alternate));
            }
            int expected = material ? 15 : 12;
            if (ids.Count != expected || calls.Count != expected ||
                !names.SetEquals(ids.Select(instruction => (string)instruction.operand)))
                throw new NotSupportedException("Unexpected shader assignment IL in " + __originalMethod.Name);

            foreach (var instruction in ids)
            {
                instruction.operand = Shader.PropertyToID((string)instruction.operand);
                instruction.opcode = OpCodes.Ldc_I4;
            }
            foreach (var pair in calls) pair.Item1.operand = pair.Item2;
            Debug.Log("[SOE Firefly Atomic] " + __originalMethod.Name + " uses IDs for " + expected + " shader setters.");
            return code;
        }

        static bool Strength(AtmoFxModule __instance, Vessel ___vessel, ref float ___lastStrength, ref float __result)
        {
            var config = currentConfig(__instance);
            float offset = config.planetPack.transitionOffset;
            var aero = __instance.AeroFX;
            float state = aero.state;
            float scalar = aero.FxScalar;
            float pressure = (float)___vessel.dynamicPressurekPa * 10f;
            float gain = (scalar + offset * state) * (.13f + (1f - .13f) * Clamp01(state));
            float raw = gain + (pressure < .2f ? pressure : .2f) * state;
            float scale = (float)ModSettings.I["strength_base"];
            float delta = (raw < 1f ? raw : 1f) * scale - ___lastStrength;
            float time = TimeWarp.deltaTime * (1f + Math.Abs(delta) / scale * 2f);
            if (!(time >= 0f && time <= 1f)) time = Clamp01(time);
            ___lastStrength += delta * time;
            float strength = __instance.OverridePhysics ? __instance.OverrideEffectStrength : ___lastStrength;
            __result = strength * (float)config["strength_multiplier"];
            return false;
        }

        static float Clamp01(float value)
        {
            if (value < 0f) return 0f;
            if (value > 1f) return 1f;
            return value;
        }

        static bool Direction(Vessel ___vessel, ref Vector3 __result)
        {
            var velocity = ___vessel.srf_velocity;
            double length = Math.Sqrt(velocity.x * velocity.x + velocity.y * velocity.y + velocity.z * velocity.z);
            __result = length > 0d ? new Vector3((float)(velocity.x / length), (float)(velocity.y / length),
                (float)(velocity.z / length)) : Vector3.zero;
            return false;
        }
    }
}
