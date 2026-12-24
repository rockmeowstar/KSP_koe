using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
#if KOE_STOCK_RESIDENCY
using ParallaxSettings = KoeStockTextureSettings;
#else
using KSPTextureLoader;
using Parallax;
#endif
using Upgradeables;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

// Isolated-profile experiment. A stock view gets its original material slots back
// before it can clone or draw them. The main flight renderer keeps its Parallax assets.
internal sealed class StockScaledTextureResidency
{
    const string Log = "[SOE Stock Scaled Residency] ";
    static StockScaledTextureResidency current;
    static readonly MethodInfo NativeReload = AccessTools.DeclaredMethod(typeof(UnityEngine.Object),
                                                                           "ForceLoadFromInstanceID");
    static readonly MethodInfo PersistentCheck = AccessTools.DeclaredMethod(typeof(UnityEngine.Object), "IsPersistent");
    readonly MonoBehaviour host;
    readonly StockScaledTextureDefinition[] index;
    readonly HashSet<string> indexedNames;
    readonly bool gasIndexed;
#if KOE_STOCK_RESIDENCY
    KoeTextureReplacement replacement = KoeTextureReplacement.Current;
    Harmony replacementHooks;
    Harmony kopernicusHooks;
    string gasRgba { get { return replacement == null ? null : replacement.GasRgba(); } }
#else
    readonly string gasRgba;
#endif
    CelestialBody gasBody;
    Renderer gasRenderer;
    bool gasFailed;
    readonly List<Retired> retired = new List<Retired>();
    readonly HashSet<int> rebuiltIds = new HashSet<int>();
    readonly bool nativeProbe = ParallaxSettings.Get("SOE_STOCK_SCALED_NATIVE_PROBE") == "1";
    readonly bool sceneryEnabled = ParallaxSettings.Get("SOE_STOCK_SCENERY_EVICTION") == "1";
    readonly bool facilitiesEnabled = ParallaxSettings.Get("SOE_STOCK_FACILITY_EVICTION") == "1";
    readonly bool detachedCities = ParallaxSettings.Get("SOE_STOCK_LANDMARK_EVICTION") == "1";
#if KOE_STOCK_RESIDENCY
    bool replacedTerrain { get { return replacement != null; } }
    bool initialSpaceCenterRetirement { get { return replacement != null && replacement.InitialSpaceCenterReady(); } }
#else
    readonly bool replacedTerrain = ParallaxSettings.Get("SOE_STOCK_TERRAIN_EVICTION") == "1";
    readonly bool initialSpaceCenterRetirement = StockGalaxyCubemap.PreparedPack != null ||
        Environment.GetEnvironmentVariable("SOE_STOCK_KSC_INITIAL_RETIREMENT") == "1";
#endif
    readonly bool qualityVariants = ParallaxSettings.Get("SOE_STOCK_QUALITY_EVICTION") == "1";
    readonly bool facilityVariants = ParallaxSettings.Get("SOE_STOCK_FACILITY_VARIANTS") == "1";
    readonly bool facilityMasks = ParallaxSettings.Get("SOE_STOCK_FACILITY_MASKS") == "1";
    readonly bool facilityEffects = ParallaxSettings.Get("SOE_STOCK_FACILITY_EFFECTS") == "1";
    readonly bool slicedScenery = ParallaxSettings.Get("SOE_STOCK_SLICED_SCENERY") == "1";
    readonly GameObject waterEffectPrefab;
    int retiredWaterTextures;
    readonly Dictionary<PQS, PQSMod> terrainGates = new Dictionary<PQS, PQSMod>();
    readonly StockPqsMapPrewarm pqsMapPrewarm;
#if !KOE_STOCK_RESIDENCY
    readonly ParallaxScatterShaderPrewarm shaderPrewarm;
    static readonly FieldInfo HasTerrainShader = AccessTools.DeclaredField(typeof(PQSMod_Parallax), "hasTerrainShader");
#endif
    bool armed;
    bool leaving;
    CelestialBody scannedBody;
    int textureRevision;
    int scannedRevision = -1;
    bool topologyDirty;
    int protectedFrame = -1;
    bool ownerGraphDirty;
    int ownerFrame = -1;
    int ownerEpoch;
    int[] ownerEdges = new int[0];
    int[] ownerStamps = new int[0];
    Renderer[] ownerRenderers = new Renderer[0];
    GameObject[] ownerObjects = new GameObject[0];
    int releasedEdges;
    int reportedOwnerCount = -1;
    int reportedEdgeCount = -1;
    string landmarkWarmRole;
    string rocWarmRole;
    string facilityWarmRole;
    string waterWarmRole;
    string landmarkPin;
    string rocPin;
    string facilityPin;
    string waterPin;
    CelestialBody pinBody;
    float landmarkPinUntil;
    int landmarkWarmFrames, landmarkWarmCount;
    double landmarkWarmPeakMs;

    internal StockScaledTextureResidency(MonoBehaviour host, Harmony harmony, string indexPath
#if !KOE_STOCK_RESIDENCY
                                         , ParallaxScatterShaderPrewarm shaderPrewarm
#endif
                                         )
    {
        this.host = host;
#if !KOE_STOCK_RESIDENCY
        this.shaderPrewarm = shaderPrewarm;
#endif
        index = StockScaledTextureDefinition.Load(indexPath).Where(HasStockTextureSource).ToArray();
        indexedNames = new HashSet<string>(index.Select(definition => definition.Name), StringComparer.Ordinal);
        gasIndexed = index.Any(entry => entry.IsGasGiant);
#if !KOE_STOCK_RESIDENCY
        gasRgba = ParallaxSettings.Get("SOE_STOCK_JOOL_RGBA");
#endif
        if (gasIndexed && NativeReload == null)
            throw new MissingMethodException("Stock gas giant requires native fallback");
        harmony.Patch(AccessTools.DeclaredMethod(typeof(MapView), "EnterMapView"),
                      postfix: new HarmonyMethod(typeof(StockScaledTextureResidency), "EnterMap"));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(MapView), "ExitMapView"),
                      postfix: new HarmonyMethod(typeof(StockScaledTextureResidency), "ExitMap"));
        harmony.Patch(AccessTools.DeclaredMethod(typeof(PSystemManager), "SpawnBody"),
                      prefix: new HarmonyMethod(typeof(StockScaledTextureResidency), "BeforeSpawn"));
        if (sceneryEnabled)
        {
            if (NativeReload == null || PersistentCheck == null)
                throw new MissingMethodException("Stock scenery requires native asset identity");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PQSCity.LODRange), "SetActive"),
                          prefix: new HarmonyMethod(typeof(StockScaledTextureResidency), "BeforeCity"));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PQSCity2.LodObject), "SetActive"),
                          prefix: new HarmonyMethod(typeof(StockScaledTextureResidency), "BeforeCity2"));
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PQSROCControl), "OnSphereStarted"),
                          prefix: new HarmonyMethod(typeof(StockScaledTextureResidency), "BeforeRocs"));
            if (facilitiesEnabled || facilityVariants)
            {
                harmony.Patch(AccessTools.DeclaredMethod(typeof(UpgradeableObject.UpgradeLevel), "Spawn"),
                              prefix: new HarmonyMethod(typeof(StockScaledTextureResidency), "BeforeFacility"));
            }
            if (facilitiesEnabled || detachedCities)
                harmony.Patch(AccessTools.DeclaredMethod(typeof(PQS), "EnableSphere"),
                              prefix: new HarmonyMethod(typeof(StockScaledTextureResidency), "BeforeSphere"));
            if (facilitiesEnabled && facilityEffects)
                harmony.Patch(AccessTools.DeclaredMethod(typeof(DestructibleBuilding), "spawnVFX"),
                              prefix: new HarmonyMethod(typeof(StockScaledTextureResidency), "BeforeBuildingEffect"));
            if (ParallaxSettings.Get("SOE_STOCK_WATER_EFFECTS") == "1")
            {
                waterEffectPrefab = AssetBase.GetPrefab("WaterFX");
                if (waterEffectPrefab != null)
                    harmony.Patch(AccessTools.DeclaredMethod(typeof(ModuleSurfaceFX), "GetSurfaceFX"),
                                  prefix: new HarmonyMethod(typeof(StockScaledTextureResidency), "BeforeWaterEffect"));
            }
        }
#if KOE_STOCK_RESIDENCY
        if (replacement != null)
        {
            replacementHooks = new Harmony(harmony.Id + ".terrain-replacement");
            try
            {
                if (NativeReload == null || PersistentCheck == null)
                    throw new MissingMemberException("Stock terrain fallback contract");
                replacementHooks.Patch(AccessTools.DeclaredMethod(typeof(PQS), "AssignQuad"),
                    prefix: new HarmonyMethod(typeof(StockScaledTextureResidency), "BeforeAssignQuad"));
                replacementHooks.Patch(replacement.QuadBuilt,
                    finalizer: new HarmonyMethod(typeof(StockScaledTextureResidency), "CheckReplacementQuad"));
            }
            catch (Exception error)
            {
                replacementHooks.UnpatchAll(replacementHooks.Id);
                replacementHooks = null;
                replacement = null;
                Debug.LogError("[KOE Stock Texture Residency] Terrain adapter: " + error);
            }
        }
