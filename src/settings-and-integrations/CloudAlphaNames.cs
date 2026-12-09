using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
    public sealed class CloudAlphaNames : MonoBehaviour
    {
        private const string PatchId = "StockOverEngineering.Eve.AlphaNames";
        private const int CommonLast = 16;
        private const int FlowIndex = 999;
        private static readonly string[] Prefixes = { "ALPHAMAP_", "alphaMask", "useAlphaMask", "ALPHAMAP_N_" };
        private static Type maskType;
        private static string[][] channels, properties;
        private static int[][] propertyIds;
        private static Func<string, int> getPropertyId;

        internal static string UnavailableReason { get; private set; }

        private void Awake()
        {
            try
            {
#if KOE_RETOOLED
                if (!StartupOptions.Enabled(StartupOptions.EveAlphaNames) ||
                    !StartupOptions.AssemblyInstalled("EVEManager")) return;
#endif
                var loader = CloudDdsUpload.FindLoader();
                var module = loader == null ? null : loader.DeclaringType.Assembly;
                var type = module == null ? null : module.GetType("Utils.TextureWrapper", false);
                var setter = type == null ? null : AccessTools.DeclaredMethod(type, "SetAlphaMask",
                    new[] { typeof(Material), typeof(int) });
                var mask = type == null ? null : AccessTools.DeclaredField(type, "alphaMask");
                if (setter == null || mask == null || !mask.FieldType.IsEnum ||
                    Enum.GetUnderlyingType(mask.FieldType) != typeof(int))
                    throw new NotSupportedException("Requires a compatible EVE alpha mask setter.");
#if !KOE_RETOOLED
                if (!StartupOptions.Enabled(StartupOptions.EveAlphaNames)) return;
#endif
                Initialize(mask.FieldType);
                InitializePropertyIds(Shader.PropertyToID);
                new Harmony(PatchId).Patch(setter,
                    transpiler: new HarmonyMethod(typeof(CloudAlphaNames), "Rewrite"));
                Debug.Log("[SOE EVE] Alpha mask shader names cached.");
            }
            catch (Exception error)
            {
                new Harmony(PatchId).UnpatchAll(PatchId);
                UnavailableReason = error.Message;
                if (StartupOptions.Enabled(StartupOptions.EveAlphaNames))
                    Debug.LogWarning("[SOE EVE] Alpha mask names: " + error.Message);
            }
            finally { StartupOptions.Disarm(this); }
        }

        internal static void Initialize(Type enumType)
        {
            maskType = enumType;
            properties = Prefixes.Select(BuildNames).ToArray();
            channels = Enumerable.Range(0, 4).Select(channel =>
                BuildNames(Enum.ToObject(enumType, channel).ToString() + "_")).ToArray();
        }

        internal static string ChannelName(int channel, int index)
        {
            if ((uint)channel >= (uint)channels.Length)
                return Enum.ToObject(maskType, channel).ToString() + "_" + index.ToString();
            return FindName(channels[channel], index);
        }

        internal static string PropertyName(int prefix, int index)
        {
            return FindName(properties[prefix], index);
        }

        internal static void InitializePropertyIds(Func<string, int> lookup)
        {
            getPropertyId = lookup;
            propertyIds = new[] {
                properties[1].Take(CommonLast + 2).Select(lookup).ToArray(),
                properties[2].Take(CommonLast + 2).Select(lookup).ToArray()
            };
        }

        internal static int PropertyId(int prefix, int index)
        {
            if ((uint)index <= CommonLast) return propertyIds[prefix - 1][index];
            if (index == FlowIndex) return propertyIds[prefix - 1][CommonLast + 1];
            return getPropertyId(PropertyName(prefix, index));
        }

        private static string[] BuildNames(string prefix)
        {
            var names = new string[CommonLast + 3];
            for (int index = 0; index <= CommonLast; ++index)
                names[index] = prefix + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            names[CommonLast + 1] = prefix + "999";
            names[CommonLast + 2] = prefix;
            return names;
        }

        private static string FindName(string[] names, int index)
        {
            if ((uint)index <= CommonLast) return names[index];
            if (index == FlowIndex) return names[CommonLast + 1];
            return names[CommonLast + 2] + index.ToString();
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> source)
        {
            var code = source.Select(instruction => new CodeInstruction(instruction)).ToList();
            var indexToString = AccessTools.DeclaredMethod(typeof(int), "ToString", Type.EmptyTypes);
            var channelToString = AccessTools.DeclaredMethod(typeof(object), "ToString", Type.EmptyTypes);
            var concat2 = AccessTools.Method(typeof(string), "Concat", new[] { typeof(string), typeof(string) });
            var concat3 = AccessTools.Method(typeof(string), "Concat", new[] { typeof(string), typeof(string), typeof(string) });
            var propertyName = AccessTools.DeclaredMethod(typeof(CloudAlphaNames), "PropertyName");
            var propertyId = AccessTools.DeclaredMethod(typeof(CloudAlphaNames), "PropertyId");
            var channelName = AccessTools.DeclaredMethod(typeof(CloudAlphaNames), "ChannelName");
            var oldFloat = AccessTools.Method(typeof(Material), "SetFloat", new[] { typeof(string), typeof(float) });
            var newFloat = AccessTools.Method(typeof(Material), "SetFloat", new[] { typeof(int), typeof(float) });
            var oldVector = AccessTools.Method(typeof(Material), "SetVector", new[] { typeof(string), typeof(Vector4) });
            var newVector = AccessTools.Method(typeof(Material), "SetVector", new[] { typeof(int), typeof(Vector4) });
            var propertyCalls = new int[Prefixes.Length];
            int channelCalls = 0;
            for (int i = 1; i + 2 < code.Count; ++i)
            {
                if (!IsIndexAddress(code[i]) || !code[i + 1].Calls(indexToString) || code[i - 1].opcode != OpCodes.Ldstr)
                    continue;
                int prefix = Array.IndexOf(Prefixes, code[i - 1].operand as string);
                if (prefix >= 0 && code[i + 2].Calls(concat2))
                {
                    Replace(code[i - 1], OpCodes.Ldc_I4, prefix);
                    Replace(code[i], OpCodes.Ldarg_2);
                    Replace(code[i + 1], OpCodes.Nop);
                    if (prefix == 1 || prefix == 2)
                    {
                        if (i + 4 >= code.Count || !code[i + 4].Calls(prefix == 1 ? oldVector : oldFloat))
                            throw new NotSupportedException("The EVE alpha mask material setter has changed.");
                        Replace(code[i + 2], OpCodes.Call, propertyId);
                        Replace(code[i + 4], OpCodes.Callvirt, prefix == 1 ? newVector : newFloat);
                    }
                    else Replace(code[i + 2], OpCodes.Call, propertyName);
                    ++propertyCalls[prefix];
                }
                else if (i >= 4 && Equals(code[i - 1].operand, "_") && code[i + 2].Calls(concat3) &&
                    code[i - 2].Calls(channelToString) && code[i - 3].opcode == OpCodes.Constrained &&
                    code[i - 4].opcode == OpCodes.Ldflda && code[i - 4].operand is FieldInfo &&
                    ((FieldInfo)code[i - 4].operand).FieldType == maskType && Equals(code[i - 3].operand, maskType))
                {
                    Replace(code[i - 4], OpCodes.Ldfld, code[i - 4].operand);
                    for (int k = i - 3; k < i; ++k) Replace(code[k], OpCodes.Nop);
                    Replace(code[i], OpCodes.Ldarg_2);
                    Replace(code[i + 1], OpCodes.Nop);
                    Replace(code[i + 2], OpCodes.Call, channelName);
                    ++channelCalls;
                }
            }
            if (channelCalls != 2 || !propertyCalls.SequenceEqual(new[] { 2, 1, 2, 1 }))
                throw new NotSupportedException("The EVE alpha mask name call sites have changed.");
            return code;
        }

        private static bool IsIndexAddress(CodeInstruction instruction)
        {
            return (instruction.opcode == OpCodes.Ldarga || instruction.opcode == OpCodes.Ldarga_S) &&
                (instruction.operand is ParameterInfo ? ((ParameterInfo)instruction.operand).Position == 1 :
                Convert.ToInt32(instruction.operand) == 2);
        }

        private static void Replace(CodeInstruction code, OpCode opcode, object operand = null)
        {
            if (code.labels.Count != 0 || code.blocks.Count != 0)
                throw new NotSupportedException("The EVE alpha mask name control flow has changed.");
            code.opcode = opcode;
            code.operand = operand;
        }
    }
}
