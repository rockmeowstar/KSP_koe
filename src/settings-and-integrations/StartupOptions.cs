using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Soe.Menu
{
    public static class StartupOptions
    {
        public const string FireflyEffects = "firefly-effects";
        public const string ParallaxMemory = "parallax-memory";
        public const string WaterfallEffects = "waterfall-effects";
        public const string PlanetShineLighting = "planetshine-lighting";
        internal const string FreeIvaRenderers = "freeiva-renderer-visits";
        internal const string FreeIvaHatches = "freeiva-hatch-refresh";
        internal const string CameraToolbar = "cameratools-toolbar-lifetime";
        internal const string WetTrees = "eve-wet-trees";
        internal const string HorizonSeam = "scatterer-horizon-seam";
        internal const string DeferredSsrCleanup = "deferred-ssr-cleanup";
        internal const string EveMappedDds = "eve-mapped-dds";
        internal const string ScattererShadowLifetime = "scatterer-shadow-lifetime";
        internal const string ScattererScreenCopyReuse = "scatterer-screen-copy-reuse";
        internal const string EveCurveBake = "eve-curve-bake";
        internal const string EveIntersectionSort = "eve-intersection-sort";
        internal const string EveOverlapMemo = "eve-overlap-memo";
        internal const string EveTextureLookup = "eve-texture-lookup";
        internal const string EveRenderLayerOrder = "eve-render-layer-order";
        internal const string ScattererMotionMatrices = "scatterer-motion-matrices";
        internal const string EveMaterialMatrices = "eve-material-matrices";
        internal const string EveAxisRotation = "eve-axis-rotation";
        internal const string EveTargetLifetime = "eve-target-lifetime";
        internal const string EveAlphaNames = "eve-alpha-names";
        internal const string EveRenderTextureBacking = "eve-render-texture-backing";
        internal const string EveParticleCommandBuffers = "eve-particle-command-buffers";
        internal const string EveParticleFieldCleanup = "eve-particle-field-cleanup";
        internal const string ScattererRendererValidity = "scatterer-renderer-validity";
        internal const string PqsTangentNormals = "pqs-tangent-normals";
        internal const string MultiCorePhysics = "multi-core-physics";
        internal static readonly string[] Keys = {
            "physics", "parts", "rendering", "loading", "terrain", "portraits", "save-load", MultiCorePhysics,
            "community-loading", "community-textures",
            "far-aerodynamics", "far-geometry", "far-integration", "far-textures",
#if KOE_RETOOLED
            "waterfall-lifetime", "waterfall-numeric", "flight-shock-tangent", "Firefly.StockTrailGate",
#endif
            "Firefly.ZeroStrengthGate", "Firefly.DepthLighting", "Firefly.GlobalCommandDedup", "Firefly.AtomicCalls",
            "Firefly.DepthBudget", "Firefly.NativeDepth", FireflyEffects, ParallaxMemory, WaterfallEffects, PlanetShineLighting,
            WetTrees, HorizonSeam, DeferredSsrCleanup, EveMappedDds, EveCurveBake,
#if !SOE_CLOUD_RELEASE
            ScattererShadowLifetime,
            ScattererScreenCopyReuse, EveIntersectionSort, EveOverlapMemo, EveTextureLookup,
            EveRenderLayerOrder, EveMaterialMatrices, EveAxisRotation, EveParticleCommandBuffers, EveParticleFieldCleanup,
            ScattererRendererValidity, PqsTangentNormals,
#endif
            ScattererMotionMatrices, EveTargetLifetime,
            EveAlphaNames, EveRenderTextureBacking, FreeIvaRenderers, FreeIvaHatches, CameraToolbar
        };
        internal static readonly string DataDirectory = Path.Combine(
            Path.GetDirectoryName(Path.GetDirectoryName(typeof(StartupOptions).Assembly.Location)), "PluginData");
        private static string ConfigFile { get { return Path.Combine(DataDirectory, "options.cfg"); } }
        private static readonly Dictionary<string, bool> Running = ReadRunning();

        public static bool CommunityInstalled
        {
            get
            {
#if KOE_RETOOLED
                return AppDomain.CurrentDomain.GetAssemblies().Any(assembly =>
                    assembly.GetName().Name == "KSPCommunityFixes" &&
                    assembly.GetType("KSPCommunityFixes.KSPCommunityFixes", false) != null);
#else
                return AssemblyInstalled("KSPCommunityFixes");
#endif
            }
        }
        public static bool FarInstalled { get { return AssemblyInstalled("FerramAerospaceResearch"); } }
        public static bool FireflyInstalled { get { return AssemblyInstalled("Firefly"); } }
        public static bool ParallaxInstalled { get { return AssemblyInstalled("ParallaxContinued"); } }
        public static bool WaterfallInstalled { get { return AssemblyInstalled("Waterfall"); } }
        internal static bool PlanetShineInstalled { get { return AssemblyInstalled("PlanetShine"); } }
        internal static bool FireflyPortInstalled
        {
            get
            {
#if KOE_RETOOLED
                return Koe.Retooled.RetooledRuntime.IsReviewedAssembly(typeof(Versioning).Assembly) &&
                    RetooledPayload("KOE.Retooled.Firefly.dll.koepayload");
#else
                return AssemblyInstalled("StockOverEngineering.Firefly");
#endif
            }
        }

        internal static bool WaterfallPortInstalled
        {
            get
            {
#if KOE_RETOOLED
                return RetooledPayload("KOE.Retooled.Waterfall.dll.koepayload");
#else
                if (FlightModCompatibility.WaterfallAvailable) return true;
                var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(
                    candidate => candidate.GetName().Name == "WaterfallMaterialBatchRuntime");
                if (assembly == null) return false;
                var type = assembly.GetType("WaterfallWork.MaterialBatchRuntime", false);
                return assembly.GetType("WaterfallWork.WaterfallCompatibility", false) == null &&
                    type != null && type.GetField("EffectsEnabled",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static) != null;
#endif
            }
        }

        internal static bool FarPhysicsSupported
        {
            get
            {
#if KOE_RETOOLED
                return RetooledPayload("KOE.Retooled.Far.dll.koepayload");
#else
                return FlightModCompatibility.FarAvailable;
#endif
            }
        }

        private const string FarDragCube = "DragCubeFarDirect.dll.bin";

        internal static bool FarIntegrationSupported
        {
            get { return FarInstalled && File.Exists(Path.Combine(DataDirectory, "Payloads", FarDragCube)); }
        }

        internal static bool FarVoxelPoolSupported
        {
            get
            {
#if KOE_RETOOLED
                return RetooledPayload("KOE.Retooled.Far.dll.koepayload");
#else
                var helper = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(
                    assembly => assembly.GetName().Name == "StockOverEngineering.FarVoxelPool");
                if (helper == null) return false;
                var bootstrap = helper.GetType("Soe.FarVoxelPool.Bootstrap");
                return bootstrap != null && (bool)bootstrap.GetProperty("Available").GetValue(null, null);
#endif
            }
        }

        internal static bool FarTexturesSupported
        {
            get
            {
                if (!CommunityInstalled || !FarInstalled) return false;
                var helper = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(
                    assembly => assembly.GetName().Name == "SoeFarTextureAdmission");
                if (helper == null) return false;
                var method = helper.GetType("Soe.FarTextureCache.AssetAdmission")
                    .GetMethod("IsSupported", new[] { typeof(string) });
                if (method == null) return false;
                return (bool)method.Invoke(null, new object[] { Path.GetFullPath(Path.Combine(DataDirectory, "../..")) });
            }
        }

        internal static bool AssemblyInstalled(string name)
        {
            return AppDomain.CurrentDomain.GetAssemblies().Any(
                assembly => string.Equals(assembly.GetName().Name, name, StringComparison.OrdinalIgnoreCase));
        }

#if KOE_RETOOLED
        internal static bool RetooledPayload(string file)
        {
            return File.Exists(Path.Combine(DataDirectory, "Payloads", file));
        }
#endif

        public static bool Enabled(string key)
        {
            if (key == "texture-route") key = CommunityInstalled ? "community-textures" : "loading";
            return Running[key];
        }

        public static IEnumerable<string> EnabledModules(string manifest)
        {
            foreach (var row in File.ReadLines(manifest))
            {
                var name = row.Split('\t')[0];
                string category;
                switch (name)
                {
                    case "drag-cube": case "buoyancy-pose": case "origin-velocity": case "drag-axis-area":
                    case "zero-force": case "thermal-corners": case "thermal-basis": case "sync-gate":
                    case "lift-projection":
                        category = "physics"; break;
                    case "engine-groups": case "priority-fuel": case "resource-mass": case "fuel-index":
                    case "module-slot": case "engine-pose": case "fuel-totals-array":
                        category = "parts"; break;
                    case "vertex-bindings": case "particle-effect": case "prefab-fx-unused-velocity":
                        category = "rendering"; break;
                    case "partset-lifetime": case "commnet-lifetime": case "scene-lifetime":
                    case "config-compaction": case "static-font-atlas":
                        category = "loading"; break;
                    case "pqs-pool": case "terrain-blend": case "maps-cached":
                        category = "terrain"; break;
                    case "crew-pause":
                        if (Enabled("loading") || Enabled("portraits")) yield return row;
                        continue;
                    default:
                        throw new InvalidDataException("Unknown SOE module: " + name);
                }
                bool moduleEnabled;
                if (!Enabled(category) ||
                    (Running.TryGetValue("module." + name, out moduleEnabled) && !moduleEnabled) ||
                    (name == "thermal-basis" && !Running["module.thermal-corners"]))
                    continue;
                if (name == "drag-cube" && Enabled("far-integration") && FarIntegrationSupported)
                {
                    var fields = row.Split('\t');
                    fields[1] = FarDragCube;
                    yield return string.Join("\t", fields);
                }
                else yield return row;
            }
        }

        public static void Disarm(MonoBehaviour addon)
        {
            addon.enabled = false;
            UnityEngine.Object.Destroy(addon);
        }

        private static Dictionary<string, bool> ReadRunning()
        {
            OptimizationPreset preset;
            return Read(out preset);
        }

        internal static Dictionary<string, bool> Read(out OptimizationPreset preset)
        {
            preset = OptimizationPreset.Custom;
            var values = Keys.ToDictionary(key => key,
                key => key != MultiCorePhysics && key != FireflyEffects && key != DeferredSsrCleanup &&
#if KOE_RETOOLED
                    key != "flight-shock-tangent" &&
#endif
                    key != EveMappedDds && key != ScattererShadowLifetime &&
                    key != ScattererScreenCopyReuse && key != EveCurveBake && key != EveIntersectionSort &&
                    key != EveOverlapMemo && key != EveTextureLookup && key != EveRenderLayerOrder &&
                    key != ScattererMotionMatrices && key != EveMaterialMatrices && key != EveAxisRotation &&
                    key != EveTargetLifetime && key != EveAlphaNames && key != EveRenderTextureBacking &&
                    key != EveParticleCommandBuffers && key != EveParticleFieldCleanup &&
                    key != ScattererRendererValidity && key != PqsTangentNormals &&
                    !key.StartsWith("Firefly.", StringComparison.Ordinal),
                StringComparer.Ordinal);
            foreach (ModuleOption module in OptimizationSettings.Modules)
                values.Add(module.Key, true);
#if SOE_CLOUD_RELEASE
            foreach (string key in new[] { DeferredSsrCleanup, EveMappedDds, EveRenderTextureBacking,
                EveTargetLifetime, EveAlphaNames, EveCurveBake, ScattererMotionMatrices })
                values[key] = true;
#endif
#if KOE_RETOOLED
            values[FireflyEffects] = true;
            values["Firefly.ZeroStrengthGate"] = true;
            values["Firefly.StockTrailGate"] = true;
#endif
            try
            {
                if (!File.Exists(ConfigFile)) return values;
                foreach (var line in File.ReadLines(ConfigFile))
                {
                    var separator = line.IndexOf('=');
                    if (separator <= 0) continue;
                    var key = line.Substring(0, separator).Trim();
                    var text = line.Substring(separator + 1).Trim();
                    bool value;
                    if (key == "preset")
                        OptimizationSettings.ParsePreset(text, out preset);
                    else if (values.ContainsKey(key) && bool.TryParse(text, out value))
                        values[key] = value;
                }
            }
            catch (IOException error) { Debug.LogWarning("[SOE Settings] " + error.Message); }
            catch (UnauthorizedAccessException error) { Debug.LogWarning("[SOE Settings] " + error.Message); }
            return values;
        }

        internal static void Save(Dictionary<string, bool> values, OptimizationPreset preset)
        {
            var temporary = ConfigFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                var lines = new List<string> { "preset = " + preset };
                lines.AddRange(values.OrderBy(entry => entry.Key, StringComparer.Ordinal)
                    .Select(entry => entry.Key + " = " + (entry.Value ? "true" : "false")));
                if (File.Exists(ConfigFile))
                {
                    foreach (string line in File.ReadLines(ConfigFile))
                    {
                        int separator = line.IndexOf('=');
                        string key = separator > 0 ? line.Substring(0, separator).Trim() : "";
                        if (key != "preset" && !values.ContainsKey(key)) lines.Add(line);
                    }
                }
                File.WriteAllLines(temporary, lines);
                if (File.Exists(ConfigFile)) File.Replace(temporary, ConfigFile, null);
                else File.Move(temporary, ConfigFile);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }
        }
    }
}
