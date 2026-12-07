using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

internal static class StockTextureSlotOwnership
{
    static readonly ConditionalWeakTable<Material, Dictionary<int, object>> slots =
        new ConditionalWeakTable<Material, Dictionary<int, object>>();

    internal static void Install(Harmony harmony)
    {
        foreach (var property in new[] { typeof(int), typeof(string) })
        {
            PatchSetter(harmony, property, new[] { property, typeof(Texture) });
            PatchSetter(harmony, property, new[] { property, typeof(RenderTexture), typeof(RenderTextureSubElement) });
        }
    }

    static void PatchSetter(Harmony harmony, Type property, Type[] parameters)
    {
        var target = AccessTools.DeclaredMethod(typeof(Material), "SetTexture", parameters);
        if (target == null || target.GetMethodBody() == null)
            throw new MissingMethodException("Material.SetTexture managed overloads");
        harmony.Patch(target, prefix: new HarmonyMethod(typeof(StockTextureSlotOwnership),
            property == typeof(int) ? "BeforeNumeric" : "BeforeNamed"));
    }

    internal static void Mark(Material material, int property, object owner)
    {
        slots.GetOrCreateValue(material)[property] = owner;
    }

    internal static bool Owns(Material material, int property, object owner)
    {
        Dictionary<int, object> materialSlots;
        object live;
        return material != null && slots.TryGetValue(material, out materialSlots) &&
            materialSlots.TryGetValue(property, out live) && ReferenceEquals(live, owner);
    }

    internal static void Forget(Material material, int property, object owner)
    {
        if (Owns(material, property, owner))
            BeforeNumeric(material, property);
    }

    static void BeforeNumeric(Material __instance, int __0)
    {
        Dictionary<int, object> materialSlots;
        if (slots.TryGetValue(__instance, out materialSlots))
        {
            materialSlots.Remove(__0);
            if (materialSlots.Count == 0)
                slots.Remove(__instance);
        }
    }

    static void BeforeNamed(Material __instance, string __0)
    {
        Dictionary<int, object> materialSlots;
        if (__0 != null && slots.TryGetValue(__instance, out materialSlots) &&
            materialSlots.Remove(Shader.PropertyToID(__0)) && materialSlots.Count == 0)
            slots.Remove(__instance);
    }
}
