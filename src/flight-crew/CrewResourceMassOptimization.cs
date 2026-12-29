// SPDX-License-Identifier: GPL-3.0-only
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace Soe.Menu
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public sealed class CrewResourceMassStartup : MonoBehaviour
    {
        private IEnumerator Start()
        {
            // Give loading-time compatibility patches the first opportunity to claim the method.
            yield return null;
            if (StartupOptions.Enabled("physics")) CrewResourceMassOptimization.Install();
            StartupOptions.Disarm(this);
        }
    }

    internal static class CrewResourceMassOptimization
    {
        private const string Owner = "kerbaloverengineering.crew-resource-mass";
        private static readonly Guid Retail = new Guid("4b449f28-41f8-4227-adfa-ad3149c8fdba");
        private static readonly Guid Retooled = new Guid("b3526633-53e4-4240-8a13-33f4a5b2bca7");
        private static readonly MethodInfo Resources = AccessTools.DeclaredPropertyGetter(typeof(Part), "Resources");
        private static readonly MethodInfo Count = AccessTools.DeclaredPropertyGetter(typeof(PartResourceList), "Count");
        private static readonly MethodInfo Item = AccessTools.DeclaredMethod(typeof(PartResourceList), "get_Item", new[] { typeof(int) });
        private static readonly MethodInfo Density = AccessTools.DeclaredPropertyGetter(typeof(PartResourceDefinition), "density");
        private static readonly FieldInfo CachedPart = AccessTools.DeclaredField(typeof(ProtoCrewMember), "cachedPart");
        private static readonly MethodInfo SumMass = AccessTools.DeclaredMethod(typeof(CrewResourceMassOptimization), "Sum");
        private static bool installed;

        internal static void Install()
        {
            if (installed) return;
            Guid version = typeof(ProtoCrewMember).Module.ModuleVersionId;
            if (version != Retail && version != Retooled) return;
            var harmony = new Harmony(Owner);
            try
            {
                var target = AccessTools.DeclaredMethod(typeof(ProtoCrewMember), "ResourceMass", Type.EmptyTypes);
                if (CachedPart == null || CachedPart.FieldType != typeof(Part)
                    || new[] { target, Resources, Count, Item, Density }.Any(m => m == null || Harmony.GetPatchInfo(m) != null))
                    throw new NotSupportedException("Crew resource mass or a resource accessor is unavailable or patched");

                Rewrite(PatchProcessor.GetOriginalInstructions(target));
                harmony.Patch(target, transpiler: new HarmonyMethod(typeof(CrewResourceMassOptimization), "Rewrite"));
                installed = true;
                Debug.Log("[KOE Physics] Reduced repeated resource lookups in crew mass calculations");
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(Owner);
                Debug.LogWarning("[KOE Physics] Stock crew resource mass retained: " + error.Message);
            }
        }

        internal static float Sum(PartResourceList resources)
        {
            float mass = 0;
            int count = resources.Count;
            for (int index = 0; index < count; index++)
            {
                PartResource resource = resources[index];
                mass += (float)resource.amount * resource.info.density;
            }
            return mass;
        }

        internal static List<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> input)
        {
            var code = input.ToList();
            int firstRead = code.FindIndex(instruction => instruction.Calls(Resources));
            int start = firstRead - 6;
            int end = code.Count - 2;
            if (start < 0 || firstRead >= end || code[start].opcode != OpCodes.Ldc_I4_0
                || code[start + 1].opcode != OpCodes.Stloc_1 || !(code[start + 2].operand is Label)
                || code[start + 2].opcode.FlowControl != FlowControl.Branch || code[start + 3].opcode != OpCodes.Ldloc_0
                || code[start + 4].opcode != OpCodes.Ldarg_0 || !code[start + 5].LoadsField(CachedPart)
                || code[end].opcode != OpCodes.Ldloc_0 || code[end + 1].opcode != OpCodes.Ret)
                throw new NotSupportedException("The stock crew resource loop boundaries changed");

            var loop = code.GetRange(start, end - start);
            if (loop.Count(i => i.Calls(Resources)) != 3 || loop.Count(i => i.Calls(Item)) != 2
                || loop.Count(i => i.Calls(Count)) != 1 || loop.Count(i => i.Calls(Density)) != 1
                || loop.Count(i => i.opcode == OpCodes.Mul) != 1 || loop.Count(i => i.opcode == OpCodes.Stloc_0) != 1
                || loop.Any(i => i.blocks.Count != 0))
                throw new NotSupportedException("The stock crew resource accumulation changed");

            var removedLabels = new HashSet<Label>(loop.SelectMany(instruction => instruction.labels));
            if (code.Take(start).Concat(code.Skip(end)).Any(instruction => Targets(instruction, removedLabels)))
                throw new NotSupportedException("Another crew resource branch targets the stock loop");

            code.RemoveRange(start, end - start);
            code.InsertRange(start, new[]
            {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, CachedPart),
                new CodeInstruction(OpCodes.Callvirt, Resources),
                new CodeInstruction(OpCodes.Call, SumMass),
                new CodeInstruction(OpCodes.Stloc_0)
            });
            return code;
        }

        private static bool Targets(CodeInstruction instruction, HashSet<Label> labels)
        {
            if (instruction.operand is Label) return labels.Contains((Label)instruction.operand);
            var switches = instruction.operand as Label[];
            return switches != null && switches.Any(labels.Contains);
        }
    }
}
