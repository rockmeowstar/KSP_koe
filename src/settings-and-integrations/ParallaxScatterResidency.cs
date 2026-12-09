using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using KSPTextureLoader;
using Parallax;
using UnityEngine;

// Opt-in prototype for the audited stock Parallax 1.1.2 profile.
#if !SOE_PARALLAX_RELEASE
[KSPAddon(KSPAddon.Startup.MainMenu, true)]
#endif
public sealed class SoeScatterResidency : MonoBehaviour
{
    const string Owner = "soe.experimental.parallax-scatter-residency";
    static readonly MethodInfo Preload = AccessTools.DeclaredMethod(typeof(ScatterRenderer), "PreloadTextures");
    static readonly List<TextureHandle> closingLoads = new List<TextureHandle>();
    static BodyTextures active;
    static bool initialising;
    static bool requesting;
    static int switchingSceneFrame = -1;
    bool installed;
#if !KOE_SHARED_STOCK
    bool quitting;
#endif
#if !KOE_SHARED_STOCK
    CancellationTokenSource restoreCheck;
    StockScaledTextureResidency stockResidency;
    StockDormantPartTextures dormantParts;
    StockFallbackAtlasResidency fallbackAtlases;
#endif
    ParallaxFarTextureResidency farResidency;
    ParallaxDistantMips distantMips;
    ParallaxScatterShaderPrewarm shaderPrewarm;
#if KOE_SHARED_STOCK
    static SoeScatterResidency provider;

    internal static void CueFromStock(CelestialBody target)
    {
        if (provider != null && provider.shaderPrewarm != null)
            provider.shaderPrewarm.Cue(target);
    }
#endif

