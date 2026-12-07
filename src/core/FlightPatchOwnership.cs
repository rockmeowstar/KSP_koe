using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace StockOverEngineering
{
    internal static class FlightPatchOwnership
    {
        internal static bool Available(MethodBase target, string feature)
        {
            if (target == null)
            {
                Debug.LogWarning("[SOE Ownership] " + feature + " entry point unavailable");
                return false;
            }
            var patches = Harmony.GetPatchInfo(target);
            if (patches == null) return true;
            if (CanShareReviewedPostfix(target, patches))
            {
                Debug.Log("[SOE Ownership] " + feature + " composed with KSPCommunityFixes");
                return true;
            }
            var callbacks = patches.Prefixes.Concat(patches.Postfixes).Concat(patches.Transpilers)
                .Concat(patches.Finalizers)
                .Select(patch => patch.owner + ":" + patch.PatchMethod.DeclaringType + "." + patch.PatchMethod.Name);
            Debug.Log("[SOE Ownership] " + feature + " kept with " + String.Join(", ", callbacks));
            return false;
        }

        private static bool CanShareReviewedPostfix(MethodBase target, Patches patches)
        {
            string expected;
            if (target.DeclaringType == typeof(Part) && target.Name == "OnDestroy")
                expected = "KSPCommunityFixes.Performance.MemoryLeaks.Part_OnDestroy_Postfix";
            else if (target.DeclaringType == typeof(ModuleInventoryPart) && target.Name == "OnStart")
                expected = "KSPCommunityFixes.UI.PAWCollapsedInventories.ModuleInventoryPart_OnStart_Postfix";
            else
                return false;
            if (patches.Prefixes.Count != 0 || patches.Transpilers.Count != 0 || patches.Finalizers.Count != 0 ||
                patches.Postfixes.Count != 1)
                return false;
            var postfix = patches.Postfixes[0];
            var method = postfix.PatchMethod;
            return postfix.owner == "KSPCommunityFixes" && method.DeclaringType != null &&
                method.DeclaringType.Assembly.GetName().Name == "KSPCommunityFixes" &&
                method.DeclaringType.FullName + "." + method.Name == expected;
        }
    }
}
