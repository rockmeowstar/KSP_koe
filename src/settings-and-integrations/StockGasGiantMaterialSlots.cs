using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

#if !SOE_PARALLAX_RELEASE
[KSPAddon(KSPAddon.Startup.Instantly, true)]
#endif
public sealed class SoeStockGasGiantMaterialSlots : MonoBehaviour
{
    const string Owner = "soe.experimental.jool-material-slots";
    static int avoidedCopies;

    void Awake()
    {
        if (ParallaxSettings.Get("SOE_STOCK_JOOL_MATERIAL_SLOTS") != "1")
            return;
        var harmony = new Harmony(Owner);
        try
        {
            harmony.Patch(AccessTools.DeclaredMethod(typeof(MaterialBasedOnGraphicsSetting), "ApplyMaterials"),
                transpiler: new HarmonyMethod(typeof(SoeStockGasGiantMaterialSlots), "UseSharedSlots"));
        }
        catch (Exception exception)
        {
            harmony.UnpatchAll(Owner);
            Debug.LogException(exception);
        }
    }

    static IEnumerable<CodeInstruction> UseSharedSlots(IEnumerable<CodeInstruction> instructions)
    {
        var getMaterials = AccessTools.PropertyGetter(typeof(Renderer), "materials");
        var guardedGetter = AccessTools.DeclaredMethod(typeof(SoeStockGasGiantMaterialSlots), "GetSlots");
        var code = instructions.ToList();
        int at = code.FindIndex(instruction => instruction.Calls(getMaterials));
        if (at < 0 || code.Count(instruction => instruction.Calls(getMaterials)) != 1 ||
            code[at].labels.Count != 0 || code[at].blocks.Count != 0)
            throw new InvalidOperationException("Unexpected stock material swap call site");
        code[at] = new CodeInstruction(OpCodes.Ldarg_0);
        code.Insert(at + 1, new CodeInstruction(OpCodes.Call, guardedGetter));
        return code;
    }

    static Material[] GetSlots(MeshRenderer renderer, MaterialBasedOnGraphicsSetting settings)
    {
        var name = renderer.gameObject.name;
        if ((name == "Jool" || name == "Jool(Clone)") &&
            renderer.GetComponent<GasGiantMaterialControls>() != null)
        {
            var shared = renderer.sharedMaterials;
            if (shared.Length == 1)
            {
                int quality = GameSettings.TERRAIN_SHADER_QUALITY;
                var swaps = settings.materialSwaps;
                for (int i = 0; i < swaps.Count; i++)
                {
                    var swap = swaps[i];
                    if (swap == null || swap.materialToBeSwappedIndex != 0 ||
                        !HasReplacement(swap, quality))
                        continue;
                    // The stock method overwrites the only slot. Its temporary
                    // per-renderer clone would be discarded by the same call.
                    Debug.Log("[SOE Jool Material Slots] copies avoided=" + ++avoidedCopies);
                    return shared;
                }
            }
        }
        return renderer.materials;
    }

    static bool HasReplacement(MaterialBasedOnGraphicsSetting.MaterialSwapInformation swap, int quality)
    {
        return (quality >= 3 && swap.ultraQualityMaterial != null) ||
               (quality >= 2 && swap.highQualityMaterial != null) ||
               (quality >= 1 && swap.mediumQualityMaterial != null) ||
               swap.lowQualityMaterial != null;
    }
}