    void Awake()
    {
        bool scatterTextures = ParallaxSettings.Get("SOE_PARALLAX_SCATTER_RESIDENCY") == "1";
#if !KOE_RETOOLED
        if (!scatterTextures)
            return;
#endif
        var harmony = new Harmony(Owner);
        try
        {
            if (scatterTextures)
                InstallScatterTextureHooks(harmony);
#if KOE_RETOOLED
            else if (ParallaxSettings.Get("SOE_PARALLAX_SCATTER_SHADER_PREWARM") == "1")
                Patch(harmony, typeof(ScatterManager), "DominantBodyLoaded", new[] { typeof(string), typeof(bool) },
                      null, "EndBody");
#endif
            bool hookSkybox = StockGalaxyCubemap.PreparedPack != null ||
                Environment.GetEnvironmentVariable("SOE_PARALLAX_SKYBOX_TEXTURE_LIMIT") == "1";
#if KOE_RETOOLED
            hookSkybox &= ParallaxSettings.Get("SOE_PARALLAX_STOCK_SKYBOX") == "1";
#endif
            if (hookSkybox)
                Patch(harmony, typeof(Parallax.Scaled_System.SkyboxControl), "ExtractSkyboxFrom",
                      new[] { typeof(GameObject) }, "CaptureTextureLimit", finalizer: "RestoreTextureLimit");
            if (ParallaxSettings.Get("SOE_PARALLAX_STOCK_TEXTURE_AUDIT") == "1")
                ParallaxStockTextureAudit.Install(harmony);
            if (ParallaxSettings.Get("SOE_PARALLAX_UV_POOL_LIMIT") == "1")
                ParallaxUvPoolLimit.Install();
            GameEvents.onGameSceneLoadRequested.Add(SceneSwitch);
            DontDestroyOnLoad(gameObject);
            installed = true;
            if (scatterTextures)
                Debug.Log("[SOE Scatter Residency] Installed");
#if !KOE_SHARED_STOCK
            string sourceIndex = ParallaxSettings.Get("SOE_STOCK_SCALED_RESTORE_INDEX");
            if (!string.IsNullOrEmpty(sourceIndex))
            {
                restoreCheck = new CancellationTokenSource();
                StartCoroutine(StockScaledTextureRestoreCheck.Run(sourceIndex, restoreCheck.Token));
            }
#endif
            string evictionIndex = ParallaxSettings.Get("SOE_STOCK_SCALED_EVICTION_INDEX");
            if (!string.IsNullOrEmpty(evictionIndex))
            {
                var stockHarmony = new Harmony(Owner + ".stock-scaled");
                try
                {
                    if (ParallaxSettings.Get("SOE_PARALLAX_SCATTER_SHADER_PREWARM") == "1")
                        shaderPrewarm = new ParallaxScatterShaderPrewarm(stockHarmony);
#if KOE_SHARED_STOCK
                    provider = this;
#else
                    stockResidency = new StockScaledTextureResidency(this, stockHarmony, evictionIndex, shaderPrewarm);
#endif
                }
                catch (Exception e)
                {
                    stockHarmony.UnpatchAll(stockHarmony.Id);
                    if (shaderPrewarm != null)
                    {
                        shaderPrewarm.Dispose();
                        shaderPrewarm = null;
                    }
                    Debug.LogException(e);
                }
            }
            string distantPack = ParallaxSettings.Get("SOE_PARALLAX_DISTANT_MIPS");
            if (!string.IsNullOrEmpty(distantPack))
            {
                var distantHarmony = new Harmony(Owner + ".distant-mips");
                try
                {
                    distantMips = new ParallaxDistantMips(this, distantHarmony, distantPack);
                }
                catch (Exception e)
                {
                    distantHarmony.UnpatchAll(distantHarmony.Id);
                    Debug.LogException(e);
                }
            }
            else if (ParallaxSettings.Get("SOE_PARALLAX_FAR_EVICTION") == "1")
                farResidency = new ParallaxFarTextureResidency(harmony);
            if (ParallaxSettings.Get("SOE_PARALLAX_RELEASED_BINDINGS") == "1")
                ParallaxReleasedTextureBindings.Install(harmony);
#if !KOE_SHARED_STOCK
            if (ParallaxSettings.Get("SOE_STOCK_PART_TEXTURE_EVICTION") == "1")
            {
                var partHarmony = new Harmony(Owner + ".part-textures");
                try
                {
                    dormantParts = new StockDormantPartTextures(this, partHarmony);
                }
                catch (Exception e)
                {
                    partHarmony.UnpatchAll(partHarmony.Id);
                    Debug.LogException(e);
                }
            }
            if (ParallaxSettings.Get("SOE_STOCK_FALLBACK_ATLAS_EVICTION") == "1")
            {
                var fontHarmony = new Harmony(Owner + ".font-atlases");
                try
                {
                    fallbackAtlases = new StockFallbackAtlasResidency(this, fontHarmony);
                }
                catch (Exception e)
                {
                    fontHarmony.UnpatchAll(fontHarmony.Id);
                    Debug.LogException(e);
                }
            }
#endif
        }
        catch (Exception e)
        {
            harmony.UnpatchAll(Owner);
            Debug.LogException(e);
        }
    }

    static void InstallScatterTextureHooks(Harmony harmony)
    {
        if (Preload == null)
            throw new MissingMethodException("Parallax.ScatterRenderer", "PreloadTextures");
        Patch(harmony, typeof(ScatterManager), "DominantBodyLoaded", new[] { typeof(string), typeof(bool) },
              "BeginBody", "EndBody", "FinishInitialising");
        Patch(harmony, typeof(ScatterManager), "DominantBodyUnloaded", new[] { typeof(string), typeof(bool) },
              "UnloadBody");
        Patch(harmony, typeof(ScatterManager), "OnDestroy", Type.EmptyTypes, "DestroyManager");
        Patch(harmony, typeof(ScatterManager), "OnCameraPreCull", new[] { typeof(Camera) }, "BeforeCull");
        Patch(harmony, typeof(ScatterRenderer), "PreloadMaterialTextures",
              new[] { typeof(MaterialParams).MakeByRefType() }, "BeforePreload");
    }

    void SceneSwitch(GameScenes _)
    {
        switchingSceneFrame = Time.frameCount;
#if !KOE_SHARED_STOCK
        StockPqsFarBuildBudget.Clear();
        if (restoreCheck != null && HighLogic.LoadedSceneIsFlight)
            restoreCheck.Cancel();
        if (stockResidency != null)
            stockResidency.SceneSwitch(_);
#endif
        if (shaderPrewarm != null)
            shaderPrewarm.Clear();
        if (farResidency != null)
            farResidency.SceneSwitch();
        if (distantMips != null)
            distantMips.SceneSwitch();
#if !KOE_SHARED_STOCK
        if (dormantParts != null)
            dormantParts.SceneSwitch(_);
#endif
    }

