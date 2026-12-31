// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using KSP.Localization;
using KSP.UI.Screens.Flight;
using KSP.UI.TooltipTypes;
using UnityEngine;

namespace KerbalOverEngineering.Portraits
{
    internal static class PortraitTooltipOptimization
    {
        const string Owner = "kerbaloverengineering.portrait-gee-tooltip";
        const string GeeTag = "#autoLOC_7003284";
        const string Percentage = "P1";
        static readonly ConditionalWeakTable<TooltipController_Text, Reading> readings =
            new ConditionalWeakTable<TooltipController_Text, Reading>();
        static readonly FieldInfo gaugeTooltip = AccessTools.DeclaredField(typeof(KerbalPortrait), "geeMeterTooltip");
        static readonly FieldInfo tooltipText = AccessTools.DeclaredField(typeof(TooltipController_Text), "textString");
        static readonly MethodInfo percentFormat = AccessTools.DeclaredMethod(typeof(double), "ToString", new[] { typeof(string) });
        static readonly MethodInfo localize = AccessTools.DeclaredMethod(typeof(Localizer), "Format", new[] { typeof(string), typeof(string[]) });
        static readonly MethodInfo record = AccessTools.DeclaredMethod(typeof(PortraitTooltipOptimization), "Record");
        static bool installed;

        sealed class Reading
        {
            public Reading() { }
            public double Normalized;
        }

        internal static void Install()
        {
            if (installed) return;
            var harmony = new Harmony(Owner);
            try
            {
                var update = AccessTools.DeclaredMethod(typeof(KerbalPortrait), "Update", Type.EmptyTypes);
                var spawn = AccessTools.DeclaredMethod(typeof(TooltipController_Text), "OnTooltipAboutToSpawn", Type.EmptyTypes);
                if (update == null || spawn == null || gaugeTooltip == null || tooltipText == null
                    || gaugeTooltip.FieldType != typeof(TooltipController_Text) || tooltipText.FieldType != typeof(string)
                    || percentFormat == null || localize == null || record == null)
                    throw new NotSupportedException("Crew gauge tooltip API changed");
                if (Harmony.GetPatchInfo(update) != null || Harmony.GetPatchInfo(spawn) != null)
                    throw new NotSupportedException("Another mod already patches a crew gauge tooltip target");

                Rewrite(PatchProcessor.GetOriginalInstructions(update));
                if (!PatchProcessor.GetOriginalInstructions(spawn).Any(instruction => instruction.LoadsField(tooltipText)))
                    throw new NotSupportedException("The text tooltip spawn method no longer reads its text field");

                harmony.Patch(spawn, prefix: new HarmonyMethod(typeof(PortraitTooltipOptimization), "BeforeTooltipSpawn"));
                harmony.Patch(update, transpiler: new HarmonyMethod(typeof(PortraitTooltipOptimization), "Rewrite"));
                installed = true;
                Debug.Log("[KOE Portraits] Crew g-force tooltip formatting deferred until display");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                Debug.LogWarning("[KOE Portraits] Stock crew g-force tooltip retained: " + error.Message);
            }
        }

        static string Format(double normalized)
        {
            return Localizer.Format(GeeTag, new[] { normalized.ToString(Percentage) });
        }

        static void Record(TooltipController_Text tooltip, double normalized)
        {
            // Custom controllers can override the callbacks used below. Keep their stock text assignment.
            if (tooltip.GetType() != typeof(TooltipController_Text))
            {
                tooltip.textString = Format(normalized);
                return;
            }

            readings.GetOrCreateValue(tooltip).Normalized = normalized;
            if (!ReferenceEquals(tooltip.TooltipPrefabInstance, null))
                tooltip.textString = Format(normalized);
        }

        static void BeforeTooltipSpawn(TooltipController_Text __instance)
        {
            Reading reading;
            if (readings.TryGetValue(__instance, out reading))
                __instance.textString = Format(reading.Normalized);
        }

        internal static List<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            int load = code.FindIndex(instruction => instruction.LoadsField(gaugeTooltip));
            int start = load + 1;
            if (load < 0 || code.FindLastIndex(instruction => instruction.LoadsField(gaugeTooltip)) != load
                || start + 11 > code.Count || code[start].opcode != OpCodes.Ldstr || !Equals(code[start].operand, GeeTag)
                || code[start + 1].opcode != OpCodes.Ldc_I4_1 || code[start + 2].opcode != OpCodes.Newarr
                || !Equals(code[start + 2].operand, typeof(string)) || code[start + 3].opcode != OpCodes.Dup
                || code[start + 4].opcode != OpCodes.Ldc_I4_0 || code[start + 6].opcode != OpCodes.Ldstr
                || !Equals(code[start + 6].operand, Percentage) || !code[start + 7].Calls(percentFormat))
                throw new NotSupportedException("The crew g-force tooltip format sequence changed");

            var value = code[start + 5];
            var local = value.operand as LocalVariableInfo;
            if ((value.opcode != OpCodes.Ldloca && value.opcode != OpCodes.Ldloca_S) || local == null || local.LocalType != typeof(double))
                throw new NotSupportedException("The crew g-force tooltip value local changed");

            int element = SkipStackPair(code, start + 8);
            int store = SkipStackPair(code, element + 2);
            if (store >= code.Count || code[element].opcode != OpCodes.Stelem_Ref || !code[element + 1].Calls(localize)
                || !code[store].StoresField(tooltipText)
                || code.GetRange(start, store - start + 1).Any(instruction => instruction.labels.Count != 0 || instruction.blocks.Count != 0))
                throw new NotSupportedException("The crew g-force tooltip assignment changed");

            code.RemoveRange(start, store - start + 1);
            code.Insert(start, new CodeInstruction(OpCodes.Ldloc, value.operand));
            code.Insert(start + 1, new CodeInstruction(OpCodes.Call, record));
            return code;
        }

        static int SkipStackPair(List<CodeInstruction> code, int index)
        {
            // Some stock builds wrap a value on the stack in an extra dup/pop pair.
            return index + 1 < code.Count && code[index].opcode == OpCodes.Dup && code[index + 1].opcode == OpCodes.Pop
                ? index + 2 : index;
        }
    }
}