#else
        if (replacedTerrain)
        {
            if (NativeReload == null || PersistentCheck == null)
                throw new MissingMemberException("Stock terrain fallback contract");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PQS), "AssignQuad"),
                          prefix: new HarmonyMethod(typeof(StockScaledTextureResidency), "BeforeAssignQuad"));
            if (HasTerrainShader == null)
                throw new MissingMemberException("Parallax terrain shader");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(PQSMod_Parallax), "OnQuadBuilt"),
                          finalizer: new HarmonyMethod(typeof(StockScaledTextureResidency), "CheckParallaxQuad"));
        }
#endif
        if (qualityVariants || facilityMasks)
        {
            if (NativeReload == null || PersistentCheck == null)
                throw new MissingMemberException("Stock quality material identity");
            harmony.Patch(AccessTools.DeclaredMethod(typeof(MaterialBasedOnGraphicsSetting), "ApplyMaterials"),
                          prefix: new HarmonyMethod(typeof(StockScaledTextureResidency), "BeforeQualitySwap"));
        }
#if KOE_STOCK_RESIDENCY
        if (replacedTerrain && AccessTools.TypeByName("Kopernicus.OnDemand.PQSMod_OnDemandHandler") != null)
        {
            kopernicusHooks = new Harmony(harmony.Id + ".kopernicus-pqs");
            try { pqsMapPrewarm = new StockPqsMapPrewarm(kopernicusHooks); }
            catch (Exception error)
            {
                kopernicusHooks.UnpatchAll(kopernicusHooks.Id);
                kopernicusHooks = null;
                Debug.LogError("[KOE Stock Texture Residency] Kopernicus adapter: " + error);
            }
        }
        if (replacedTerrain)
            StockPqsFarBuildBudget.Install();
#else
        if (ParallaxSettings.Get("SOE_KOPERNICUS_PQS_PREWARM") == "1")
            pqsMapPrewarm = new StockPqsMapPrewarm(harmony);
        if (ParallaxSettings.Get("SOE_STOCK_PQS_FIXED_POINT") == "1")
            StockPqsFixedPoint.Install(harmony);
        if (ParallaxSettings.Get("SOE_STOCK_PQS_FAR_BUILD") == "1")
            StockPqsFarBuildBudget.Install();
#endif
        if (sceneryEnabled)
            GameEvents.onVesselSOIChanged.Add(BodyChanged);
        current = this;
        Camera.onPreCull += ProtectDraws;
        SceneManager.sceneLoaded += SceneLoaded;
        GameEvents.onLevelWasLoadedGUIReady.Add(SpaceCenterReady);
        GameEvents.onFlightReady.Add(FlightReady);
        Arm();
    }

    static bool HasStockTextureSource(StockScaledTextureDefinition entry)
    {
        if (Path.GetFileName(entry.Source) == entry.Source && entry.Offset >= 0 && entry.Length > 0)
        {
            var source = new FileInfo(Path.Combine(StockScaledTextureDefinition.DataRoot, entry.Source));
            if (source.Exists && source.Length - entry.Length >= entry.Offset &&
                (Application.platform == RuntimePlatform.WindowsPlayer ||
                 SystemInfo.SupportsTextureFormat((TextureFormat)entry.Format)))
                return true;
        }
        Debug.LogWarning(Log + "kept original texture; source range differs: " + entry.Name);
        return false;
    }

    static void EnterMap()
    {
        if (current != null)
        {
            current.topologyDirty = true;
            if (current.gasIndexed)
                current.WarmGasGiant(true);
        }
    }

    static void ExitMap()
    {
        if (current != null)
            current.Arm();
    }

    static void BeforeSpawn(PSystemBody body)
    {
        if (current != null && body != null && body.celestialBody != null)
            current.RestoreBody(body.celestialBody.bodyName);
    }

    static void BeforeCity(PQSCity.LODRange __instance, bool active)
    {
        if (current != null && active)
        {
            current.RestoreRoots(__instance.renderers, "city LOD");
            current.RestoreRoots(__instance.objects, "city LOD");
        }
    }

    static void BeforeCity2(PQSCity2.LodObject __instance, bool active)
    {
        if (current != null && active)
            current.RestoreRoots(__instance.objects, "city LOD");
    }

    static void BeforeRocs(PQSROCControl __instance)
    {
        if (current != null && !string.IsNullOrEmpty(__instance.currentCBName))
            current.RestoreRole("roc:" + __instance.currentCBName);
    }

    static void BeforeFacility(UpgradeableObject.UpgradeLevel __instance)
    {
        if (current != null && __instance.facilityPrefab != null)
            current.RestoreRoots(new[] { __instance.facilityPrefab }, "facility spawn");
    }

    static void BeforeBuildingEffect(VFXSequencer __0)
    {
        if (current != null && __0 != null)
            current.RestoreRoots(new[] { __0.gameObject }, "building effect spawn");
    }

    static void BeforeWaterEffect(GameObject __1)
    {
        if (current == null || current.retiredWaterTextures == 0 || __1 != current.waterEffectPrefab)
            return;
        for (int i = current.retired.Count - 1; i >= 0; i--)
            if (current.retired[i].WaterEffect)
                current.Restore(i, "water effect spawn");
    }

    static void BeforeSphere(PQS __instance)
    {
        if (current == null || current.retired.Count == 0)
            return;
        var body = __instance.GetComponentInParent<CelestialBody>();
        if (body != null)
        {
            current.RestoreRole("facility:" + body.bodyName);
            current.RestoreRole("landmark:" + body.bodyName);
        }
    }

    static void BeforeAssignQuad(PQS __instance)
    {
        if (current == null)
            return;
        PQSMod mod;
        if (current.terrainGates.TryGetValue(__instance, out mod) &&
            (mod == null || !mod.modEnabled || !mod.isActiveAndEnabled))
            current.RestoreTerrain(__instance);
    }

#if KOE_STOCK_RESIDENCY
    static void CheckReplacementQuad(PQSMod __instance, Exception __exception)
#else
    static void CheckParallaxQuad(PQSMod_Parallax __instance, Exception __exception)