    static bool CaptureTextureLimit(GameObject __0, out int __state)
    {
        __state = QualitySettings.masterTextureLimit;
        return !StockGalaxyCubemap.TryUse(__0);
    }

    static void RestoreTextureLimit(int __state)
    {
        int skyboxLimit = QualitySettings.masterTextureLimit;
        if (skyboxLimit == __state)
            return;
        QualitySettings.masterTextureLimit = __state;
        Debug.Log("[SOE Parallax] Skybox texture limit " + skyboxLimit + " restored to " + __state);
    }

    void Update()
    {
#if !KOE_SHARED_STOCK
        if (stockResidency != null)
            stockResidency.Update();
#endif
        if (shaderPrewarm != null)
            shaderPrewarm.WarmOne();
        if (distantMips != null)
            distantMips.UpdateTerrain();
#if !KOE_SHARED_STOCK
        StockPqsFarBuildBudget.RunAhead();
#endif
        for (int i = closingLoads.Count - 1; i >= 0; i--)
        {
            if (!closingLoads[i].IsComplete)
                continue;
            closingLoads[i].Dispose();
            closingLoads.RemoveAt(i);
        }
    }

#if !KOE_SHARED_STOCK
    void OnApplicationQuit()
    {
        quitting = true;
    }
#endif

    void OnDestroy()
    {
#if KOE_SHARED_STOCK
        if (provider == this)
            provider = null;
#endif
#if !KOE_SHARED_STOCK
        StockPqsFarBuildBudget.Clear();
#endif
        if (installed)
            GameEvents.onGameSceneLoadRequested.Remove(SceneSwitch);
#if !KOE_SHARED_STOCK
        if (restoreCheck != null)
            restoreCheck.Cancel();
        if (stockResidency != null)
            stockResidency.Dispose();
#endif
        if (shaderPrewarm != null)
            shaderPrewarm.Dispose();
        if (farResidency != null)
            farResidency.Dispose();
        if (distantMips != null)
            distantMips.Dispose();
#if !KOE_SHARED_STOCK
        if (dormantParts != null)
            dormantParts.Dispose(quitting);
        if (fallbackAtlases != null)
            fallbackAtlases.Dispose();
#endif
    }

    static void Patch(Harmony harmony, Type type, string name, Type[] arguments, string prefix,
                      string postfix = null, string finalizer = null)
    {
        var target = AccessTools.DeclaredMethod(type, name, arguments);
        if (target == null)
            throw new MissingMethodException(type.FullName, name);
        harmony.Patch(target, Hook(prefix), Hook(postfix), finalizer: Hook(finalizer));
    }

    static HarmonyMethod Hook(string name)
    {
        return name == null ? null : new HarmonyMethod(typeof(SoeScatterResidency), name);
    }

    static void BeginBody(ScatterManager __instance, string bodyName, bool isRestart)
    {
        if (isRestart || active != null || !HighLogic.LoadedSceneIsFlight)
            return;
        ParallaxScatterBody definition;
        if (!ConfigLoader.parallaxScatterBodies.TryGetValue(bodyName, out definition) ||
            definition.loadedTextures.Count != 0)
            return;
        CelestialBody body = FlightGlobals.GetBodyByName(bodyName);
        if (body == null || body.pqsController == null || definition.fastScatters.Length == 0)
            return;

        double outerRadius = body.pqsController.radiusMax;
        double range = 0;
        foreach (var scatter in definition.fastScatters)
        {
            var distribution = scatter.distributionParams;
            range = Math.Max(range, distribution.range);
            if (distribution.fixedAltitude)
                outerRadius = Math.Max(outerRadius, body.Radius + distribution.placementAltitude);
        }
        if (range <= 0 || outerRadius < body.Radius ||
            !ScatterResidencyPolicy.Finite(range) || !ScatterResidencyPolicy.Finite(outerRadius))
            return;

        var state = new BodyTextures(__instance, body, definition, outerRadius, range);
        double gap;
        var vessel = FlightGlobals.ActiveVessel;
        if (vessel == null || vessel.mainBody != body || !state.TryGap(vessel, out gap) ||
            !ScatterResidencyPolicy.CanBeginDormant(gap))
            return;
        active = state;
        initialising = true;
    }

