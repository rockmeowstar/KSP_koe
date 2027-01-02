using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using KSP.Localization;
using UnityEngine;

namespace Soe.Menu
{
    // A single-frame, single-entry memo at one display call site. Keep mode,
    // unit conversion, FAR's branch, labels and TextMeshPro writes on their stock paths.
    internal static class FreeIvaSpeedReadout
    {
        private static int stamp;
        private static long valueBits;
        private static string pattern, language, lastText;
        private static CultureInfo culture;
        private static NumberFormatInfo number;
        private static MethodInfo formatter;
        private static string decimalPoint, groupSeparator;
        private static int[] groups;

        // Unity Mono exposes a writable culture even in a stock flight. For the
        // three reviewed stock formats track exactly the mutable separators in
        // use. N0 also depends on grouping. Negative and custom formats fall
        // back to stock when the culture can change.
        private static bool SameGroups(int[] a, int[] b)
        {
            if (a == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        internal static void Install(Harmony harmony)
        {
            var display = AccessTools.DeclaredMethod(typeof(InternalSpeed), "OnUpdate", Type.EmptyTypes);
            formatter = AccessTools.DeclaredMethod(typeof(KSPUtil), "LocalizeNumber",
                new[] { typeof(double), typeof(string) });
            if (!MethodContract.Matches(display, "C59DA058526FB17BB5A9CF4B6F6FE9404A4A004A87E058DD9128F9103084BD09") ||
                !MethodContract.Matches(formatter, "92D74D3A0F8C910684AEE4336EFFF9957AEB30EE1894BB50F48C320F5311F426") ||
                Harmony.GetPatchInfo(display) != null || Harmony.GetPatchInfo(formatter) != null)
                throw new NotSupportedException("Unreviewed or patched speed instrument");
            harmony.Patch(display, transpiler: new HarmonyMethod(typeof(FreeIvaSpeedReadout), nameof(Rewrite)));
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> code)
        {
            var wrapper = AccessTools.DeclaredMethod(typeof(FreeIvaSpeedReadout), nameof(Format));
            int hits = 0;
            foreach (var item in code)
            {
                if (item.Calls(formatter))
                {
                    hits++;
                    yield return new CodeInstruction(item) { operand = wrapper };
                }
                else yield return item;
            }
            if (hits != 1) throw new NotSupportedException("Speed formatting call count changed");
        }

        private static string Format(double value, string format)
        {
            if (!FreeIvaInteriorBlock.Walking || Localizer.Instance == null ||
                double.IsInfinity(value) || double.IsNaN(value)) return KSPUtil.LocalizeNumber(value, format);

            var current = CultureInfo.CurrentCulture;
            var locale = Localizer.CurrentLanguage;
            var info = current.NumberFormat;
            bool grouped = format == "N0";
            if (!info.IsReadOnly && (value <= 0 || (!grouped && format != "F1" && format != "F2")))
                return KSPUtil.LocalizeNumber(value, format);
            int frame = Time.frameCount;
            long bits = BitConverter.DoubleToInt64Bits(value);
            if (frame == stamp && bits == valueBits && format == pattern && locale == language &&
                ReferenceEquals(current, culture) && ReferenceEquals(info, number) && lastText != null &&
                (info.IsReadOnly || (grouped ? info.NumberGroupSeparator == groupSeparator &&
                    SameGroups(groups, info.NumberGroupSizes) : info.NumberDecimalSeparator == decimalPoint)))
                return lastText;

            string text = KSPUtil.LocalizeNumber(value, format);
            stamp = frame;
            valueBits = bits;
            language = locale;
            pattern = format;
            culture = current;
            number = info;
            if (!info.IsReadOnly)
            {
                decimalPoint = info.NumberDecimalSeparator;
                groupSeparator = info.NumberGroupSeparator;
                groups = grouped ? info.NumberGroupSizes : null;
            }
            lastText = text;
            return text;
        }

        internal static void Clear()
        {
            lastText = pattern = language = null;
            culture = null;
            number = null;
            groups = null;
            decimalPoint = groupSeparator = null;
        }
    }
}
