using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Soe.Menu;
using UnityEngine;

namespace KerbalOverEngineering
{
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    internal sealed class FireflyPartialUnloadLifetime : MonoBehaviour
    {
        private const string RemovalContract = "BA7447F10E1AA80DD7E2B381C289B2C0B53CDC0E18BBE6499FAA262B6E797031";
        private static readonly List<WeakReference> PartialUnloads = new List<WeakReference>();

        private void Awake()
        {
            if (StartupOptions.Enabled(StartupOptions.FireflyEffects))
            {
                var module = AccessTools.TypeByName("Firefly.AtmoFxModule");
                if (module != null) Install(module);
            }
            Destroy(this);
        }

        private static void Install(Type module)
        {
            var remove = AccessTools.DeclaredMethod(module, "RemoveVesselFx", new[] { typeof(bool) });
            if (!MethodContract.Matches(remove, RemovalContract)) return;

            var prior = Harmony.GetPatchInfo(remove);
            if (prior != null && prior.Transpilers.Count != 0) return;
            var harmony = new Harmony("koe.firefly.partial-unload-lifetime");
            try
            {
                harmony.Patch(remove,
                    transpiler: new HarmonyMethod(typeof(FireflyPartialUnloadLifetime), "Rewrite"));
            }
            catch (Exception error)
            {
                harmony.UnpatchAll(harmony.Id);
                Debug.LogWarning("[KOE Firefly] Partial unload lifetime unavailable: " + error.Message);
            }
        }

        private static IEnumerable<CodeInstruction> Rewrite(IEnumerable<CodeInstruction> instructions,
            ILGenerator generator, MethodBase original)
        {
            var code = instructions.ToList();
            var module = original.DeclaringType;
            var loaded = AccessTools.DeclaredField(module, "isLoaded");
            var resources = AccessTools.DeclaredField(module, "fxVessel");
            var disposeBuffer = AccessTools.DeclaredMethod(module, "DestroyCommandBuffer");
            int dispose = code.FindIndex(item => item.Calls(disposeBuffer));
            int fullCleanupBranch = code.FindIndex(dispose + 1,
                item => item.opcode == OpCodes.Brtrue || item.opcode == OpCodes.Brtrue_S);
            if (code.Count < 6 || code[0].opcode != OpCodes.Ldarg_0 || code[1].opcode != OpCodes.Ldfld ||
                !Equals(code[1].operand, loaded) || code[2].opcode != OpCodes.Brtrue_S ||
                code[3].opcode != OpCodes.Ret || dispose < 4 || resources == null ||
                fullCleanupBranch < dispose + 2 || fullCleanupBranch + 2 >= code.Count ||
                code[fullCleanupBranch - 1].opcode != OpCodes.Ldarg_1 ||
                code[fullCleanupBranch + 1].opcode != OpCodes.Ldarg_0 ||
                code[fullCleanupBranch + 2].opcode != OpCodes.Ldfld ||
                !Equals(code[fullCleanupBranch + 2].operand, resources) ||
                code[3].labels.Count != 0 || code[3].blocks.Count != 0 ||
                code[fullCleanupBranch - 1].labels.Count != 0 || code[fullCleanupBranch - 1].blocks.Count != 0)
                throw new InvalidOperationException("Firefly changed the partial unload control flow.");

            var releaseOwned = generator.DefineLabel();
            var unchangedReturn = generator.DefineLabel();
            code[fullCleanupBranch + 1].labels.Add(releaseOwned);
            code[3].labels.Add(unchangedReturn);

            // After the normal buffer disposal, remember a partial unload or retire its marker.
            code.InsertRange(fullCleanupBranch - 1, new[]
            {
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Call,
                    AccessTools.DeclaredMethod(typeof(FireflyPartialUnloadLifetime), "RecordUnload"))
            });
            // If fully unloading a dormant instance, resume after the already-completed buffer disposal.
            code.InsertRange(3, new[]
            {
                new CodeInstruction(OpCodes.Ldarg_1),
                new CodeInstruction(OpCodes.Brtrue, unchangedReturn),
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Ldfld, resources),
                new CodeInstruction(OpCodes.Brfalse, unchangedReturn),
                new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(OpCodes.Call,
                    AccessTools.DeclaredMethod(typeof(FireflyPartialUnloadLifetime), "TakePartialUnload")),
                new CodeInstruction(OpCodes.Brtrue, releaseOwned)
            });
            return code;
        }

        private static void RecordUnload(object module, bool onlyEnvelopes)
        {
            TakePartialUnload(module);
            if (onlyEnvelopes) PartialUnloads.Add(new WeakReference(module));
        }

        private static bool TakePartialUnload(object module)
        {
            bool registered = false;
            for (int index = PartialUnloads.Count - 1; index >= 0; index--)
            {
                var owner = PartialUnloads[index].Target;
                if (owner != null && !ReferenceEquals(owner, module)) continue;
                registered |= owner != null;
                PartialUnloads.RemoveAt(index);
            }
            return registered;
        }
    }
}