    static void EndBody(ScatterManager __instance, string bodyName)
    {
        ParallaxScatterShaderPrewarm.Finish(bodyName);
        if (!initialising || active == null || active.Manager != __instance)
            return;
        active.CaptureBindings();
        active.Log("deferred " + active.Bindings.Count + " material slots");
    }

    static void FinishInitialising()
    {
        initialising = false;
    }

    static void UnloadBody(ScatterManager __instance, string bodyName, bool isRestart)
    {
        if (active == null || active.Manager != __instance || active.Body.bodyName != bodyName)
            return;
        if (isRestart)
            active.RestoreBindings();
        else
            active.HoldUnfinishedLoads();
        active = null;
        // The stock unload owns the normal dispose. A restart retains its handles.
    }

    static void DestroyManager(ScatterManager __instance)
    {
        if (active == null || active.Manager != __instance)
            return;
        active.Release();
        active = null;
    }

    static bool BeforePreload(ScatterRenderer __instance)
    {
        var state = active;
        if (state == null || requesting || state.Body.bodyName != __instance.planetName)
            return true;
        if (initialising)
            return false;

        // Runtime material edits use the stock ownership and binding path thereafter.
        active = null;
        state.StartLoading();
        state.Bind(true);
        state.Log("returned to stock after material change");
        return true;
    }

    static void BeforeCull(ScatterManager __instance, Camera cam)
    {
        var state = active;
        var camera = FlightCamera.fetch;
        if (state == null || state.Manager != __instance || camera == null ||
            switchingSceneFrame == Time.frameCount ||
            Array.IndexOf(camera.cameras, cam) < 0 || state.Frame == Time.frameCount)
            return;
        var vessel = FlightGlobals.ActiveVessel;
        if (vessel == null)
            return;
        state.Frame = Time.frameCount;
        double gap;
        double now = Time.realtimeSinceStartup;
        if (vessel.mainBody != state.Body)
        {
            // A flight to a body without Parallax scatters can keep the old renderer.
            state.ReleaseWhenFar(now, state.TryGap(vessel, out gap) && ScatterResidencyPolicy.CanBeginDormant(gap));
            return;
        }
        if (!state.TryGap(vessel, out gap))
            gap = 0; // Unknown consumer position requires the original textures.
        double closing = -vessel.verticalSpeed * TimeWarp.CurrentRate;
        closing = ScatterResidencyPolicy.Finite(closing) ? Math.Max(0, closing) : 0;
        bool prefetch = ScatterResidencyPolicy.Prefetch(gap, closing);
        if (state.Stage == ScatterTextureStage.Dormant && prefetch)
            state.StartLoading();
        if (state.Stage == ScatterTextureStage.Warming && (gap <= 0 || state.AllReady()))
            state.Bind(gap <= 0);
        state.ReleaseWhenFar(now, !prefetch && ScatterResidencyPolicy.CanBeginDormant(gap));
    }

    sealed class BodyTextures
    {
        internal readonly ScatterManager Manager;
        internal readonly CelestialBody Body;
        readonly ParallaxScatterBody definition;
        readonly double outerRadius;
        readonly double range;
        internal readonly List<Binding> Bindings = new List<Binding>();
        internal ScatterTextureStage Stage;
        internal int Frame = -1;
        double farSince = -1;
        double started;

        internal BodyTextures(ScatterManager manager, CelestialBody body, ParallaxScatterBody definition,
                              double outerRadius, double range)
        {
            Manager = manager;
            Body = body;
            this.definition = definition;
            this.outerRadius = outerRadius;
            this.range = range;
        }

        internal bool TryGap(Vessel vessel, out double gap)
        {
            gap = 0;
            var flight = FlightCamera.fetch;
            if (flight == null || flight.mainCamera == null)
                return false;
            Vector3d center = Body.position;
            double vesselDistance = Vector3d.Distance(vessel.transform.position, center);
            double cameraDistance = Vector3d.Distance(flight.mainCamera.transform.position, center);
            gap = Math.Min(vesselDistance, cameraDistance) - outerRadius - range;
            return ScatterResidencyPolicy.Finite(gap);
        }

