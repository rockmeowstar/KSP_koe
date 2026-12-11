using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

[KSPAddon(KSPAddon.Startup.Instantly, true)]
public sealed class BurstPqsStartupGuard : MonoBehaviour
{
    private const string Owner = "koe.compatibility.burstpqs-startup-guard";

    private void Awake()
    {
        try
        {
            if (!AppDomain.CurrentDomain.GetAssemblies().Any(assembly => assembly.GetName().Name == "BurstPQS"))
                return;

            var startAddon = AccessTools.DeclaredMethod(typeof(AddonLoader), "StartAddon",
                new[] { typeof(AssemblyLoader.LoadedAssembly), typeof(Type), typeof(KSPAddon), typeof(KSPAddon.Startup) });
            if (startAddon == null)
                throw new MissingMethodException("AddonLoader", "StartAddon");

            var harmony = new Harmony(Owner);
            harmony.Patch(startAddon, prefix: new HarmonyMethod(typeof(BurstPqsStartupGuard), "AllowAddon"));

            // Addons scheduled for Instantly can already have run Awake. Stop
            // their pending Start and remove any patches they installed there.
            int stopped = 0;
            foreach (MonoBehaviour addon in Resources.FindObjectsOfTypeAll<MonoBehaviour>())
            {
                if (addon == null || !IsBurstPqsAssembly(addon.GetType().Assembly))
                    continue;
                addon.enabled = false;
                Destroy(addon);
                ++stopped;
            }

            int removed = 0;
            foreach (MethodBase target in Harmony.GetAllPatchedMethods().ToArray())
            {
                Patches patches = Harmony.GetPatchInfo(target);
                if (patches == null)
                    continue;
                var earlyPatches = patches.Prefixes.Concat(patches.Postfixes)
                    .Concat(patches.Transpilers).Concat(patches.Finalizers);
                foreach (var patch in earlyPatches)
                {
                    if (patch.PatchMethod == null || !IsBurstPqsAssembly(patch.PatchMethod.DeclaringType.Assembly))
                        continue;
                    harmony.Unpatch(target, patch.PatchMethod);
                    ++removed;
                }
            }

            Debug.Log("[KOE BurstPQS Guard] BurstPQS startup disabled. Early addons stopped=" + stopped +
                      ", early patches removed=" + removed);
        }
        catch (Exception error)
        {
            Debug.LogError("[KOE BurstPQS Guard] Could not disable BurstPQS: " + error);
        }
        finally
        {
            Destroy(this);
        }
    }

    private static bool AllowAddon(Type __1)
    {
        return !IsBurstPqsAssembly(__1.Assembly);
    }

    private static bool IsBurstPqsAssembly(Assembly assembly)
    {
        string name = assembly.GetName().Name;
        return name == "BurstPQS" || name == "Kopernicus.BurstPQS" ||
               name.StartsWith("BurstPQS.", StringComparison.Ordinal);
    }
}