#endif
    {
        if (current != null && __exception != null)
            current.RestoreTerrain(__instance.sphere);
    }

    static void BeforeQualitySwap(MaterialBasedOnGraphicsSetting __instance)
    {
        if (current == null || __instance.materialSwaps == null)
            return;
        bool haveVariants = current.retired.Any(item => item.QualityVariant ||
            current.facilityMasks && item.SceneryRoles != null);
        if (!haveVariants)
            return;
        int quality = GameSettings.TERRAIN_SHADER_QUALITY;
        foreach (var swap in __instance.materialSwaps)
        {
            var material = SelectedQuality(swap, quality);
            if (material == null)
                continue;
            for (int i = current.retired.Count - 1; i >= 0; i--)
            {
                var item = current.retired[i];
                if (item.Slots.Any(slot => slot.Material == material &&
                    (item.QualityVariant || slot.StockSceneryTemplate)))
                    current.Restore(i, "stock quality change");
            }
        }
    }

    static Material SelectedQuality(MaterialBasedOnGraphicsSetting.MaterialSwapInformation swap, int quality)
    {
        if (swap == null)
            return null;
        if (quality >= 3 && swap.ultraQualityMaterial != null)
            return swap.ultraQualityMaterial;
        if (quality >= 2 && swap.highQualityMaterial != null)
            return swap.highQualityMaterial;
        if (quality >= 1 && swap.mediumQualityMaterial != null)
            return swap.mediumQualityMaterial;
        return swap.lowQualityMaterial;
    }

    void RestoreTerrain(PQS sphere)
    {
        terrainGates.Remove(sphere);
        for (int i = retired.Count - 1; i >= 0; i--)
            if (retired[i].TerrainSpheres != null && retired[i].TerrainSpheres.Contains(sphere))
                Restore(i, "stock terrain fallback");
    }

    void BodyChanged(GameEvents.HostedFromToAction<Vessel, CelestialBody> change)
    {
        if (change.host == FlightGlobals.ActiveVessel)
        {
            QueueLandmarkWarm(change.to);
            Arm();
        }
    }

    internal void SceneSwitch(GameScenes destination)
    {
#if KOE_STOCK_RESIDENCY
        StockPqsFarBuildBudget.Clear();
#endif
        bool spaceCenter = destination == GameScenes.SPACECENTER;
        leaving = true;
        topologyDirty = true;
        if (destination != GameScenes.FLIGHT)
            scannedBody = null;
        landmarkWarmRole = null;
        rocWarmRole = null;
        facilityWarmRole = null;
        waterWarmRole = null;
        landmarkPin = null;
        rocPin = null;
        facilityPin = null;
        waterPin = null;
        pinBody = null;
        if (pqsMapPrewarm != null)
            pqsMapPrewarm.Cue(null);
        // The draw guard still restores Jool if an active renderer needs the original material.
        if (gasIndexed && destination != GameScenes.FLIGHT && !spaceCenter)
            for (int i = retired.Count - 1; i >= 0; i--)
                if (retired[i].GasGiant)
                    Restore(i, "gas giant scene change");
        if (replacedTerrain && spaceCenter)
        {
            // The space center can use Kerbin's fallback terrain. Other bodies keep their
            // existing PQS and draw guards until flight, tracking station, or another scene.
            var home = FlightGlobals.GetHomeBody();
            if (home != null && home.pqsController != null)
                RestoreTerrain(home.pqsController);
        }
        else if (replacedTerrain && destination != GameScenes.FLIGHT)
        {
            for (int i = retired.Count - 1; i >= 0; i--)
                if (retired[i].TerrainSpheres != null)
                    Restore(i, "terrain scene change");
            terrainGates.Clear();
        }
        if (destination != GameScenes.FLIGHT && destination != GameScenes.SPACECENTER &&
            destination != GameScenes.TRACKSTATION)
            RestoreAll("unsupported scene " + destination);
    }

    void SceneLoaded(Scene scene, LoadSceneMode mode)
    {
        topologyDirty = true;
    }

    void SpaceCenterReady(GameScenes scene)
    {
        if (!initialSpaceCenterRetirement || scene != GameScenes.SPACECENTER || retired.Count != 0)
            return;
        leaving = false;
        Debug.Log(Log + "preparing first space center");
        Arm();
    }

    void FlightReady()
    {
        leaving = false;
        if (scannedBody != FlightGlobals.currentMainBody || scannedRevision != textureRevision)
            Arm();
    }

    internal void Dispose()
    {
        leaving = true;
        Camera.onPreCull -= ProtectDraws;
        SceneManager.sceneLoaded -= SceneLoaded;
        GameEvents.onLevelWasLoadedGUIReady.Remove(SpaceCenterReady);
        GameEvents.onFlightReady.Remove(FlightReady);
        if (sceneryEnabled)
            GameEvents.onVesselSOIChanged.Remove(BodyChanged);
#if KOE_STOCK_RESIDENCY
        if (replacementHooks != null)
            replacementHooks.UnpatchAll(replacementHooks.Id);
        if (kopernicusHooks != null)
            kopernicusHooks.UnpatchAll(kopernicusHooks.Id);
#endif
        current = null;
    }

    internal void Update()
    {
        if (gasIndexed && !leaving && HighLogic.LoadedSceneIsFlight)
            WarmGasGiant(false);
        if ((detachedCities || facilityMasks || pqsMapPrewarm != null ||
#if !KOE_STOCK_RESIDENCY
             shaderPrewarm != null ||
#else
             replacedTerrain ||
#endif
             waterEffectPrefab != null) &&
            !leaving && HighLogic.LoadedSceneIsFlight)
        {
            if ((Time.frameCount & 7) == 0)
                WarmNextOrbit();
            if (landmarkWarmRole != null)
                WarmLandmarkFrame();
        }
        if (!nativeProbe)
        {
            PrepareOwnerGraph();
            int reads = 0;
            foreach (var item in retired)
            {
                if (item.Read != null && item.Read.IsCompleted && !HasActiveOwner(item))
                    item.Read = null;
                if (item.Read != null)
                    reads++;
            }
            BeginVisibleReads(reads);
        }
    }

    void WarmNextOrbit()
    {
        var vessel = FlightGlobals.ActiveVessel;
        var next = vessel == null || vessel.orbit == null ? null : vessel.orbit.nextPatch;
        CelestialBody target = null;
        if (next != null && next.referenceBody != null && next.referenceBody != vessel.mainBody)
        {
            double seconds = next.StartUT - Planetarium.GetUniversalTime();
            double lookahead = facilityMasks && next.referenceBody.bodyName == "Kerbin" ? 12 : 4;
            if (seconds >= 0 && seconds <= lookahead * Math.Max(1f, TimeWarp.CurrentRate))
                target = next.referenceBody;
        }
        if (target != null && landmarkWarmRole == null)
            QueueLandmarkWarm(target);
        if ((facilityMasks || waterEffectPrefab != null) && target == null && landmarkWarmRole == null && pinBody != null &&
            Time.realtimeSinceStartup >= landmarkPinUntil)
        {
            if (pinBody != FlightGlobals.currentMainBody)
                Arm();
            pinBody = null;
            landmarkPin = null;
            rocPin = null;
            facilityPin = null;
            waterPin = null;
        }
        if (pqsMapPrewarm != null)
            pqsMapPrewarm.Cue(target);
#if KOE_STOCK_RESIDENCY
        if (replacement != null)
            replacement.CueTerrain(target);
#else
        if (shaderPrewarm != null)
            shaderPrewarm.Cue(target);
#endif
    }

    internal static bool PrepareLandmarkDestination(CelestialBody body)
    {
        if (current == null || body == null)
            return true;
        current.QueueLandmarkWarm(body);
        bool gasReady = !current.gasIndexed ||
            (body.bodyName != "Jool" && (body.referenceBody == null || body.referenceBody.bodyName != "Jool")) ||
            current.WarmGasGiant(true);
        return gasReady && current.landmarkWarmRole != "landmark:" + body.bodyName;
    }

    float GasAngularSize()
    {
        if (gasRenderer == null)
        {
            gasBody = FlightGlobals.GetBodyByName("Jool");
            if (gasBody != null && gasBody.scaledBody != null)
                gasRenderer = gasBody.scaledBody.GetComponent<Renderer>();
        }
        var scaled = ScaledCamera.Instance;
        return gasRenderer == null || scaled == null || scaled.cam == null ? float.PositiveInfinity :
            ScaledSpaceFader.GetAngularSize(gasRenderer.transform, gasRenderer, scaled.cam);
    }

    bool GasCanRetire(StockScaledTextureDefinition definition)
    {
        return !gasFailed && GasAngularSize() < 0.25f &&
               (definition.Format != (int)TextureFormat.RGB24 || !string.IsNullOrEmpty(gasRgba));
    }

    bool WarmGasGiant(bool force)
    {
        for (int i = retired.Count - 1; i >= 0; i--)
        {
            var item = retired[i];
            if (!item.GasGiant)
                continue;
#if KOE_STOCK_RESIDENCY
            if (replacement == null)
            {
                if (force || MapView.MapIsEnabled || GasAngularSize() >= 0.4f)
                    Restore(i, "gas giant prewarm");
                return false;
            }
#endif
            if (item.GasRequest == null)
            {
                if (!force && !MapView.MapIsEnabled && GasAngularSize() < 0.4f)
                    return false;
                try
                {
#if KOE_STOCK_RESIDENCY
                    StartGasRequest(item);
#else
                    item.StartGasRequest(gasRgba);
#endif
                    return false;
                }
                catch (Exception exception)
                {
                    gasFailed = true;
                    Debug.LogWarning(Log + "gas giant prewarm failed: " + exception.GetBaseException().Message);
                }
            }
#if KOE_STOCK_RESIDENCY
            if (item.GasRequest == null || item.GasRequest.Complete())
#else
            if (item.GasRequest == null || item.GasRequest.IsComplete)
#endif
                Restore(i, "gas giant prewarm");
            return false;
        }
        return true;
    }

    void QueueLandmarkWarm(CelestialBody body)
    {
        if ((!detachedCities && !facilityMasks && waterEffectPrefab == null) || body == null)
            return;
        string role = "landmark:" + body.bodyName;
        if (role == landmarkWarmRole)
            return;
        string rocRole = "roc:" + body.bodyName;
        string facilityRole = facilityMasks ? "facility:" + body.bodyName : null;
        string waterRole = waterEffectPrefab != null && body.ocean ? "water:" + body.bodyName : null;
        landmarkPin = role;
        rocPin = rocRole;
        facilityPin = facilityRole;
        waterPin = waterRole;
        pinBody = body;
        landmarkPinUntil = Time.realtimeSinceStartup + (facilityMasks && body.bodyName == "Kerbin" ? 16f : 8f);
        if (!retired.Any(item => HasRole(item, role) || HasRole(item, rocRole) || HasRole(item, facilityRole) ||
                                HasRole(item, waterRole)))
            return;
        landmarkWarmRole = role;
        rocWarmRole = rocRole;
        facilityWarmRole = facilityRole;
        waterWarmRole = waterRole;
        landmarkWarmFrames = 0;
        landmarkWarmCount = 0;
        landmarkWarmPeakMs = 0;
    }

    static bool HasRole(Retired item, string role)
    {
        return item.SceneryRoles != null && item.SceneryRoles.Contains(role);
    }

    void WarmLandmarkFrame()
    {
        for (int i = retired.Count - 1; i >= 0; i--)
        {
            bool roc = HasRole(retired[i], rocWarmRole);
            bool facility = HasRole(retired[i], facilityWarmRole);
            bool water = HasRole(retired[i], waterWarmRole);
            if (!roc && !facility && !water && !HasRole(retired[i], landmarkWarmRole))
                continue;
            var clock = Stopwatch.StartNew();
            Restore(i, roc ? "ROC prewarm" : facility ? "facility prewarm" :
                       water ? "water prewarm" : "landmark prewarm");
            landmarkWarmCount++;
            landmarkWarmFrames++;
            landmarkWarmPeakMs = Math.Max(landmarkWarmPeakMs, clock.Elapsed.TotalMilliseconds);
            return;
        }
        Debug.Log(Log + landmarkWarmRole + " prewarmed=" + landmarkWarmCount + " frames=" + landmarkWarmFrames +
                  " peakFrameWorkMs=" + landmarkWarmPeakMs.ToString("F2"));
        landmarkWarmRole = null;
        rocWarmRole = null;
        facilityWarmRole = null;
        waterWarmRole = null;
    }

    internal static void OnOwnerEnabled()
    {
        if (current != null)
        {
            current.protectedFrame = -1;
            current.ownerFrame = -1;
            if (!current.nativeProbe)
            {
                current.PrepareOwnerGraph();
                current.BeginVisibleReads(current.retired.Count(item => item.Read != null));
            }
        }
    }

    void BeginVisibleReads(int reads)
    {
        foreach (var item in retired)
        {
            if (reads >= 2)
                break;
            if (item.Definition != null && !item.GasGiant && item.Read == null && HasActiveOwner(item))
            {
                item.BeginRead();
                reads++;
            }
        }
    }

    void ProtectDraws(Camera camera)
    {
        if (!topologyDirty && protectedFrame == Time.frameCount)
            return;
        protectedFrame = Time.frameCount;
        if (topologyDirty && retired.Count != 0)
        {
            topologyDirty = false;
            RefreshOwners();
        }
        PrepareOwnerGraph();
        if (!nativeProbe)
            BeginVisibleReads(retired.Count(item => item.Read != null));
        for (int i = retired.Count - 1; i >= 0; i--)
        {
            var item = retired[i];
            if (!HasActiveOwner(item))
                continue;
            Restore(i, "renderer " + camera.name);
        }
    }

    void PrepareOwnerGraph()
    {
        if (ownerGraphDirty)
        {
            var ids = new Dictionary<Renderer, int>();
            var edges = new List<int>();
            var renderers = new List<Renderer>();
            var objects = new List<GameObject>();
            var unique = new HashSet<Renderer>();
            foreach (var item in retired)
            {
                item.OwnerOffset = edges.Count;
                unique.Clear();
                foreach (var slot in item.Slots)
                {
                    foreach (var renderer in slot.Owners)
                    {
                        if (renderer == null || !unique.Add(renderer))
                            continue;
                        int id;
                        if (!ids.TryGetValue(renderer, out id))
                        {
                            id = renderers.Count;
                            ids.Add(renderer, id);
                            renderers.Add(renderer);
                            objects.Add(renderer.gameObject);
                        }
                        edges.Add(id);
                    }
                }
                item.OwnerEnd = edges.Count;
            }
            ownerEdges = edges.ToArray();
            ownerRenderers = renderers.ToArray();
            ownerObjects = objects.ToArray();
            ownerStamps = new int[ownerRenderers.Length];
            releasedEdges = 0;
            ownerGraphDirty = false;
            ownerFrame = -1;
            if (ownerRenderers.Length != reportedOwnerCount || ownerEdges.Length != reportedEdgeCount)
            {
                reportedOwnerCount = ownerRenderers.Length;
                reportedEdgeCount = ownerEdges.Length;
                Debug.Log(Log + "ownerGraph renderers=" + reportedOwnerCount + " edges=" + reportedEdgeCount +
                          " hotBytes=" + (sizeof(int) * (reportedOwnerCount + reportedEdgeCount)) +
                          " ownerRefBytes=" + (2 * IntPtr.Size * reportedOwnerCount));
            }
        }
        if (ownerFrame != Time.frameCount)
        {
            ownerFrame = Time.frameCount;
            ownerEpoch += 2;
        }
    }

    bool HasActiveOwner(Retired item)
    {
        for (int i = item.OwnerOffset; i < item.OwnerEnd; i++)
        {
            int id = ownerEdges[i];
            int stamp = ownerStamps[id];
            if ((stamp & ~1) != ownerEpoch)
            {
                var owner = ownerObjects[id];
                var renderer = ownerRenderers[id];
                stamp = ownerEpoch;
                if (owner != null && owner.activeInHierarchy && renderer != null && renderer.enabled)
                    stamp |= 1;
                ownerStamps[id] = stamp;
            }
            if ((stamp & 1) != 0)
                return true;
        }
        return false;
    }

    void RefreshOwners()
    {
        var timer = Stopwatch.StartNew();
        var registered = new Dictionary<Material, List<Slot>>();
        var materials = new List<Material>();
        foreach (var item in retired)
            foreach (var slot in item.Slots)
            {
                if (slot.Material == null)
                    continue;
                List<Slot> slots;
                if (!registered.TryGetValue(slot.Material, out slots))
                {
                    slots = new List<Slot>();
                    registered.Add(slot.Material, slots);
                }
                slots.Add(slot);
                slot.Owners.Clear();
            }
        foreach (var renderer in Resources.FindObjectsOfTypeAll<Renderer>())
        {
            if (renderer == null)
                continue;
            renderer.GetSharedMaterials(materials);
            foreach (var material in materials)
            {
                List<Slot> slots;
                if (material != null && registered.TryGetValue(material, out slots))
                    foreach (var slot in slots)
                        slot.Owners.Add(renderer);
            }
        }
        if (timer.Elapsed.TotalMilliseconds >= 8)
            Debug.Log(Log + "ownerRefreshMs=" + timer.Elapsed.TotalMilliseconds.ToString("F1"));
        ownerGraphDirty = true;
    }

    void RestoreBody(string body)
    {
        string prefix = body + ".";
        for (int i = retired.Count - 1; i >= 0; i--)
            if (retired[i].Definition != null &&
                retired[i].Definition.Bindings.Any(binding => binding.StartsWith(prefix, StringComparison.Ordinal)))
                Restore(i, "spawn " + body);
    }

    void RestoreRole(string role)
    {
        for (int i = retired.Count - 1; i >= 0; i--)
            if (retired[i].SceneryRoles != null && retired[i].SceneryRoles.Contains(role))
                Restore(i, role);
    }

    void RestoreRoots(GameObject[] roots, string reason)
    {
        if (roots == null || !retired.Any(item => item.SceneryRoles != null || item.FacilityVariant))
            return;
        var materials = new HashSet<Material>();
        foreach (var root in roots)
            if (root != null)
                foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                    materials.UnionWith(renderer.sharedMaterials);
        for (int i = retired.Count - 1; i >= 0; i--)
            if ((retired[i].SceneryRoles != null || retired[i].FacilityVariant) &&
                retired[i].Slots.Any(slot => materials.Contains(slot.Material)))
                Restore(i, reason);
    }

    void RestoreAll(string reason)
    {
        if (retired.Count == 0)
            return;
        var timer = Stopwatch.StartNew();
        int count = retired.Count;
        // A synchronous fallback is intentionally measured in this experiment.
        // Process one map at a time so a scene request cannot retain the full CPU payload.
        for (int i = retired.Count - 1; i >= 0; i--)
            Restore(i, reason);
        Debug.Log(Log + "restored=" + count + " reason=" + reason + " totalMs=" +
                  timer.Elapsed.TotalMilliseconds.ToString("F1"));
    }

    void Restore(int index, string reason)
    {
        var item = retired[index];
#if KOE_STOCK_RESIDENCY
        if (!item.Slots.Any(slot => CanRestore(slot, item)))
        {
            retired.RemoveAt(index);
            textureRevision++;
            if (item.WaterEffect)
                retiredWaterTextures--;
            releasedEdges += item.OwnerEnd - item.OwnerOffset;
            return;
        }
#endif
        var timer = Stopwatch.StartNew();
        Texture texture = null;
        string source = "indexed";
        double readMs = 0;
#if KOE_STOCK_RESIDENCY
        if (replacement != null && item.GasGiant && !item.Persistent && item.GasRequest == null)
            StartGasRequest(item);
#else
        if (item.GasGiant && !item.Persistent && item.GasRequest == null)
            item.StartGasRequest(gasRgba);
#endif
        if (item.GasRequest != null)
        {
            Texture2D loaded = null;
            try
            {
                loaded = item.GasRequest.GetTexture();
                loaded.name = item.Name;
                if (!item.Matches(loaded) || loaded.isReadable || loaded.graphicsFormat != item.GasFormat)
                    throw new InvalidOperationException("Gas giant texture descriptor changed");
                item.Sampler.Apply(loaded);
                texture = loaded;
                rebuiltIds.Add(loaded.GetInstanceID());
                source = "asynchronous GPU";
            }
            catch (Exception exception)
            {
                UnityEngine.Object.Destroy(loaded);
                gasFailed = true;
                Debug.LogWarning(Log + "gas giant restore failed: " + exception.GetBaseException().Message);
            }
            item.GasRequest = null;
        }
        if (texture == null && (item.GasGiant || nativeProbe || item.SceneryRoles != null || item.TerrainSpheres != null ||
             item.QualityVariant || item.FacilityVariant) &&
            NativeReload != null && item.Persistent)
        {
            try
            {
#if KOE_RETOOLED
                var result = NativeReload.Invoke(null, new object[] { item.RetooledIdentity }) as Texture;
#else
                var result = NativeReload.Invoke(null, new object[] { item.OriginalId }) as Texture;
#endif
                if (item.Matches(result) && !result.isReadable &&
                    result.graphicsFormat == item.Sampler.GraphicsFormat)
                {
                    texture = result;
                    source = "engine";
                }
            }
            catch (TargetInvocationException exception)
            {
                Debug.LogWarning(Log + "native lookup failed: " + exception.InnerException.Message);
            }
        }
        if (texture == null)
        {
            if (item.GasGiant)
                throw new InvalidOperationException("Unable to recover gas giant texture " + item.Name);
            if (item.Definition == null)
                throw new InvalidOperationException("Unity failed to restore stock scenery texture " + item.Name);
            item.BeginRead();
            byte[] payload = item.Read.GetAwaiter().GetResult();
            readMs = timer.Elapsed.TotalMilliseconds;
            item.Read = null;
            texture = item.Definition.Rebuild(item.Sampler, payload);
            rebuiltIds.Add(texture.GetInstanceID());
        }
        foreach (var slot in item.Slots)
#if KOE_STOCK_RESIDENCY
            if (CanRestore(slot, item))
#else
            if (slot.Material != null && slot.Material.GetTexture(slot.Property) == null)
#endif
                slot.Material.SetTexture(slot.Property, texture);
        retired.RemoveAt(index);
        textureRevision++;
        if (item.WaterEffect)
            retiredWaterTextures--;
        releasedEdges += item.OwnerEnd - item.OwnerOffset;
        if (retired.Count == 0 || releasedEdges >= ownerEdges.Length / 3)
            ownerGraphDirty = true;
        Debug.Log(Log + "restored " + item.Name + " reason=" + reason +
                  " readyMs=" + timer.Elapsed.TotalMilliseconds.ToString("F1") +
                  " waitMs=" + readMs.ToString("F1") + " source=" + source);
    }

