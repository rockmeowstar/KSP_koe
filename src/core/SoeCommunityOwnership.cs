using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

// These add-ons run in Awake, before KSPCF finishes processing ModuleManager
// settings. Reserve overlapping entry points from the installed package at that time.
internal static class SoeCommunityOwnership
{
    private static readonly HashSet<string> reported = new HashSet<string>();

    internal static Assembly Installed
    {
        get
        {
            return AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(
                assembly => assembly.GetName().Name == "KSPCommunityFixes");
        }
    }

    internal static bool Available(string feature)
    {
        var community = Installed;
        if (community == null) return true;
        string patch;
        switch (feature)
        {
            case "Stock.DdsDirectUpload":
            case "Stock.DdsPrefetch":
            case "Stock.PngPipeline":
            case "Stock.DatabaseChildWaitDrain":
            case "Stock.DatabaseReadyAsyncDrain":
            case "Stock.DatabaseFrameBudget":
                patch = "KSPCFFastLoader";
                break;
            case "Stock.DlcLz4Cache":
            case "Stock.DlcEarlyPreparation":
            case "Stock.DlcFileLoad":
                patch = "ExpansionBundlePreload";
                break;
            case "Stock.ExhaustSync":
                patch = "OptimizedModuleRaycasts";
                break;
            case "Stock.PqsNoisePreparation":
                patch = "ScatterDistribution";
                break;
            default:
                return true;
        }
        if (community.GetType("KSPCommunityFixes.Performance." + patch) == null &&
            community.GetType("KSPCommunityFixes.BugFixes." + patch) == null)
            return true;
        if (reported.Add(feature))
            Debug.Log("[SOE KSPCF] " + feature + " skipped because the upstream package provides " + patch);
        return false;
    }
}