        internal void CaptureBindings()
        {
            foreach (var renderer in Manager.activeScatterRenderers)
            {
                if (renderer.planetName != Body.bodyName)
                    continue;
                var scatter = renderer.scatter;
                Capture(renderer.instancedMaterialLOD0, scatter.materialParams);
                Capture(renderer.instancedMaterialLOD1, scatter.distributionParams.lod1.materialOverride);
                Capture(renderer.instancedMaterialLOD2, scatter.distributionParams.lod2.materialOverride);
            }
        }

        void Capture(Material material, MaterialParams config)
        {
            foreach (var slot in config.shaderProperties.shaderTextures)
            {
                var property = Shader.PropertyToID(slot.Key);
                Bindings.Add(new Binding(material, property, slot.Value, material.GetTexture(property)));
            }
        }

        internal void StartLoading()
        {
            if (Stage != ScatterTextureStage.Dormant)
                return;
            started = Time.realtimeSinceStartup;
            requesting = true;
            try
            {
                foreach (var renderer in Manager.activeScatterRenderers)
                    if (renderer.planetName == Body.bodyName)
                        Preload.Invoke(renderer, null);
            }
            finally
            {
                requesting = false;
            }
            Stage = ScatterTextureStage.Warming;
            Log("prefetch requested " + definition.loadedTextures.Count + " handles");
        }

        internal bool AllReady()
        {
            foreach (var handle in definition.loadedTextures.Values)
                if (!handle.IsComplete)
                    return false;
            return true;
        }

        internal void Bind(bool mayBlock)
        {
            if (Stage != ScatterTextureStage.Warming)
                return;
            foreach (var binding in Bindings)
            {
                TextureHandle handle;
                if (binding.Material == null || string.IsNullOrEmpty(binding.Path) ||
                    !definition.loadedTextures.TryGetValue(binding.Path, out handle))
                    continue;
                try
                {
                    binding.Material.SetTexture(binding.Property, handle.GetTexture());
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception);
                }
            }
            Stage = ScatterTextureStage.Resident;
            Log("bound in " + (Time.realtimeSinceStartup - started).ToString("F3") +
                " s, synchronous fallback " + mayBlock);
        }

        internal void RestoreBindings()
        {
            if (Stage != ScatterTextureStage.Resident)
                return;
            foreach (var binding in Bindings)
                if (binding.Material != null)
                    binding.Material.SetTexture(binding.Property, binding.Original);
        }

        internal void Release()
        {
            RestoreBindings();
            if (Stage != ScatterTextureStage.Dormant)
            {
                int count = definition.loadedTextures.Count;
                HoldUnfinishedLoads();
                definition.UnloadTextures();
                Log("released " + count + " handles");
            }
            Stage = ScatterTextureStage.Dormant;
            farSince = -1;
        }

        internal void ReleaseWhenFar(double now, bool safelyFar)
        {
            if (!safelyFar || Stage == ScatterTextureStage.Dormant)
                farSince = -1;
            else if (farSince < 0)
                farSince = now;
            else if (ScatterResidencyPolicy.ReleaseAfter(now - farSince))
                Release();
        }

        internal void HoldUnfinishedLoads()
        {
            if (Stage != ScatterTextureStage.Warming)
                return;
            // The v1.0.47 loader can drop an unfinished handle from its index
            // before an outstanding bundle request supplies its texture.
            List<string> pending = null;
            foreach (var pair in definition.loadedTextures)
            {
                if (pair.Value.IsComplete)
                    continue;
                if (pending == null)
                    pending = new List<string>();
                pending.Add(pair.Key);
                closingLoads.Add(pair.Value);
            }
            if (pending != null)
                foreach (var path in pending)
                    definition.loadedTextures.Remove(path);
        }

        internal void Log(string message)
        {
            Debug.Log("[SOE Scatter Residency] " + Body.bodyName + " " + message);
        }
    }

    sealed class Binding
    {
        internal readonly Material Material;
        internal readonly int Property;
        internal readonly string Path;
        internal readonly Texture Original;

        internal Binding(Material material, int property, string path, Texture original)
        {
            Material = material;
            Property = property;
            Path = path;
            Original = original;
        }
    }
}

enum ScatterTextureStage { Dormant, Warming, Resident }