#if KOE_STOCK_RESIDENCY
    void StartGasRequest(Retired item)
    {
        var entry = item.Definition;
        var upload = replacement.RequestGas(entry.Source, entry.Width, entry.Height, entry.Mips, entry.Format,
            entry.Offset, entry.Length, item.Sampler.GraphicsFormat, gasRgba);
        item.GasRequest = upload;
        item.GasFormat = upload.Format;
    }

    static bool CanRestore(Slot slot, Retired item)
    {
        return StockTextureSlotOwnership.Owns(slot.Material, slot.Property, item) &&
            slot.Material.GetTexture(slot.Property) == null;
    }
#endif

    void Arm()
    {
        if (armed || leaving)
            return;
        armed = true;
        host.StartCoroutine(AfterSceneReady());
    }

    IEnumerator AfterSceneReady()
    {
        yield return new WaitUntil(() => leaving ||
            (HighLogic.LoadedSceneIsFlight && FlightGlobals.ready && !MapView.MapIsEnabled) ||
            (initialSpaceCenterRetirement && HighLogic.LoadedScene == GameScenes.SPACECENTER));
        yield return new WaitForEndOfFrame();
        yield return new WaitForEndOfFrame();
        bool spaceCenter = HighLogic.LoadedScene == GameScenes.SPACECENTER;
        var body = spaceCenter ? FlightGlobals.GetHomeBody() : FlightGlobals.currentMainBody;
        try
        {
            while (CanScan(body) && StockPqsFarBuildBudget.HasPending(body.pqsController))
                yield return null;
            if (CanScan(body))
            {
                int revision = textureRevision;
                var scan = CaptureAndRetire(body);
                try
                {
                    while (scan.MoveNext())
                        yield return scan.Current;
                        if (!spaceCenter && CanScan(body) && revision == textureRevision)
                    {
                        scannedBody = body;
                        scannedRevision = revision;
                    }
                }
                finally
                {
                    var disposable = scan as IDisposable;
                    if (disposable != null)
                        disposable.Dispose();
                }
            }
        }
        finally
        {
            armed = false;
            if (!spaceCenter && body != FlightGlobals.currentMainBody)
                Arm();
        }
    }

    bool CanScan(CelestialBody body)
    {
        return !leaving && body != null &&
               (HighLogic.LoadedSceneIsFlight && FlightGlobals.ready && !MapView.MapIsEnabled &&
                body == FlightGlobals.currentMainBody ||
                initialSpaceCenterRetirement && HighLogic.LoadedScene == GameScenes.SPACECENTER &&
                body == FlightGlobals.GetHomeBody());
    }

    IEnumerator CaptureAndRetire(CelestialBody body)
    {
        var capture = Stopwatch.StartNew();
        var candidates = new Dictionary<int, Retired>();
        Dictionary<Renderer, HashSet<string>> scenery = null;
        bool spaceCenter = HighLogic.LoadedScene == GameScenes.SPACECENTER;
        if (sceneryEnabled)
        {
            scenery = new Dictionary<Renderer, HashSet<string>>();
            var slice = Stopwatch.StartNew();
            double worstScenerySlice = 0;
            int scenerySlices = 1;
            foreach (var step in StockSceneryRenderers.Populate(scenery, facilitiesEnabled, detachedCities,
                                                                facilityEffects, waterEffectPrefab))
            {
                if (!slicedScenery || slice.Elapsed.TotalMilliseconds < 5)
                    continue;
                worstScenerySlice = Math.Max(worstScenerySlice, slice.Elapsed.TotalMilliseconds);
                scenerySlices++;
                capture.Stop();
                yield return null;
                if (!CanScan(body))
                    yield break;
                capture.Start();
                slice.Restart();
            }
            if (slicedScenery)
                Debug.Log(Log + "scenery slices=" + scenerySlices + " peakMs=" +
                          Math.Max(worstScenerySlice, slice.Elapsed.TotalMilliseconds).ToString("F2"));
        }
        HashSet<Material> externalVariants = null;
        var sceneryVariants = facilityMasks && scenery != null ? FindSceneryVariants(scenery, out externalVariants) : null;
        double lookedUpScenery = capture.Elapsed.TotalMilliseconds;
        var namedTextures = new Dictionary<string, List<Texture2D>>(StringComparer.Ordinal);
        foreach (var texture in Resources.FindObjectsOfTypeAll<Texture2D>())
        {
            if (texture == null)
                continue;
            string name = texture.name;
            if (!indexedNames.Contains(name))
                continue;
            List<Texture2D> list;
            if (!namedTextures.TryGetValue(name, out list))
            {
                list = new List<Texture2D>(1);
                namedTextures.Add(name, list);
            }
            list.Add(texture);
        }
        foreach (var definition in index)
        {
            List<Texture2D> matches;
            bool permitted = definition.IsGasGiant ? GasCanRetire(definition) :
                definition.Bindings.All(ReplacedByParallax);
            if (!permitted || !namedTextures.TryGetValue(definition.Name, out matches))
                continue;
            var valid = matches.Where(texture => definition.Matches(texture) ||
                definition.IsGasGiant && definition.Format == (int)TextureFormat.RGB24 &&
                rebuiltIds.Contains(texture.GetInstanceID()) && texture.format == TextureFormat.RGBA32 &&
                texture.width == definition.Width && texture.height == definition.Height &&
                texture.mipmapCount == definition.Mips).ToArray();
            if (valid.Length == 1 && !valid[0].isReadable)
                candidates.Add(valid[0].GetInstanceID(), new Retired(definition, valid[0]));
        }
        if (scenery != null)
        {
            capture.Stop();
            yield return null;
            if (!CanScan(body))
                yield break;
            capture.Start();
            var scan = AddScenery(candidates, scenery, sceneryVariants, body.bodyName);
            while (scan.MoveNext())
            {
                capture.Stop();
                yield return null;
                if (!CanScan(body))
                    yield break;
                capture.Start();
            }
        }
        var terrainMaterials = replacedTerrain ? FindReplacedTerrainMaterials(spaceCenter ? body : null) : null;
        if (terrainMaterials != null)
            AddTerrainAssets(candidates, terrainMaterials);
        var unusedQuality = qualityVariants ? FindUnusedQualityMaterials() : null;
        if (unusedQuality != null)
            AddVariantAssets(candidates, unusedQuality, false);
        var unusedFacilities = facilityVariants ? FindUnusedFacilityMaterials() : null;
        if (unusedFacilities != null)
            AddVariantAssets(candidates, unusedFacilities.Keys, true);
        double selectedTextures = capture.Elapsed.TotalMilliseconds;
        if (candidates.Count == 0)
            yield break;
        capture.Stop();
        yield return null;
        if (!CanScan(body))
            yield break;
        if (slicedScenery)
        {
            // The final material and renderer reads must share a frame.
            // Prefer a quiet frame after the transition that ran no fixed update.
            int quietFrames = 0;
            float previousFixedTime = float.NaN;
            float deadline = Time.realtimeSinceStartup + .25f;
            while (Time.realtimeSinceStartup < deadline)
            {
                quietFrames = Time.unscaledDeltaTime <= .012f ? quietFrames + 1 : 0;
                float fixedTime = Time.fixedTime;
                if (quietFrames >= 2 && fixedTime == previousFixedTime)
                    break;
                previousFixedTime = fixedTime;
                yield return null;
                if (!CanScan(body))
                    yield break;
            }
        }
        capture.Start();

        // Material slots and their renderer owners are checked in the same frame
        // as retirement. The preparatory discovery may span several frames.
        var slotsByMaterial = new Dictionary<Material, List<Slot>>();
        var properties = new List<int>();
        var parallaxMaterials = GetParallaxMaterials();
        foreach (var material in Resources.FindObjectsOfTypeAll<Material>())
        {
            if (material == null || parallaxMaterials.Contains(material) || material.shader == null)
                continue;
            material.GetTexturePropertyNameIDs(properties);
            foreach (int property in properties)
            {
                var texture = material.GetTexture(property);
                Retired item;
                if (texture == null || !candidates.TryGetValue(texture.GetInstanceID(), out item))
                    continue;
                if (item.SceneryRoles != null && externalVariants != null && externalVariants.Contains(material))
                    item.External = true;
                if (item.TerrainSpheres != null && !terrainMaterials.ContainsKey(material))
                {
                    item.External = true;
                    item.TerrainBlocker = material.name;
                    continue;
                }
                if (item.QualityVariant && !unusedQuality.Contains(material))
                {
                    item.External = true;
                    continue;
                }
                if (item.FacilityVariant && !unusedFacilities.ContainsKey(material))
                {
                    item.External = true;
                    continue;
                }
                var slot = new Slot(item, material, property);
                HashSet<string> variantRoles;
                if (sceneryVariants != null && item.SceneryRoles != null &&
                    sceneryVariants.TryGetValue(material, out variantRoles) &&
                    variantRoles.IsSubsetOf(item.SceneryRoles))
                    slot.StockSceneryTemplate = true;
                if (item.GasGiant &&
                    (material.name == "GasGiantMaterial_UltraQuality" || material.name == "GasGiantMaterial_LowQuality") &&
                    item.Definition.Bindings.Any(binding => Shader.PropertyToID(binding.Substring(5)) == property))
                    slot.StockGasTemplate = (bool)PersistentCheck.Invoke(null, new object[] { material });
                item.Slots.Add(slot);
                List<Slot> materialSlots;
                if (!slotsByMaterial.TryGetValue(material, out materialSlots))
                {
                    materialSlots = new List<Slot>();
                    slotsByMaterial.Add(material, materialSlots);
                }
                materialSlots.Add(slot);
            }
        }
        double indexedMaterials = capture.Elapsed.TotalMilliseconds;
        RejectExternalOwners(candidates, slotsByMaterial);
        var materials = new List<Material>();
        double beforeRendererLookup = capture.Elapsed.TotalMilliseconds;
        var allRenderers = Resources.FindObjectsOfTypeAll<Renderer>();
        double afterRendererLookup = capture.Elapsed.TotalMilliseconds;
        foreach (var renderer in allRenderers)
        {
            if (renderer == null)
                continue;
            renderer.GetSharedMaterials(materials);
            for (int materialIndex = 0; materialIndex < materials.Count; materialIndex++)
            {
                var material = materials[materialIndex];
                List<Slot> slots;
                if (material == null || !slotsByMaterial.TryGetValue(material, out slots))
                    continue;
                foreach (var slot in slots)
                    if (!slot.Texture.External)
                        slot.AddOwner(renderer, materialIndex, scenery, unusedFacilities);
            }
        }
        double scanMs = capture.Elapsed.TotalMilliseconds;
        var releaseTimer = Stopwatch.StartNew();
        var oneRelease = new Stopwatch();
        double maxReleaseMs = 0;
        int count = 0;
        int sceneryCount = 0;
        int facilityCount = 0;
        int landmarkCount = 0;
        int terrainCount = 0;
        int qualityCount = 0;
        int facilityVariantCount = 0;
        int sceneryTemplateCount = 0;
        int gasCount = 0;
        long bytes = 0;
        foreach (var item in candidates.Values)
        {
#if KOE_RETOOLED
            // RC41 took 54–120 ms per gas upload and 46–78 ms on the listed scenery textures.
            // Entering Kerbin also restores its city and facility materials in one visible frame.
            if (item.GasGiant || item.Name == "Flamethrower_Sprites_v1" ||
                item.Name == "cryovolcano_E" || item.Name == "Smoke_Sprites_Dense" ||
                item.Name == "ACgrassMask" || RetooledSceneryNeedsSynchronousRestore(item.SceneryRoles))
                continue;
#endif
            if (landmarkPin != null && Time.realtimeSinceStartup < landmarkPinUntil &&
                (HasRole(item, landmarkPin) || HasRole(item, rocPin) || HasRole(item, facilityPin) ||
                 HasRole(item, waterPin)))
                continue;
            if (!item.CanRetire())
            {
                if (item.GasGiant)
                    Debug.Log(Log + "gas retained " + item.Name + " external=" + item.External +
                              " active=" + item.Visible() + " slots=" + string.Join("|",
                                  item.Slots.Select(slot => slot.Material.name + ":" + slot.Property +
                                                           ":" + slot.Owners.Count)));
                if (item.TerrainSpheres != null)
                    Debug.Log(Log + "terrain retained " + item.Name + " reason=" +
                              (item.TerrainBlocker ?? (item.Visible() ? "active renderer" : "unresolved owner")));
                continue;
            }
            int id = item.Original.GetInstanceID();
            item.Persistent = !rebuiltIds.Contains(id);
            oneRelease.Restart();
            foreach (var slot in item.Slots)
            {
                slot.Material.SetTexture(slot.Property, null);
#if KOE_STOCK_RESIDENCY
                StockTextureSlotOwnership.Mark(slot.Material, slot.Property, item);
#endif
            }
            try
            {
                if (!item.Persistent)
                {
                    rebuiltIds.Remove(id);
                    UnityEngine.Object.Destroy(item.Original);
                }
                else
                    Resources.UnloadAsset(item.Original);
            }
            catch
            {
                foreach (var slot in item.Slots)
#if KOE_STOCK_RESIDENCY
                    if (CanRestore(slot, item))
#endif
                    slot.Material.SetTexture(slot.Property, item.Original);
                throw;
            }
            item.Original = null;
            retired.Add(item);
            ownerGraphDirty = true;
            oneRelease.Stop();
            maxReleaseMs = Math.Max(maxReleaseMs, oneRelease.Elapsed.TotalMilliseconds);
            foreach (var slot in item.Slots)
                foreach (var owner in slot.Owners)
                    if (owner != null && owner.gameObject.scene.IsValid() &&
                        owner.gameObject.GetComponent<SoeStockScaledConsumer>() == null)
                        owner.gameObject.AddComponent<SoeStockScaledConsumer>();
            count++;
            if (item.SceneryRoles != null &&
                item.SceneryRoles.Any(role => role.StartsWith("water:", StringComparison.Ordinal)))
            {
                item.WaterEffect = true;
                retiredWaterTextures++;
                Debug.Log(Log + "retired water effect " + item.Name);
            }
            if (item.Definition != null)
            {
                bytes += item.Definition.Length;
                if (item.GasGiant)
                    gasCount++;
            }
            else if (item.TerrainSpheres != null) terrainCount++;
            else if (item.QualityVariant) qualityCount++;
            else if (item.FacilityVariant) facilityVariantCount++;
            else
            {
                sceneryCount++;
                if (facilityMasks && item.Slots.Any(slot => slot.StockSceneryTemplate))
                    sceneryTemplateCount++;
                if (item.SceneryRoles.Any(role => role.StartsWith("facility:", StringComparison.Ordinal)))
                    facilityCount++;
                if (item.SceneryRoles.Any(role => role.StartsWith("landmark:", StringComparison.Ordinal)))
                    landmarkCount++;
            }
        }
        Debug.Log(Log + "retired=" + count + " scenery=" + sceneryCount +
                  " facility=" + facilityCount + " landmark=" + landmarkCount + " terrain=" + terrainCount +
                  " quality=" + qualityCount + " gas=" + gasCount +
                  " inactiveFacilityLevels=" + facilityVariantCount + " sceneryTemplates=" + sceneryTemplateCount +
                  " indexedBytes=" + bytes + " matched=" + candidates.Count +
                  " scanMs=" + scanMs.ToString("F1") + " batchMs=" +
                  releaseTimer.Elapsed.TotalMilliseconds.ToString("F1") + " maxReleaseMs=" + maxReleaseMs.ToString("F1") +
                  " sceneryMs=" + lookedUpScenery.ToString("F1") +
                  " selectMs=" + (selectedTextures - lookedUpScenery).ToString("F1") +
                  " materialsMs=" + (indexedMaterials - selectedTextures).ToString("F1") +
                  " ownerRejectMs=" + (beforeRendererLookup - indexedMaterials).ToString("F1") +
                  " rendererLookupMs=" + (afterRendererLookup - beforeRendererLookup).ToString("F1") +
                  " rendererBindMs=" + (scanMs - afterRendererLookup).ToString("F1"));
    }

