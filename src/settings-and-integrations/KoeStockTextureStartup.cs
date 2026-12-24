using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Rendering;

internal static class KoeStockTextureSettings
{
    internal static string Get(string key)
    {
        switch (key)
        {
            case "SOE_STOCK_SCALED_NATIVE_PROBE":
            case "SOE_STOCK_SCENERY_EVICTION":
            case "SOE_STOCK_FACILITY_EVICTION":
            case "SOE_STOCK_FACILITY_MASKS":
            case "SOE_STOCK_LANDMARK_EVICTION":
            case "SOE_STOCK_FACILITY_EFFECTS":
            case "SOE_STOCK_SLICED_SCENERY":
            case "SOE_STOCK_WATER_EFFECTS":
            case "SOE_STOCK_PART_VARIANT_EVICTION":
                return "1";
            default:
                return null;
        }
    }
}

[KSPAddon(KSPAddon.Startup.MainMenu, true)]
public sealed class KoeStockTextureStartup : MonoBehaviour
{
    const string Owner = "koe.stock.texture-residency";
    readonly List<Harmony> hooks = new List<Harmony>();
    StockScaledTextureResidency residency;
    StockDormantPartTextures parts;
    StockFallbackAtlasResidency fonts;
    bool quitting;

    IEnumerator Start()
    {
        if (!DesktopGraphics.SupportsTextureUploads(Application.platform, SystemInfo.graphicsDeviceType))
            yield break;
#if KOE_RETOOLED
        if (!Koe.Retooled.RetooledRuntime.IsSupported(Versioning.version_major, Versioning.version_minor,
                Application.unityVersion, AppDomain.CurrentDomain.GetAssemblies()) ||
            !(Koe.Retooled.RetooledRuntime.IsReviewedAssembly(typeof(Versioning).Assembly) ||
              Koe.Retooled.RetooledRuntime.IsStableDistribution(typeof(Versioning).Assembly)) ||
            !Koe.Retooled.RetooledOptions.Enabled("loading"))
            yield break;
#else
        if (Versioning.version_major != 1 || Versioning.version_minor != 12 || Versioning.Revision != 5)
            yield break;
#endif

        while (FlightGlobals.Bodies == null || FlightGlobals.Bodies.Count == 0)
            yield return null;
#if KOE_RETOOLED
        var directory = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(
            typeof(KoeStockTextureStartup).Assembly.Location)), "PluginData", "Parallax");
#else
        var directory = Path.Combine(KSPUtil.ApplicationRootPath, "GameData",
                                     "KerbalOverEngineering", "PluginData", "Parallax");
#endif
        if (!Install("ownership", StockTextureSlotOwnership.Install))
            yield break;
        if (Install("scaled", harmony =>
            residency = new StockScaledTextureResidency(this, harmony, Path.Combine(directory, "stock-textures.tsv"))))
            Debug.Log("[KOE Stock Texture Residency] Independent stock path active");
        if (Install("parts", harmony => parts = new StockDormantPartTextures(this, harmony)))
            Debug.Log("[KOE Stock Texture Residency] Independent part textures active");
        if (Install("fonts", harmony => fonts = new StockFallbackAtlasResidency(this, harmony)))
            Debug.Log("[KOE Stock Texture Residency] Independent fallback atlases active");
        GameEvents.onGameSceneLoadRequested.Add(SceneSwitch);
        DontDestroyOnLoad(gameObject);
    }

    bool Install(string name, Action<Harmony> install)
    {
        var harmony = new Harmony(Owner + "." + name);
        try
        {
            install(harmony);
            hooks.Add(harmony);
            return true;
        }
        catch (Exception error)
        {
            harmony.UnpatchAll(harmony.Id);
            Debug.LogError("[KOE Stock Texture Residency] " + name + ": " + error);
            return false;
        }
    }

    void SceneSwitch(GameScenes destination)
    {
        if (residency != null)
            residency.SceneSwitch(destination);
        if (parts != null)
            parts.SceneSwitch(destination);
    }

    void OnApplicationQuit()
    {
        quitting = true;
    }

    void Update()
    {
        if (residency != null)
        {
            residency.Update();
            StockPqsFarBuildBudget.RunAhead();
        }
    }

    void OnDestroy()
    {
        GameEvents.onGameSceneLoadRequested.Remove(SceneSwitch);
        if (residency != null)
            residency.Dispose();
        if (parts != null)
            parts.Dispose(quitting);
        if (fonts != null)
            fonts.Dispose();
        foreach (var harmony in hooks)
            harmony.UnpatchAll(harmony.Id);
    }
}