#if KOE_RETOOLED
    private static bool RetooledSceneryNeedsSynchronousRestore(HashSet<string> roles)
    {
        if (roles == null)
            return false;
        foreach (string role in roles)
            if (role == "city:Kerbin" || role == "facility" ||
                role.StartsWith("facility:", StringComparison.Ordinal) ||
                role.StartsWith("roc:", StringComparison.Ordinal) ||
                role.StartsWith("landmark:", StringComparison.Ordinal))
                return true;
        return false;
    }
#endif

    static HashSet<Material> FindUnusedQualityMaterials()
    {
        var selected = new HashSet<Material>();
        var unused = new HashSet<Material>();
        int quality = GameSettings.TERRAIN_SHADER_QUALITY;
        foreach (var modifier in Resources.FindObjectsOfTypeAll<MaterialBasedOnGraphicsSetting>())
        {
            if (modifier == null || modifier.materialSwaps == null)
                continue;
            foreach (var swap in modifier.materialSwaps)
            {
                if (swap == null)
                    continue;
                selected.Add(SelectedQuality(swap, quality));
                unused.Add(swap.lowQualityMaterial);
                unused.Add(swap.mediumQualityMaterial);
                unused.Add(swap.highQualityMaterial);
                unused.Add(swap.ultraQualityMaterial);
            }
        }
        unused.ExceptWith(selected);
        unused.RemoveWhere(material => material == null);
        return unused;
    }

    static void AddVariantAssets(Dictionary<int, Retired> candidates, IEnumerable<Material> materials,
                                 bool facility)
    {
        var properties = new List<int>();
        foreach (var material in materials)
        {
            material.GetTexturePropertyNameIDs(properties);
            foreach (int property in properties)
            {
                var texture = material.GetTexture(property);
                if (!CanEvictTexture(texture))
                    continue;
                int id = texture.GetInstanceID();
                if (!candidates.ContainsKey(id) && (bool)PersistentCheck.Invoke(null, new object[] { texture }))
                    candidates.Add(id, new Retired(null, texture)
                    {
                        QualityVariant = !facility,
                        FacilityVariant = facility
                    });
            }
        }
    }

    static Dictionary<Material, HashSet<Renderer>> FindUnusedFacilityMaterials()
    {
        var active = new HashSet<Material>();
        var unused = new Dictionary<Material, HashSet<Renderer>>();
        var shared = new List<Material>();
        foreach (var facility in Resources.FindObjectsOfTypeAll<UpgradeableFacility>())
        {
            if (facility == null || facility.UpgradeLevels == null)
                continue;
            var levels = facility.UpgradeLevels;
            int selected = facility.FacilityLevel;
            if (selected < 0 || selected >= levels.Length)
                continue;
            for (int index = 0; index < levels.Length; index++)
            {
                var level = levels[index];
                if (level == null || level.facilityPrefab == null)
                    continue;
                bool available = index == selected || level.facilityInstance != null;
                foreach (var renderer in level.facilityPrefab.GetComponentsInChildren<Renderer>(true))
                {
                    renderer.GetSharedMaterials(shared);
                    foreach (var material in shared)
                    {
                        if (material == null)
                            continue;
                        if (available)
                        {
                            active.Add(material);
                            continue;
                        }
                        HashSet<Renderer> owners;
                        if (!unused.TryGetValue(material, out owners))
                        {
                            owners = new HashSet<Renderer>();
                            unused.Add(material, owners);
                        }
                        owners.Add(renderer);
                    }
                }
            }
        }
        foreach (var material in active)
            unused.Remove(material);
        return unused;
    }

    Dictionary<Material, HashSet<PQS>> FindReplacedTerrainMaterials(CelestialBody activeStockBody)
    {
        var result = new Dictionary<Material, HashSet<PQS>>();
        foreach (var body in FlightGlobals.Bodies)
        {
            var pqs = body.pqsController;
            if (pqs == null)
                continue;
#if KOE_STOCK_RESIDENCY
            var mod = replacement.TerrainOwner(pqs);
#else
            var mod = pqs.GetComponentsInChildren<PQSMod_Parallax>(true).FirstOrDefault(item => item.sphere == pqs &&
                item.modEnabled && item.enabled && (bool)HasTerrainShader.GetValue(item));
#endif
            if (mod == null)
                continue;
            terrainGates[pqs] = mod;
            AddSurfaceMaterials(result, pqs, pqs);
        }
        foreach (var template in Resources.FindObjectsOfTypeAll<PSystemBody>())
        {
            if (template == null || template.celestialBody == null || template.pqsVersion == null)
                continue;
            var body = FlightGlobals.GetBodyByName(template.celestialBody.bodyName);
            if (body != null && body.pqsController != null && terrainGates.ContainsKey(body.pqsController))
                AddSurfaceMaterials(result, template.pqsVersion, body.pqsController);
        }
        if (activeStockBody != null && activeStockBody.pqsController != null)
        {
            var active = activeStockBody.pqsController;
            foreach (var material in result.Where(pair => pair.Value.Contains(active)).Select(pair => pair.Key).ToArray())
                result.Remove(material);
        }
        return result;
    }

    static Material[] SurfaceMaterials(PQS sphere)
    {
        return new[] { sphere.surfaceMaterial, sphere.fallbackMaterial, sphere.lowQualitySurfaceMaterial,
            sphere.mediumQualitySurfaceMaterial, sphere.highQualitySurfaceMaterial, sphere.ultraQualitySurfaceMaterial };
    }

    static void AddSurfaceMaterials(Dictionary<Material, HashSet<PQS>> result, PQS source, PQS consumer)
    {
        foreach (var material in SurfaceMaterials(source))
        {
            if (material == null)
                continue;
            HashSet<PQS> spheres;
            if (!result.TryGetValue(material, out spheres))
            {
                spheres = new HashSet<PQS>();
                result.Add(material, spheres);
            }
            spheres.Add(consumer);
        }
    }

    static void AddTerrainAssets(Dictionary<int, Retired> candidates, Dictionary<Material, HashSet<PQS>> materials)
    {
        var properties = new List<int>();
        foreach (var pair in materials)
        {
            pair.Key.GetTexturePropertyNameIDs(properties);
            foreach (int property in properties)
            {
                var texture = pair.Key.GetTexture(property);
                if (!CanEvictTexture(texture))
                    continue;
                int id = texture.GetInstanceID();
                Retired item;
                if (candidates.TryGetValue(id, out item))
                {
                    if (item.TerrainSpheres != null)
                        item.TerrainSpheres.UnionWith(pair.Value);
                    continue;
                }
                if ((bool)PersistentCheck.Invoke(null, new object[] { texture }))
                    candidates.Add(id, new Retired(null, texture) { TerrainSpheres = new HashSet<PQS>(pair.Value) });
            }
        }
    }

    static bool CanEvictTexture(Texture texture)
    {
        return texture != null && !texture.isReadable && (texture is Texture2D || texture is Texture2DArray) &&
               Math.Max(texture.width, texture.height) >= 512;
    }

    internal static HashSet<Material> GetParallaxMaterials()
    {
        // These generated materials bind Parallax's own texture handles. Reading an
        // unbound persistent slot here can make Unity reload the discarded asset.
#if KOE_STOCK_RESIDENCY
        var adapter = KoeTextureReplacement.Current;
        return adapter == null ? new HashSet<Material>() : adapter.ProtectedMaterials();
#else
        var result = new HashSet<Material>();
        foreach (var body in ConfigLoader.parallaxScaledBodies.Values)
        {
            result.Add(body.scaledMaterial);
            result.Add(body.shadowCasterMaterial);
        }
        foreach (var body in ConfigLoader.parallaxTerrainBodies.Values)
        {
            var variants = body.parallaxMaterials;
            result.Add(variants.parallaxLow);
            result.Add(variants.parallaxMid);
            result.Add(variants.parallaxHigh);
            result.Add(variants.parallaxLowMid);
            result.Add(variants.parallaxMidHigh);
            result.Add(variants.parallaxFull);
        }
        return result;
#endif
    }

    static Dictionary<Material, HashSet<string>> FindSceneryVariants(Dictionary<Renderer, HashSet<string>> scenery,
                                                                      out HashSet<Material> external)
    {
        var roles = new Dictionary<Material, HashSet<string>>();
        external = new HashSet<Material>();
        foreach (var swapper in Resources.FindObjectsOfTypeAll<MaterialBasedOnGraphicsSetting>())
        {
            if (swapper == null || swapper.materialSwaps == null)
                continue;
            var renderer = swapper.GetComponent<MeshRenderer>();
            HashSet<string> ownerRoles = null;
            if (renderer != null)
                scenery.TryGetValue(renderer, out ownerRoles);
            foreach (var swap in swapper.materialSwaps)
            {
                if (swap == null)
                    continue;
                foreach (var material in new[] { swap.lowQualityMaterial, swap.mediumQualityMaterial,
                                                 swap.highQualityMaterial, swap.ultraQualityMaterial })
                {
                    if (material == null)
                        continue;
                    if (ownerRoles == null)
                    {
                        external.Add(material);
                        continue;
                    }
                    HashSet<string> known;
                    if (!roles.TryGetValue(material, out known))
                    {
                        known = new HashSet<string>();
                        roles.Add(material, known);
                    }
                    known.UnionWith(ownerRoles);
                }
            }
        }
        foreach (var material in external)
            roles.Remove(material);
        return roles;
    }

    static IEnumerator AddScenery(Dictionary<int, Retired> candidates, Dictionary<Renderer, HashSet<string>> scenery,
                                   Dictionary<Material, HashSet<string>> sceneryVariants, string currentBody)
    {
        const double BatchMs = 6;
        var clock = Stopwatch.StartNew();
        var rolesByMaterial = sceneryVariants == null ? new Dictionary<Material, HashSet<string>>() :
            new Dictionary<Material, HashSet<string>>(sceneryVariants);
        var materials = new List<Material>();
        foreach (var pair in scenery)
        {
            if (clock.Elapsed.TotalMilliseconds >= BatchMs)
            {
                yield return null;
                clock.Restart();
            }
            if (pair.Key == null)
                continue;
            pair.Key.GetSharedMaterials(materials);
            foreach (var material in materials)
            {
                if (material == null)
                    continue;
                HashSet<string> roles;
                if (!rolesByMaterial.TryGetValue(material, out roles))
                {
                    roles = new HashSet<string>();
                    rolesByMaterial.Add(material, roles);
                }
                roles.UnionWith(pair.Value);
            }
        }
        var properties = new List<int>();
        foreach (var pair in rolesByMaterial)
        {
            if (clock.Elapsed.TotalMilliseconds >= BatchMs)
            {
                yield return null;
                clock.Restart();
            }
            if (pair.Key == null || pair.Value.Any(role => role.EndsWith(":" + currentBody, StringComparison.Ordinal)))
                continue;
            pair.Key.GetTexturePropertyNameIDs(properties);
            foreach (int property in properties)
            {
                var texture = pair.Key.GetTexture(property) as Texture2D;
                if (texture == null || texture.isReadable || Math.Max(texture.width, texture.height) < 512)
                    continue;
                int id = texture.GetInstanceID();
                Retired item;
                if (candidates.TryGetValue(id, out item))
                {
                    if (item.SceneryRoles != null)
                        item.SceneryRoles.UnionWith(pair.Value);
                    continue;
                }
                if ((bool)PersistentCheck.Invoke(null, new object[] { texture }))
                    candidates.Add(id, new Retired(null, texture) { SceneryRoles = new HashSet<string>(pair.Value) });
            }
        }
    }

#if KOE_STOCK_RESIDENCY
    bool ReplacedByParallax(string binding)
#else
    internal static bool ReplacedByParallax(string binding)
#endif
    {
#if KOE_STOCK_RESIDENCY
        return replacement != null && replacement.ReplacesScaledSlot(binding);
#else
        string name = binding.Substring(0, binding.LastIndexOf('.'));
        ParallaxScaledBody definition;
        if (!ConfigLoader.parallaxScaledBodies.TryGetValue(name, out definition) || definition.scaledMaterial == null)
            return false;
        var body = FlightGlobals.GetBodyByName(name);
        var renderer = body == null || body.scaledBody == null ? null : body.scaledBody.GetComponent<MeshRenderer>();
        return renderer != null && renderer.sharedMaterials.Contains(definition.scaledMaterial);
#endif
    }

    static void RejectExternalOwners(Dictionary<int, Retired> candidates,
                                     Dictionary<Material, List<Slot>> slotsByMaterial)
    {
        foreach (var entry in GameDatabase.Instance.databaseTexture)
        {
            Retired item;
            if (entry != null && entry.texture != null &&
                candidates.TryGetValue(entry.texture.GetInstanceID(), out item))
                item.External = true;
        }
        foreach (var body in FlightGlobals.Bodies)
        {
            var pqs = body.pqsController;
            if (pqs == null)
                continue;
            foreach (var material in SurfaceMaterials(pqs))
            {
                List<Slot> slots;
                if (material != null && slotsByMaterial.TryGetValue(material, out slots))
                    foreach (var slot in slots)
                        if (slot.Texture.TerrainSpheres == null || !slot.Texture.TerrainSpheres.Contains(pqs))
                            slot.Texture.External = true;
            }
        }
    }

    sealed class Slot
    {
        internal readonly Retired Texture;
        internal readonly Material Material;
        internal readonly int Property;
        internal readonly HashSet<Renderer> Owners = new HashSet<Renderer>();
        internal bool StockGasTemplate;
        internal bool StockSceneryTemplate;

        internal Slot(Retired texture, Material material, int property)
        {
            Texture = texture;
            Material = material;
            Property = property;
        }

        internal void AddOwner(Renderer renderer, int materialIndex, Dictionary<Renderer, HashSet<string>> scenery,
                               Dictionary<Material, HashSet<Renderer>> unusedFacilities)
        {
            if (Texture.FacilityVariant)
            {
                if (unusedFacilities[Material].Contains(renderer))
                    Owners.Add(renderer);
                else
                    Texture.External = true;
                return;
            }
            if (Texture.QualityVariant)
            {
                var modifier = renderer.GetComponent<MaterialBasedOnGraphicsSetting>();
                if (modifier != null && modifier.materialSwaps != null && modifier.materialSwaps.Any(swap =>
                    swap != null && swap.materialToBeSwappedIndex == materialIndex &&
                    (swap.lowQualityMaterial == Material || swap.mediumQualityMaterial == Material ||
                     swap.highQualityMaterial == Material || swap.ultraQualityMaterial == Material)))
                    Owners.Add(renderer);
                else
                    Texture.External = true;
                return;
            }
            if (Texture.TerrainSpheres != null)
            {
                var quad = renderer.GetComponent<PQ>();
                if (quad != null && Texture.TerrainSpheres.Contains(quad.sphereRoot))
                    Owners.Add(renderer);
                else
                {
                    Texture.External = true;
                    Texture.TerrainBlocker = renderer.gameObject.name;
                }
                return;
            }
            if (Texture.SceneryRoles != null)
            {
                HashSet<string> roles;
                if (scenery.TryGetValue(renderer, out roles) && roles.IsSubsetOf(Texture.SceneryRoles))
                    Owners.Add(renderer);
                else
                    Texture.External = true;
                return;
            }
            var obj = renderer.gameObject;
            var root = obj.transform.root.gameObject;
            bool asset = !obj.scene.IsValid();
            bool deactivated = obj.scene.name == "DontDestroyOnLoad" && root.name == "__deactivator";
            bool ui = obj.scene.name == "DontDestroyOnLoad" && root.name == "_UIMaster";
            bool stockGas = Texture.GasGiant && obj.scene.name == "DontDestroyOnLoad" && root.name == "scaledSpace";
            foreach (string binding in Texture.Definition.Bindings)
            {
                int split = binding.LastIndexOf('.');
                string body = binding.Substring(0, split);
                if (Shader.PropertyToID(binding.Substring(split + 1)) == Property &&
                    (asset && root.name == body || (deactivated || stockGas) && obj.name == body ||
                     ui && obj.name == body + "(Clone)"))
                {
                    Owners.Add(renderer);
                    return;
                }
            }
            Texture.External = true;
        }
    }

    sealed class Retired
    {
        internal readonly StockScaledTextureDefinition Definition;
        internal readonly StockTextureSampler Sampler;
#if KOE_RETOOLED
        internal readonly EntityId RetooledIdentity;
#else
        internal readonly int OriginalId;
#endif
        internal readonly string Name;
        readonly int width, height, mips;
        readonly Type textureType;
        readonly int arrayDepth;
        internal HashSet<string> SceneryRoles;
        internal HashSet<PQS> TerrainSpheres;
        internal string TerrainBlocker;
        internal bool QualityVariant;
        internal bool FacilityVariant;
        internal bool WaterEffect;
        internal readonly List<Slot> Slots = new List<Slot>();
        internal Texture Original;
        internal bool External;
        internal bool Persistent;
        internal int OwnerOffset, OwnerEnd;
        internal Task<byte[]> Read;
#if KOE_STOCK_RESIDENCY
        internal KoeTextureUpload GasRequest;
#else
        internal TextureLoadTask<Texture2D> GasRequest;
#endif
        internal GraphicsFormat GasFormat;
        internal bool GasGiant { get { return Definition != null && Definition.IsGasGiant; } }

        internal Retired(StockScaledTextureDefinition definition, Texture original)
        {
            Definition = definition;
            Sampler = new StockTextureSampler(original);
#if KOE_RETOOLED
            RetooledIdentity = original.GetEntityId();
#else
            OriginalId = original.GetInstanceID();
#endif
            Name = original.name;
            width = original.width;
            height = original.height;
            mips = original.mipmapCount;
            textureType = original.GetType();
            var array = original as Texture2DArray;
            arrayDepth = array == null ? 0 : array.depth;
            Original = original;
        }

        internal bool Matches(Texture texture)
        {
            return texture != null && texture.name == Name && texture.width == width &&
                   texture.height == height && texture.mipmapCount == mips && texture.GetType() == textureType &&
                   (arrayDepth == 0 || ((Texture2DArray)texture).depth == arrayDepth);
        }

        internal void BeginRead()
        {
            if (Read == null)
                Read = Definition.Read(CancellationToken.None);
        }

#if !KOE_STOCK_RESIDENCY
        internal void StartGasRequest(string packedRgba)
        {
            GasRequest = Definition.RequestGpuOnly(Sampler, packedRgba, out GasFormat);
        }
#endif

        internal bool CanRetire()
        {
            return !External && Slots.Count != 0 &&
                Slots.All(slot => (TerrainSpheres != null || QualityVariant || FacilityVariant ||
                                   slot.StockGasTemplate || slot.StockSceneryTemplate || slot.Owners.Count != 0) &&
                slot.Material != null && slot.Material.GetTexture(slot.Property) == Original) && !Visible();
        }

        internal bool Visible()
        {
            foreach (var slot in Slots)
                foreach (var renderer in slot.Owners)
                    if (renderer != null && renderer.enabled && renderer.gameObject.activeInHierarchy)
                        return true;
            return false;
        }
    }
}

internal sealed class SoeStockScaledConsumer : MonoBehaviour
{
    void OnEnable()
    {
        StockScaledTextureResidency.OnOwnerEnabled();
    }
}
