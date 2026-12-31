using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;

namespace Soe.Menu
{
#if KOE_RETOOLED
    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
#else
    [KSPAddon(KSPAddon.Startup.Instantly, true)]
#endif
    public sealed class OptionsWindow : MonoBehaviour
    {
        private const string Lock = "StockOverEngineering.Options";
        private const string SidebarName = "Kerbal Overengineering";
        private static readonly Color Outline = new Color32(123, 139, 158, 255);
        // VesselSpawnDialog uses a 191-alpha shell and a 100-alpha tint on its inner panels.
        private static readonly Color FrameGlass = new Color32(50, 53, 60, 191);
        private static readonly Color Inset = new Color32(92, 98, 110, 100);
        private const int ScrollWidth = 16;
        private const float DetailInset = 9;
        private const float DescriptionTopInset = 13;
        private static readonly Color Accent = new Color32(205, 229, 113, 255);
        private static readonly Color Light = new Color32(236, 238, 246, 255);
        private static readonly Color Muted = new Color32(184, 196, 205, 255);
        private enum Section { Stock, Physics, Community, Far, Firefly, Parallax, Waterfall, CloudPack, Bugfixes, FreeIva, CameraTools, PlanetShine, Potato }
        private static bool CloudPackAvailable
        {
            get
            {
#if KOE_RETOOLED_STABLE_FAR
                return StartupOptions.AssemblyInstalled("EVEManager") || StartupOptions.AssemblyInstalled("Scatterer");
#else
                return StartupOptions.AssemblyInstalled("EVEManager");
#endif
            }
        }
        private static bool FreeIvaAvailable { get { return StartupOptions.AssemblyInstalled("FreeIva"); } }
        private static bool CameraToolsAvailable { get { return StartupOptions.AssemblyInstalled("CameraTools"); } }
        private const int AtlasColumns = 4;
        private const int BugIcon = 11;
        private static readonly Option[] Options = {
            new Option(Section.Physics, 0, "physics", "Physics & Aerodynamics",
                "Optimizes forces, drag, lift and heat calculations during flight."),
            new Option(Section.Physics, 0, StartupOptions.PhysicsAcceleration, "Physics Acceleration",
                "Accelerates stock heat shielding, aerodynamic coefficients, fuel routing and collision queries. Enabled by default. Restart KSP to apply changes."),
            new Option(Section.Physics, 0, StartupOptions.MultiCorePhysics, "Multicore Heat Shielding",
                "Runs heat shielding calculations on multiple CPU cores for large vessels. Requires Physics & Aerodynamics and Physics Acceleration. Save and restart."),
            new Option(Section.Physics, 0, StartupOptions.SimdHeatProjection, "Vectorized Heat Projection",
                "Uses a native CPU kernel for heat shielding on supported Windows builds. Requires Physics & Aerodynamics and Physics Acceleration. Save and restart."),
            new Option(Section.Stock, 1, "parts", "Parts & Resources",
                "Speeds up part and module lookups, resource mass updates and fuel routing."),
            new Option(Section.Stock, 2, "rendering", "Rendering & Effects",
                "Reduces repeated rendering work for lights, shadows, shader constants and particles."),
            new Option(Section.Stock, 3, "loading", "Loading & Memory",
                "Speeds up stock asset loading and releases unused resources during scene changes."),
            new Option(Section.Stock, 4, "terrain", "Terrain & Maps",
                "Optimizes terrain generation and material blending and reuses map data."),
            new Option(Section.Stock, 5, "portraits", "Fast Portraits",
                "Speeds up live crew portraits and budgets their updates on large crews."),
            new Option(Section.Community, 6, "community-loading", "DLC Loading",
                "Prepares an early cache for expansion bundles that the KSPCF loader can reuse."),
            new Option(Section.Community, 7, "community-textures", "Texture Memory",
                "Reduces dedicated GPU memory for reviewed textures loaded by KSPCF. Supported on Windows x64 with Direct3D 11."),
            new Option(Section.Far, 0, "far-aerodynamics", "Flight Aerodynamics",
                "Speeds up vector calculations in FAR's aerodynamic forces."),
            new Option(Section.Far, 0, StartupOptions.FarAcceleration, "FAR Acceleration",
                "Accelerates compatible FAR mesh projection, stress checks, crossflow curves and voxel processing. Enabled by default. Restart KSP to apply changes."),
            new Option(Section.Far, 8, "far-geometry", "Geometry & Voxels",
                "Reduces the memory used by the FAR voxel pool. The optimized FAR build also speeds up geometry calculations."),
            new Option(Section.Far, 9, "far-integration", "KSP Physics Integration",
                "Speeds up drag cube updates when FAR is active."),
            new Option(Section.Far, 7, "far-textures", "Texture Memory",
                "Reduces dedicated GPU memory on supported FAR and KSPCF installations."),
            new Option(Section.Stock, 10, "save-load", "Save & Load",
                "Reduces temporary allocations when loading standard KSP saves. Uses the stock save format."),
            new Option(Section.Firefly, 2, StartupOptions.FireflyEffects, "Atmospheric Effects",
                "Releases resources when Firefly windows close. With Direct3D 11 and Rendering & Effects enabled, " +
                "also skips redundant draws in Firefly's depth camera."),
            new Option(Section.Parallax, 7, StartupOptions.ParallaxMemory, "Texture & Scatter Memory",
                "Keeps distant planet views ready, preserves full detail near the surface and releases unused textures and scatter resources."),
            new Option(Section.Waterfall, 2, StartupOptions.WaterfallEffects, "Exhaust Effects",
                "Batches shader updates for exhaust plumes and releases their materials after a flight is unloaded."),
            new Option(Section.PlanetShine, 2, StartupOptions.PlanetShineLighting, "Replace PlanetShine",
                "Combines PlanetShine's reflected lights into one. Keeps its planet colors and atmospheric ambient lighting."),
            new Option(Section.Bugfixes, BugIcon, StartupOptions.WetTrees, "Wet Trees",
                "Corrects the wet-surface shader in EVE to prevent distant trees from appearing white or overly shiny."),
            new Option(Section.Bugfixes, BugIcon, StartupOptions.HorizonSeam, "Horizon Seam",
                "Corrects the Scatterer shader that can draw a dashed line below the horizon."),
            new Option(Section.Bugfixes, BugIcon, StartupOptions.DeferredSsrCleanup, "Deferred SSR Cleanup",
                "Releases reflection resources when Deferred removes a camera or its reflection component."),
            new Option(Section.FreeIva, 5, StartupOptions.FreeIvaRenderers, "Interior Renderers",
                "Reuses a renderer list when entering or leaving an interior module."),
            new Option(Section.FreeIva, 5, StartupOptions.FreeIvaHatches, "Hatch Connections",
                "Combines repeated refreshes for the same hatch in the same frame."),
            new Option(Section.CameraTools, BugIcon, StartupOptions.CameraToolbar, "Toolbar Lifetime",
                "Relinks the toolbar button to the current camera controller after a scene change."),
#if !SOE_CLOUD_RELEASE
            new Option(Section.Bugfixes, BugIcon, StartupOptions.EveParticleFieldCleanup, "EVE Particle Field Cleanup",
                "Removes retired weather fields and cameras from EVE's particle renderer."),
#endif
            new Option(Section.CloudPack, 7, StartupOptions.EveMappedDds, "EVE Texture Loading",
                "Avoids duplicate managed buffers when uploading large DDS textures."),
            new Option(Section.CloudPack, 7, StartupOptions.EveRenderTextureBacking, "EVE Cloud Texture Memory",
                "Keeps selected cloud textures on the GPU and restores their readable copy when the game needs it."),
            new Option(Section.CloudPack, 2, StartupOptions.EveCurveBake, "Volumetric Curve Baking",
                "Reuses identical interpolated values within each column when baking cloud curves."),
#if !SOE_CLOUD_RELEASE
            new Option(Section.CloudPack, 2, StartupOptions.EveParticleCommandBuffers, "EVE Particle Draw Commands",
                "Reuses weather draw command buffers after EVE detaches them."),
            new Option(Section.CloudPack, 2, StartupOptions.ScattererShadowLifetime, "Scatterer Shadow Resources",
                "Releases replaced shadow-copy command buffers and detaches destroyed scene owners."),
            new Option(Section.CloudPack, 2, StartupOptions.ScattererScreenCopyReuse, "Scatterer Screen Copies",
                "Reuses unchanged command lists for the camera color and depth copies."),
            new Option(Section.CloudPack, 2, StartupOptions.EveIntersectionSort, "Volumetric Layer Ordering",
                "Sorts the private cloud intersection list in place and preserves tie order."),
            new Option(Section.CloudPack, 2, StartupOptions.EveOverlapMemo, "Volumetric Layer Geometry",
                "Reuses cloud overlap intervals while their layer identities and boundary values match."),
            new Option(Section.CloudPack, 7, StartupOptions.EveTextureLookup, "EVE Texture Lookup",
                "Checks loaded textures before allocating paths for the on-disk alternatives."),
#endif
            new Option(Section.CloudPack, 2, StartupOptions.EveAlphaNames, "EVE Mask Property Names",
                "Reuses shader property and keyword names for frequently used cloud alpha masks."),
#if !SOE_CLOUD_RELEASE
            new Option(Section.CloudPack, 2, StartupOptions.EveRenderLayerOrder, "Volumetric Render Priorities",
                "Reuses the stable layer order while the participating layers and priority values match."),
            new Option(Section.CloudPack, 2, StartupOptions.EveMaterialMatrices, "Volumetric Camera Matrices",
                "Reuses the camera transform for the two matrix values written during cloud material setup."),
            new Option(Section.CloudPack, 2, StartupOptions.EveAxisRotation, "EVE Cloud Rotation",
                "Removes repeated normalization of the three unit axes used to rotate cloud detail."),
            new Option(Section.CloudPack, 2, StartupOptions.ScattererRendererValidity, "Scatterer Renderer Checks",
                "Uses the verified Unity liveness check for craft renderers."),
#endif
            new Option(Section.CloudPack, 7, StartupOptions.EveTargetLifetime, "Cloud Render Cleanup",
                "Disposes the cloud renderer's released textures, materials and command buffers."),
            new Option(Section.CloudPack, 2, StartupOptions.ScattererMotionMatrices, "Scatterer Motion Vectors",
                "Speeds up the matrix comparisons that decide whether craft renderers moved.")
        };
        private struct Option
        {
            internal readonly Section Group;
            internal readonly int Icon;
            internal readonly string Key, Name, Detail;
            internal Option(Section group, int icon, string key, string name, string detail)
            {
                Group = group;
                Icon = icon;
                Key = key;
                Name = name;
                Detail = detail;
            }
        }

        private ApplicationLauncherButton button;
        private int windowId;
        private Texture2D icon, optionIcons, artwork;
        private Texture2D optionTileGray, optionTileGreen, grayTile, greenTile;
        private Texture2D steel, headingMetal, inactiveGrip, selectionGrip, hoverGrip;
        private Texture2D closeMetal, sidebar, soeglass, wellGlass, scrollTrack, scrollThumb;
        private OptimizationSettings profile;
        private Dictionary<string, bool> draft { get { return profile.Values; } }
        private readonly HashSet<string> availableModules = new HashSet<string>(StringComparer.Ordinal);
#if KOE_RETOOLED_STABLE_FAR
        private readonly Dictionary<string, string> adapterReasons = new Dictionary<string, string>(StringComparer.Ordinal);
        private string heatProjectionReason;
        private bool hasNativeHeatProjection;
#endif
        private ModuleOption[] tuning = new ModuleOption[0];
        private Rect area;
        private GUIStyle heading, label, selectedLabel, caption, paragraph, artworkCaption, action;
        private GUIStyle metalStyle, headingPlateStyle, frameStyle, wellStyle, sidebarStyle;
        private GUISkin menuSkin;
        private Vector2 sectionScroll, optionScroll, detailScroll;
        private int selected = -1;
        private bool visible, communityAvailable, farAvailable, farPhysicsSupported, farIntegrationSupported;
        private bool farTexturesSupported, farVoxelPoolSupported, dirty, locked;
        private bool fireflyAvailable, fireflyPortAvailable;
        private bool parallaxAvailable, parallaxMemorySupported;
        private bool waterfallAvailable, waterfallPortAvailable;
        private bool planetShineAvailable, planetShineSupported;
        private Section section;
        private string status = "";
#if KOE_RETOOLED
        private readonly HashSet<string> stockOptions = new HashSet<string>(StringComparer.Ordinal);
#endif

        private void Awake()
        {
#if KOE_RETOOLED
            if (!Koe.Retooled.RetooledRuntime.IsSupported(Versioning.version_major, Versioning.version_minor,
                    Application.unityVersion, AppDomain.CurrentDomain.GetAssemblies()))
            {
                Destroy(this);
                return;
            }
#endif
            windowId = GetInstanceID();
            DontDestroyOnLoad(gameObject);
            try
            {
                icon = ReadTexture("KOE.png");
                optionIcons = ReadTexture("OptionIcons.png");
                optionTileGray = ReadTexture("OptionTileGray.png");
                optionTileGreen = ReadTexture("OptionTileGreen.png");
                steel = ReadTexture("OptionRow.png");
                headingMetal = ReadTexture("TitlePlate.png");
                inactiveGrip = MakeGrip(new Color32(169, 169, 169, 255), new Color32(104, 104, 104, 255));
                selectionGrip = MakeGrip(new Color32(129, 168, 51, 255), new Color32(67, 99, 13, 255));
                hoverGrip = MakeGrip(new Color32(169, 215, 65, 255), new Color32(98, 143, 15, 255));
                closeMetal = ReadTexture("Close.png");
                sidebar = ReadTexture("Sidebar.png");
                soeglass = MakeGlass(FrameGlass, new Color32(31, 34, 38, 191), 9);
                wellGlass = MakeGlass(Inset, Inset, 4);
                scrollTrack = ReadTexture("ScrollbarTrack.png");
                scrollThumb = ReadTexture("ScrollbarThumb.png");
                artwork = ReadTexture("MenuArtwork.png");
            }
            catch (Exception error)
            {
                Debug.LogError("[SOE Settings] " + error);
                Destroy(this);
                return;
            }
            GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
            GameEvents.onGUIApplicationLauncherDestroyed.Add(RemoveButton);
            GameEvents.onGameSceneLoadRequested.Add(SceneChanging);
            if (ApplicationLauncher.Ready) AddButton();
        }

        private static Texture2D ReadTexture(string filename)
        {
            byte[] pixels = File.ReadAllBytes(Path.Combine(StartupOptions.DataDirectory, filename));
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!ImageConversion.LoadImage(texture, pixels, true))
            {
                Destroy(texture);
                throw new InvalidDataException("Could not decode " + filename);
            }
            texture.filterMode = FilterMode.Bilinear;
            texture.wrapMode = TextureWrapMode.Clamp;
            return texture;
        }

        private static Texture2D MakeGrip(Color upper, Color lower)
        {
            const int width = 9, height = 40;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var pixels = new Color[width * height];
            for (int y = 0; y < height; ++y)
            {
                Color face = Color.Lerp(lower, upper, Mathf.SmoothStep(0, 1, (y / (height - 1f) - .25f) * 2.9f));
                for (int x = 0; x < width; ++x)
                {
                    Color edge = x < 2 ? Color.Lerp(face, Light, .27f)
                        : x > 6 ? Color.Lerp(face, Color.black, .5f) : face;
                    edge.a *= CornerCoverage(x, y, width, height, 4);
                    pixels[y * width + x] = edge;
                }
            }
            return FinishTexture(texture, pixels);
        }

        private static Texture2D MakeGlass(Color face, Color rim, int radius)
        {
            const int size = 24;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            for (int y = 0; y < size; ++y)
            {
                for (int x = 0; x < size; ++x)
                {
                    float distance = RoundedDistance(x, y, size, size, radius);
                    Color pixel = Color.Lerp(rim, face, Mathf.Clamp01(-distance - .6f));
                    pixel.a *= Mathf.Clamp01(.5f - distance);
                    pixels[y * size + x] = pixel;
                }
            }
            return FinishTexture(texture, pixels);
        }

        private static Texture2D FinishTexture(Texture2D texture, Color[] pixels)
        {
            texture.SetPixels(pixels);
            texture.Apply(false, true);
            texture.wrapMode = TextureWrapMode.Clamp;
            return texture;
        }

        private static float CornerCoverage(int x, int y, int width, int height, int radius)
        {
            return Mathf.Clamp01(.5f - RoundedDistance(x, y, width, height, radius));
        }

        private static float RoundedDistance(int x, int y, int width, int height, int radius)
        {
            float horizontal = Mathf.Abs(x + .5f - width * .5f) - (width * .5f - radius);
            float vertical = Mathf.Abs(y + .5f - height * .5f) - (height * .5f - radius);
            return new Vector2(Mathf.Max(horizontal, 0), Mathf.Max(vertical, 0)).magnitude +
                Mathf.Min(Mathf.Max(horizontal, vertical), 0) - radius;
        }

        private void AddButton()
        {
            if (button != null || ApplicationLauncher.Instance == null) return;
            button = ApplicationLauncher.Instance.AddModApplication(
                Open, Close, null, null, null, null,
                ApplicationLauncher.AppScenes.SPACECENTER | ApplicationLauncher.AppScenes.FLIGHT |
                ApplicationLauncher.AppScenes.MAPVIEW | ApplicationLauncher.AppScenes.VAB |
                ApplicationLauncher.AppScenes.SPH | ApplicationLauncher.AppScenes.TRACKSTATION, icon);
        }

        private void Open()
        {
            profile = StartupOptions.ReadProfile();
#if !KOE_RETOOLED
            potatoAvailable = CheckPotatoAvailability();
            if (!potatoAvailable) profile.Potato = PotatoProfile.Off;
#endif
            RefreshAvailableModules();
#if KOE_RETOOLED
            RefreshRetooledStockOptions();
#endif
            dirty = false;
            status = "";
            communityAvailable = StartupOptions.CommunityInstalled;
            farAvailable = StartupOptions.FarInstalled;
            fireflyAvailable = StartupOptions.FireflyInstalled;
            fireflyPortAvailable = fireflyAvailable && StartupOptions.FireflyPortInstalled;
            parallaxAvailable = StartupOptions.ParallaxInstalled;
#if KOE_RETOOLED
            parallaxMemorySupported = parallaxAvailable &&
                DesktopGraphics.SupportsTextureUploads(Application.platform, SystemInfo.graphicsDeviceType) &&
                Koe.Retooled.RetooledRuntime.HasRetooledTextureLoader(AppDomain.CurrentDomain.GetAssemblies()) &&
                Koe.Retooled.RetooledRuntime.HasParallaxProfile(typeof(Versioning).Assembly,
                    Path.Combine(StartupOptions.DataDirectory, "Parallax")) &&
                StartupOptions.RetooledPayload("KOE.Retooled.Parallax.dll.koepayload");
#else
            parallaxMemorySupported = parallaxAvailable && ParallaxStartup.Available;
#endif
            waterfallAvailable = StartupOptions.WaterfallInstalled;
            waterfallPortAvailable = waterfallAvailable && StartupOptions.WaterfallPortInstalled;
            planetShineAvailable = StartupOptions.PlanetShineInstalled;
#if KOE_RETOOLED
            planetShineSupported = planetShineAvailable && StartupOptions.AssemblyInstalled("KOE.Retooled.Companions") &&
                Koe.Retooled.RetooledRuntime.IsReviewedManagedAssembly(typeof(Versioning).Assembly);
#else
            planetShineSupported = planetShineAvailable && PlanetShineLighting.Supported;
#endif
            farPhysicsSupported = farAvailable && StartupOptions.FarPhysicsSupported;
            farVoxelPoolSupported = farAvailable && StartupOptions.FarVoxelPoolSupported;
            farIntegrationSupported = farAvailable && StartupOptions.FarIntegrationSupported;
            farTexturesSupported = farAvailable && StartupOptions.FarTexturesSupported;
#if KOE_RETOOLED_STABLE_FAR
            RefreshRetooledAdapterReasons();
            planetShineSupported = planetShineAvailable &&
                AdapterBoolean("KOE.Retooled.Companions", "PlanetShineLighting", "Supported");
#endif
            SelectSection(Section.Stock);
            sectionScroll = Vector2.zero;
            float width = Math.Min(920, Screen.width - 28);
            float height = Math.Min(570, Screen.height - 28);
            area = new Rect((Screen.width - width) / 2, (Screen.height - height) / 2, width, height);
            visible = true;
        }

        private void Close()
        {
            visible = false;
            ReleaseLock();
        }

        private void SceneChanging(GameScenes scene)
        {
            Close();
            if (button != null) button.SetFalse(false);
        }

        private void RemoveButton()
        {
            Close();
            var previous = button;
            button = null;
            if (previous != null && ApplicationLauncher.Instance != null)
                ApplicationLauncher.Instance.RemoveModApplication(previous);
        }

        private void OnDestroy()
        {
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            GameEvents.onGUIApplicationLauncherDestroyed.Remove(RemoveButton);
            GameEvents.onGameSceneLoadRequested.Remove(SceneChanging);
            RemoveButton();
            foreach (var texture in new[] { icon, optionIcons, artwork, steel, headingMetal, inactiveGrip,
                selectionGrip, hoverGrip, closeMetal, sidebar, soeglass, wellGlass, scrollTrack, scrollThumb,
                optionTileGray, optionTileGreen })
                if (texture != null) Destroy(texture);
            if (menuSkin != null) Destroy(menuSkin);
        }

        private void ReleaseLock()
        {
            if (!locked) return;
            InputLockManager.RemoveControlLock(Lock);
            locked = false;
        }

        private void OnGUI()
        {
            if (!visible) return;
            var previousSkin = GUI.skin;
            if (menuSkin == null)
            {
                menuSkin = Instantiate(HighLogic.fetch != null && HighLogic.Skin != null ? HighLogic.Skin : previousSkin);
                menuSkin.scrollView = new GUIStyle();
                BindStockUiTextures();
            }
            GUI.skin = menuSkin;
            if (heading == null)
            {
                heading = MakeStyle(19, Light, FontStyle.Bold);
                label = MakeStyle(15, Light, FontStyle.Bold);
                selectedLabel = MakeStyle(15, Accent, FontStyle.Bold);
                caption = MakeStyle(13, Muted, FontStyle.Normal);
                artworkCaption = MakeStyle(15, Light, FontStyle.Bold);
                artworkCaption.alignment = TextAnchor.MiddleCenter;
                paragraph = MakeStyle(14, Light, FontStyle.Normal);
                paragraph.wordWrap = true;
                paragraph.alignment = TextAnchor.UpperLeft;
                action = new GUIStyle(GUI.skin.button);
                action.fontSize = 14;
                action.fontStyle = FontStyle.Bold;
                action.alignment = TextAnchor.MiddleCenter;
                metalStyle = SurfaceStyle(steel, new RectOffset(9, 4, 3, 3));
                headingPlateStyle = SurfaceStyle(headingMetal, new RectOffset(9, 27, 12, 12));
                frameStyle = SurfaceStyle(soeglass, new RectOffset(10, 10, 10, 10));
                wellStyle = SurfaceStyle(wellGlass, new RectOffset(5, 5, 5, 5));
                sidebarStyle = SurfaceStyle(sidebar, new RectOffset(10, 82, 54, 10));
            }
            bool inside = area.Contains(Event.current.mousePosition);
            if (inside && !locked)
            {
                InputLockManager.SetControlLock(ControlTypes.ALL_SHIP_CONTROLS | ControlTypes.CAMERACONTROLS, Lock);
                locked = true;
            }
            else if (!inside) ReleaseLock();
            try { area = GUI.Window(windowId, area, Draw, GUIContent.none, GUIStyle.none); }
            finally { GUI.skin = previousSkin; }
        }

        private static GUIStyle SurfaceStyle(Texture2D texture, RectOffset border)
        {
            var style = new GUIStyle { border = border };
            style.normal.background = texture;
            return style;
        }

        private void BindStockUiTextures()
        {
            Texture2D track = scrollTrack;
            Texture2D thumb = scrollThumb;
            grayTile = optionTileGray;
            greenTile = optionTileGreen;
            foreach (var texture in Resources.FindObjectsOfTypeAll<Texture2D>())
            {
                if (texture.width == 70 && texture.height == 70)
                {
                    if (texture.name == "R&D_node_bg_gray") grayTile = texture;
                    if (texture.name == "R&D_node_bg_green") greenTile = texture;
                }
                if (texture.width != ScrollWidth) continue;
                if (texture.height == 34 && texture.name == "scrollbarVbg")
                    track = texture;
                if (texture.height == 182 && texture.name == "scrollbarVknob")
                    thumb = texture;
            }
            // These stock textures are borrowed by the local skin. The fallback textures remain owned here.
            menuSkin.verticalScrollbar = ScrollStyle(menuSkin.verticalScrollbar, track, new RectOffset(1, 2, 4, 4));
            menuSkin.verticalScrollbarThumb = ScrollStyle(menuSkin.verticalScrollbarThumb, thumb, new RectOffset(0, 0, 12, 12));
        }

        private static GUIStyle ScrollStyle(GUIStyle original, Texture2D texture, RectOffset border)
        {
            var style = new GUIStyle(original)
            {
                border = border,
                margin = new RectOffset(0, 0, 0, 0),
                padding = new RectOffset(0, 0, 0, 0),
                fixedWidth = ScrollWidth,
                fixedHeight = 0
            };
            style.normal.background = style.hover.background = style.active.background = texture;
            return style;
        }

        private static GUIStyle MakeStyle(int size, Color color, FontStyle weight)
        {
            var style = new GUIStyle(GUI.skin.label);
            style.normal.textColor = color;
            style.fontStyle = weight;
            style.fontSize = size;
            style.alignment = TextAnchor.MiddleLeft;
            return style;
        }

        private static void Fill(Rect rect, Color color)
        {
            if (Event.current.type != EventType.Repaint) return;
            var previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }

        private void Draw(int id)
        {
            float width = area.width;
            const float shellInset = 12;
            float bottom = area.height - 12;
            float footer = bottom - 50;
            float sections = SidebarWidth();
            float details = Mathf.Clamp(width * .31f, 170, 292);
            float mainLeft = sections + shellInset;
            float detailLeft = width - details - 12;
            float mainWidth = detailLeft - mainLeft - 10;
            const float top = 45;
            float bodyHeight = footer - top - 7;
            const float columnTop = shellInset + 25;

            var shell = new Rect(shellInset, shellInset, width - shellInset, bottom - shellInset);
            Surface(frameStyle, shell);
            DrawSections(new Rect(shell.x, shell.y, sections, shell.height));
            var close = new Rect(width - 45, 2, 37, 37);
            GUI.DrawTexture(close, closeMetal);
            if (GUI.Button(new Rect(close.x + 2, close.y + 2, 32, 32),
                new GUIContent("", "Close SOE settings"), GUIStyle.none))
            {
                SceneChanging(HighLogic.LoadedScene);
                return;
            }

            DrawOptions(new Rect(mainLeft, top, mainWidth, bodyHeight), columnTop);
            DrawDetails(new Rect(detailLeft, top, details, bodyHeight), top + DescriptionTopInset);
            float contentRight = detailLeft + details - DetailInset;
            DrawFooter(new Rect(mainLeft, footer, contentRight - mainLeft, 50));
            GUI.DragWindow(new Rect(0, 0, width - 48, 53));
        }

        private float SidebarWidth()
        {
            float textWidth = label.CalcSize(new GUIContent(SidebarName)).x;
            return Mathf.Min(Mathf.Ceil(textWidth) + 98, area.width * .39f);
        }

        private void DrawSections(Rect rect)
        {
            Surface(sidebarStyle, rect);
            GUI.Label(new Rect(rect.x + 10, rect.y + 4, rect.width - 18, 26), SidebarName, label);
            var region = new ListRegion(new Rect(rect.x + 3, rect.y + 45, rect.width - 6, rect.height - 48));
            const float rowHeight = 40;
            float content = rowHeight * (3 +
                (SectionAvailable(Section.Potato) ? 1 : 0) +
                (communityAvailable ? 1 : 0) + (farAvailable ? 1 : 0) +
                (fireflyAvailable ? 1 : 0) + (parallaxAvailable ? 1 : 0) + (waterfallAvailable ? 1 : 0) +
                (planetShineAvailable ? 1 : 0) +
                (CloudPackAvailable ? 1 : 0) + (FreeIvaAvailable ? 1 : 0) + (CameraToolsAvailable ? 1 : 0));
            float width = region.Begin(ref sectionScroll, content);
            float y = 0;
            DrawSection(Section.Stock, "STOCK", width, rowHeight, ref y);
            DrawSection(Section.Physics, "PHYSICS", width, rowHeight, ref y);
            DrawSection(Section.Potato, "POTATO MODE", width, rowHeight, ref y);
            DrawSection(Section.Community, "KSPCF", width, rowHeight, ref y);
            DrawSection(Section.Far, "FAR", width, rowHeight, ref y);
            DrawSection(Section.Firefly, "FIREFLY", width, rowHeight, ref y);
            DrawSection(Section.Parallax, "PARALLAX", width, rowHeight, ref y);
            DrawSection(Section.Waterfall, "WATERFALL", width, rowHeight, ref y);
            DrawSection(Section.PlanetShine, "PLANETSHINE", width, rowHeight, ref y);
            DrawSection(Section.CloudPack, "CLOUD PACK", width, rowHeight, ref y);
            DrawSection(Section.FreeIva, "FREEIVA", width, rowHeight, ref y);
            DrawSection(Section.CameraTools, "CAMERATOOLS", width, rowHeight, ref y);
            DrawSection(Section.Bugfixes, "BUGFIXES", width, rowHeight, ref y);
            region.End(ref sectionScroll, content);
        }

        private void DrawSection(Section entry, string title, float width, float height, ref float y)
        {
            if (!SectionAvailable(entry)) return;
            if (ListButton(new Rect(0, y, width, height - 1), title, section == entry, -1,
                entry == Section.Bugfixes ? BugIcon : -1))
                SelectSection(entry);
            y += height;
        }

        private bool SectionAvailable(Section entry)
        {
            switch (entry)
            {
                case Section.Potato: return true;
                case Section.Community: return communityAvailable;
                case Section.Far: return farAvailable;
                case Section.Firefly: return fireflyAvailable;
                case Section.Parallax: return parallaxAvailable;
                case Section.Waterfall: return waterfallAvailable;
                case Section.PlanetShine: return planetShineAvailable;
                case Section.CloudPack: return CloudPackAvailable;
                case Section.FreeIva: return FreeIvaAvailable;
                case Section.CameraTools: return CameraToolsAvailable;
                default: return true;
            }
        }

        private void SelectSection(Section next)
        {
            if (!SectionAvailable(next)) return;
            section = next;
            selected = -1;
            tuning = new ModuleOption[0];
            optionScroll = detailScroll = Vector2.zero;
        }

        private void SelectOption(int index)
        {
            if (index < 0 || index >= Options.Length || Options[index].Group != section) return;
            selected = index;
            tuning = OptimizationSettings.Modules.Where(module => module.Category == Options[index].Key &&
                availableModules.Contains(module.Name)).ToArray();
            detailScroll = Vector2.zero;
        }

        private void DrawOptions(Rect rect, float columnTop)
        {
            var header = new Rect(rect.x, rect.y, rect.width, 82);
            var intro = new Rect(header.x, header.y + DescriptionTopInset, header.width,
                header.height - DescriptionTopInset);
            Well(intro);
            string sectionName, description;
            switch (section)
            {
                case Section.Potato:
                    sectionName = "Potato Mode";
#if KOE_RETOOLED
                    description = "Potato Mode is unavailable on Retooled. The regular KOE optimizations remain available.";
#else
                    description = "Applies graphics overrides and memory fixes for stock KSP 1.12.5. Save and restart.";
#endif
                    break;
                case Section.FreeIva:
                    sectionName = "FreeIVA";
                    description = "FreeIVA lets crew move between the interiors of connected parts.";
                    break;
                case Section.CameraTools:
                    sectionName = "CameraTools";
                    description = "CameraTools adds flight cameras and camera paths.";
                    break;
                case Section.CloudPack:
                    sectionName = "Cloud Pack";
                    description = "Resource and rendering optimizations for the installed cloud pack.";
                    break;
                case Section.Bugfixes:
                    sectionName = "Bugfixes";
                    description = "Visual and resource lifetime fixes for installed mods.";
                    break;
                case Section.Waterfall:
                    sectionName = "Waterfall";
                    description = "Waterfall renders engine exhaust plumes.";
                    break;
                case Section.PlanetShine:
                    sectionName = "PlanetShine";
                    description = "PlanetShine illuminates spacecraft with light reflected by nearby planets and moons.";
                    break;
                case Section.Parallax:
                    sectionName = "Parallax Continued";
                    description = "Parallax adds detailed terrain, surface scatter and distant planet rendering.";
                    break;
                case Section.Firefly:
                    sectionName = "Firefly";
                    description = "Firefly renders plasma and atmospheric entry effects around spacecraft.";
                    break;
                case Section.Far:
                    sectionName = "Ferram Aerospace Research";
                    description = "Optimizations for FAR aerodynamics, vessel geometry, physics integration and texture memory.";
                    break;
                case Section.Physics:
                    sectionName = "Physics optimizations";
                    description = "Control stock flight and aerodynamic optimizations, multicore work and the native heat projection kernel.";
                    break;
                case Section.Community:
                    sectionName = "KSP Community Fixes";
                    description = "Community patches for KSP bugs and performance issues, plus small quality-of-life improvements.";
                    break;
                default:
                    sectionName = "Stock mechanics";
                    description = "Optimizations for the base game's physics, rendering, loading and other stock systems.";
                    break;
            }
            DrawHeadingPlate(new Rect(header.x - 1, columnTop - 3, header.width - 4, 33), sectionName);
            GUI.Label(new Rect(intro.x + 11, intro.y + 8, intro.width - 22, intro.height - 14), description, paragraph);

            float listTop = rect.y + 91;
            if (section == Section.Potato)
            {
#if KOE_RETOOLED
                var unavailable = new Rect(rect.x, listTop, rect.width, rect.yMax - listTop);
                DrawListFrame(unavailable, "Off");
                GUI.Label(new Rect(unavailable.x + 11, unavailable.y + 34, unavailable.width - 22, 90),
                    "The Potato player requires the original KSP 1.12.5 runtime. Retooled runs with Potato Mode Off.", paragraph);
#else
                DrawPotatoProfiles(new Rect(rect.x, listTop, rect.width, rect.yMax - listTop));
#endif
                return;
            }
            if ((section == Section.Stock || section == Section.Physics) && availableModules.Count != 0)
            {
                DrawPresetBar(new Rect(rect.x, listTop, rect.width, 26));
                listTop += 33;
            }
            var list = new Rect(rect.x, listTop, rect.width, rect.yMax - listTop);
            DrawListFrame(list, "Options");
            var region = new ListRegion(new Rect(list.x + 6, list.y + 29, list.width - 12, list.height - 35));
            const float optionHeight = 51;
            float content = 0;
            foreach (var option in Options)
                if (option.Group == section) content += optionHeight;
            float width = region.Begin(ref optionScroll, content);
            float y = 0;
            for (int i = 0; i < Options.Length; ++i)
            {
                if (Options[i].Group != section) continue;
                if (ListButton(new Rect(0, y, width, 46), Options[i].Name, selected == i, i))
                    SelectOption(i);
                y += optionHeight;
            }
            region.End(ref optionScroll, content);
        }

        private void DrawPresetBar(Rect bounds)
        {
            float width = bounds.width / OptimizationSettings.Presets.Length;
            for (int i = 0; i < OptimizationSettings.Presets.Length; ++i)
            {
                var preset = OptimizationSettings.Presets[i];
                var rect = new Rect(bounds.x + i * width, bounds.y, width - 2, bounds.height);
                Metal(rect);
                GUI.Label(rect, preset.ToString(), preset == profile.Preset ? selectedLabel : caption);
                if (GUI.Button(rect, new GUIContent("", "CPU modules only. Memory and bugfix settings are kept."), GUIStyle.none) &&
                    preset != profile.Preset)
                {
                    profile.SelectPreset(preset, availableModules);
                    dirty = true;
                    status = "";
                }
            }
        }

#if !KOE_RETOOLED
        private bool potatoAvailable;

        private static bool CheckPotatoAvailability()
        {
            if (Application.platform != RuntimePlatform.WindowsPlayer || IntPtr.Size != 8 ||
                SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Direct3D11) return false;
            string original = Environment.GetEnvironmentVariable("KOE_PLAYER_ORIGINAL_ROOT");
            if (string.IsNullOrEmpty(original)) original = KSPUtil.ApplicationRootPath;
            string data = Path.Combine(original, "GameData");
            try
            {
                var allowed = new[] { "Squad", "000_Harmony", "KerbalOverEngineering" };
                return File.Exists(Path.Combine(data, "000_Harmony", "0Harmony.dll")) &&
                    Directory.EnumerateDirectories(data).All(path =>
                    allowed.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)) &&
                    !Directory.EnumerateFiles(data, "*.cfg").Any() &&
                    Directory.EnumerateFiles(data, "*.dll").All(path =>
                        Path.GetFileName(path).StartsWith("ModuleManager.", StringComparison.OrdinalIgnoreCase));
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        private void DrawPotatoProfiles(Rect rect)
        {
            if (!potatoAvailable)
            {
                DrawListFrame(rect, "Off");
                GUI.Label(new Rect(rect.x + 11, rect.y + 34, rect.width - 22, 90),
                    Application.platform != RuntimePlatform.WindowsPlayer
                        ? "Potato Mode requires the Windows x64 launcher and Direct3D 11. Portable KOE optimizations remain available."
                        : "Potato Mode requires Windows x64 with Direct3D 11, stock KSP and HarmonyKSP without additional GameData mods or expansions.", paragraph);
                return;
            }
            DrawListFrame(rect, "Memory targets (VRAM / RAM)");
            var region = new ListRegion(new Rect(rect.x + 6, rect.y + 29, rect.width - 12, rect.height - 35));
            const float row = 46;
            float width = region.Begin(ref optionScroll, 4 * row);
            DrawPotatoProfile(0, width, row, PotatoProfile.Off, "Off");
            DrawPotatoProfile(1, width, row, PotatoProfile.V512R2048, "RARE POTATO  512 MiB / 2048 MiB");
            DrawPotatoProfile(2, width, row, PotatoProfile.V256R1024, "EPIC POTATO  256 MiB / 1536 MiB");
            DrawPotatoProfile(3, width, row, PotatoProfile.V128R1024, "LEGENDARY POTATO  128 MiB / 1024 MiB");
            region.End(ref optionScroll, 4 * row);
        }

        private void DrawPotatoProfile(int index, float width, float height, PotatoProfile target, string title)
        {
            bool canSwitch = HighLogic.LoadedScene == GameScenes.SPACECENTER;
            bool wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && canSwitch;
            bool clicked = ListButton(new Rect(0, index * height, width, height - 4),
                title, profile.Potato == target, -1);
            GUI.enabled = wasEnabled;
            if (canSwitch && clicked && profile.Potato != target)
            {
                profile.Potato = target;
                dirty = true;
                status = "";
            }
        }
#endif

        private void RefreshAvailableModules()
        {
            availableModules.Clear();
#if KOE_RETOOLED
            const string filename = "retooled-modules.tsv";
#else
            const string filename = "modules.tsv";
#endif
            string path = Path.Combine(StartupOptions.DataDirectory, filename);
            try
            {
                if (!File.Exists(path)) return;
                foreach (string row in File.ReadLines(path))
                {
                    int separator = row.IndexOf('\t');
                    if (separator <= 0 || row[0] == '#') continue;
                    string module = row.Substring(0, separator);
                    if (OptimizationSettings.IsTunable(module)) availableModules.Add(module);
                }
            }
            catch (IOException error) { Debug.LogWarning("[KOE Settings] " + error.Message); }
            catch (UnauthorizedAccessException error) { Debug.LogWarning("[KOE Settings] " + error.Message); }
        }

        private struct ListRegion
        {
            private readonly Rect viewport, rail;

            internal ListRegion(Rect bounds)
            {
                float contentWidth = bounds.width - ScrollWidth - 1;
                viewport = new Rect(bounds.x, bounds.y, contentWidth, bounds.height);
                rail = new Rect(bounds.x + contentWidth + 1, bounds.y, ScrollWidth, bounds.height);
            }

            internal float Begin(ref Vector2 scroll, float content)
            {
                scroll = GUI.BeginScrollView(viewport, scroll,
                    new Rect(0, 0, viewport.width, Math.Max(content, viewport.height)),
                    false, false, GUIStyle.none, GUIStyle.none);
                return viewport.width;
            }

            internal void End(ref Vector2 scroll, float content)
            {
                GUI.EndScrollView();
                scroll.y = GUI.VerticalScrollbar(rail, scroll.y, viewport.height, 0, Math.Max(content, viewport.height));
            }
        }

        private void DrawHeadingPlate(Rect bounds, string title)
        {
            var text = new GUIContent(title);
            bounds.width = Math.Min(bounds.width, heading.CalcSize(text).x + 42);
            Surface(headingPlateStyle, bounds);
            GUI.Label(new Rect(bounds.x + 10, bounds.y + 1, bounds.width - 30, bounds.height - 9), text, heading);
        }

        private void DrawDetails(Rect rect, float artworkTop)
        {
            float artHeight = Mathf.Clamp(rect.height * .37f, 72, 166);
            float artBottom = rect.y + DetailInset + artHeight;
            var art = new Rect(rect.x + DetailInset, artworkTop, rect.width - 2 * DetailInset, artBottom - artworkTop);
            Well(art);
            const float titleHeight = 24;
            const float captionHeight = 38;
            float pictureTop = art.y + titleHeight;
            float captionTop = art.yMax - captionHeight;
            GUI.Label(new Rect(art.x, art.y + 1, art.width, titleHeight),
                "Instruction (very important)", artworkCaption);
            var picture = new Rect(art.x + 6, pictureTop, art.width - 12, captionTop - pictureTop);
            GUI.DrawTexture(picture, artwork, ScaleMode.ScaleToFit);
            GUI.Label(new Rect(art.x, captionTop, art.width, captionHeight),
                "enable -> fast KSP\ndisable -> slow KSP", artworkCaption);

            float top = art.yMax + 10;
            var viewport = new Rect(art.x, top + 29, art.width, rect.yMax - top - 37);
            Well(new Rect(art.x, top + 18, art.width, rect.yMax - top - 18));
            if (section == Section.Potato)
            {
                GUI.Label(new Rect(viewport.x + 8, top + 24, viewport.width - 16, 26), "Memory budget", heading);
                GUI.Label(new Rect(viewport.x + 8, top + 55, viewport.width - 16, viewport.height - 30),
                    "The first profile streams stock terrain maps, limits part texture detail and releases "
                    + "audio and font backing during startup. Its memory targets are under test.", paragraph);
                return;
            }
            if (selected < 0)
            {
                GUI.Label(new Rect(viewport.x + 8, top + 24, viewport.width - 16, 26), "Option details", heading);
                GUI.Label(new Rect(viewport.x + 8, top + 55, viewport.width - 16, 65),
                    "Select an option to see what it changes.", paragraph);
                return;
            }

            var entry = Options[selected];
            DrawHeadingPlate(new Rect(viewport.x - 1, top - 6, viewport.width - 4, 33), entry.Name);
            const float controlTop = 5;
            const float controlHeight = 30;
            const float textTop = controlTop + controlHeight + 6;
            const float textInset = 8;
            bool supported = IsSupported(entry);
            bool integrated = IsIntegrated(entry);
            string unavailable = UnsupportedReason(entry);
            string detail = entry.Detail;
            if (integrated) detail = "Retooled's texture loader already provides compressed FAR textures with no retained readable copy. The built-in route is active.";
            if (!supported) detail += " " + unavailable;
            var description = new GUIContent(detail);
            float width = viewport.width;
            float textHeight = paragraph.CalcHeight(description, width - 2 * textInset);
            bool showTuning = supported && profile.Preset == OptimizationPreset.Custom && tuning.Length != 0;
            bool launcher = false;
#if !KOE_RETOOLED
            launcher = draft.ContainsKey(OptimizationSettings.LinuxPng) &&
                (entry.Key == "loading" || entry.Key == "rendering");
#endif
            float tuningHeight = showTuning ? (1 + tuning.Length) * 25 : 0;
            if (launcher) tuningHeight += 25;
            bool overflow = textTop + textHeight + textInset + tuningHeight > viewport.height;
            if (overflow)
            {
                width -= ScrollWidth;
                textHeight = paragraph.CalcHeight(description, width - 2 * textInset);
            }
            detailScroll = GUI.BeginScrollView(viewport, detailScroll,
                new Rect(0, 0, width, textTop + textHeight + textInset + tuningHeight), false, overflow);
            bool guiEnabled = GUI.enabled;
            bool canToggle = supported && !integrated;
            GUI.enabled = guiEnabled && canToggle;
            bool value = GUI.Toggle(new Rect(7, controlTop, width - 14, controlHeight),
                integrated || (canToggle && draft[entry.Key]), new GUIContent(integrated ? "Integrated in Retooled" : canToggle ? "Enabled" : "Unavailable",
                    integrated ? detail : supported ? "Toggle " + entry.Name : unavailable));
            GUI.enabled = guiEnabled;
            if (canToggle && value != draft[entry.Key])
                SetOption(entry.Key, value);
            GUI.Label(new Rect(textInset, textTop, width - 2 * textInset, textHeight), description, paragraph);
            float rowTop = textTop + textHeight + textInset;
#if !KOE_RETOOLED
            if (launcher)
            {
                bool png = entry.Key == "loading";
                string key = png ? OptimizationSettings.LinuxPng : OptimizationSettings.LinuxZink;
                GUI.enabled = guiEnabled && canToggle && (!png || draft[entry.Key]);
                bool on = GUI.Toggle(new Rect(textInset, rowTop, width - 2 * textInset, 25),
                    draft[key], png ? "PNG cache (Linux launcher)" : "Zink (Linux launcher)");
                GUI.enabled = guiEnabled;
                if (on != draft[key]) SetOption(key, on);
                rowTop += 25;
            }
#endif
            if (showTuning)
                DrawFineTune(entry, textInset, rowTop, width - 2 * textInset);
            GUI.EndScrollView();
        }

        private void DrawFineTune(Option entry, float left, float top, float width)
        {
            GUI.Label(new Rect(left, top, width, 25), "Fine-tune", caption);
            bool prior = GUI.enabled;
            GUI.enabled = prior && draft[entry.Key];
            foreach (var module in tuning)
            {
                top += 25;
                bool state = draft[module.Key];
                bool value = GUI.Toggle(new Rect(left, top, width, 25), state, module.Label);
                if (value == state) continue;
                profile.SetCustom(module, value);
                dirty = true;
                status = "";
            }
            GUI.enabled = prior;
        }

        private void SetOption(string key, bool value)
        {
            draft[key] = value;
            if (key == StartupOptions.FireflyEffects)
                foreach (var legacy in StartupOptions.Keys)
                    if (legacy.StartsWith("Firefly.", StringComparison.Ordinal)) draft[legacy] = false;
            dirty = true;
            status = "";
        }

        private bool IsSupported(Option option)
        {
            if (option.Key == StartupOptions.MultiCorePhysics || option.Key == StartupOptions.SimdHeatProjection)
                return UnsupportedReason(option) == null;
#if KOE_RETOOLED
            if (option.Group == Section.Stock || option.Group == Section.Physics) return stockOptions.Contains(option.Key);
#endif
            if (option.Group == Section.Bugfixes || option.Group == Section.CloudPack ||
                option.Group == Section.FreeIva || option.Group == Section.CameraTools)
                return UnsupportedReason(option) == null;
            if (option.Group == Section.Waterfall) return waterfallPortAvailable;
            if (option.Group == Section.PlanetShine) return planetShineSupported;
            if (option.Group == Section.Firefly) return fireflyPortAvailable;
            if (option.Group == Section.Parallax) return parallaxMemorySupported;
            if (option.Group != Section.Far) return true;
            if (option.Key == StartupOptions.FarAcceleration)
                return farAvailable && (FarMeshTransform.UnavailableReason == null || FarStressCheck.UnavailableReason == null ||
                    FarCrossFlow.UnavailableReason == null || FarVoxelPublication.UnavailableReason == null ||
                    FarDebugVoxel.UnavailableReason == null || FarVoxelEdges.UnavailableReason == null);
            if (option.Key == "far-integration") return farIntegrationSupported;
            if (option.Key == "far-geometry")
#if KOE_RETOOLED_STABLE_FAR
                return farVoxelPoolSupported;
#else
                return farPhysicsSupported || farVoxelPoolSupported;
#endif
            return option.Key == "far-textures" ? farTexturesSupported : farPhysicsSupported;
        }

        private bool IsIntegrated(Option option)
        {
#if KOE_RETOOLED_STABLE_FAR
            return option.Key == "far-textures" && farTexturesSupported;
#else
            return false;
#endif
        }

#if KOE_RETOOLED
        private void RefreshRetooledStockOptions()
        {
            stockOptions.Clear();
            if (StartupOptions.AssemblyInstalled("KOE.Retooled.StockLifecycle"))
                stockOptions.Add("save-load");
            if (StartupOptions.AssemblyInstalled("KOE.Retooled.Portraits"))
                stockOptions.Add("portraits");
            if (StartupOptions.AssemblyInstalled("KOE.Retooled.StockResidency"))
                stockOptions.Add("loading");
#if KOE_RETOOLED_STABLE_FAR
            heatProjectionReason = Koe.Retooled.RetooledHeatProjection.UnavailableReason;
            hasNativeHeatProjection = StartupOptions.RetooledPayload("KoeRetooledHeatProjection.dll.bin");
            if (RealPriorityFuel.UnavailableReason == null || heatProjectionReason == null ||
                (!StartupOptions.FarInstalled && Koe.Retooled.RetooledDragCubeIntegration.UnavailableReason == null))
                stockOptions.Add(StartupOptions.PhysicsAcceleration);
            var modules = AppDomain.CurrentDomain.GetAssemblies()
                .FirstOrDefault(assembly => assembly.GetName().Name == "KOE.Retooled")
                ?.GetType("Koe.Retooled.RetooledStockModules", false);
            var supportsCategory = modules?.GetMethod("SupportsCategory",
                BindingFlags.Public | BindingFlags.Static);
            if (supportsCategory != null)
            {
                foreach (string category in new[] { "physics", "parts", "rendering", "loading", "terrain" })
                    if (true.Equals(supportsCategory.Invoke(null, new object[] { category })))
                        stockOptions.Add(category);
                return;
            }
#endif
            string manifest = Path.Combine(StartupOptions.DataDirectory, "retooled-modules.tsv");
            if (!File.Exists(manifest)) return;
            foreach (string row in File.ReadLines(manifest))
            {
                int separator = row.IndexOf('\t');
                if (separator > 0 && row[0] != '#')
                    stockOptions.Add(Koe.Retooled.RetooledOptions.StockCategory(row.Substring(0, separator)));
            }
        }
#endif

        private string UnsupportedReason(Option option)
        {
            if (option.Key == StartupOptions.MultiCorePhysics || option.Key == StartupOptions.SimdHeatProjection)
                return HeatProjectionUnavailable(option.Key);
#if KOE_RETOOLED_STABLE_FAR
            string adapterReason;
            if (adapterReasons.TryGetValue(option.Key, out adapterReason)) return adapterReason;
#endif
            if (option.Key == StartupOptions.FarAcceleration) return "Requires compatible, reviewed FAR methods.";
#if KOE_RETOOLED
#if KOE_RETOOLED_STABLE_FAR
            if (option.Key == StartupOptions.PhysicsAcceleration)
                return RealPriorityFuel.UnavailableReason == null || Koe.Retooled.RetooledHeatProjection.UnavailableReason == null ||
                    (!StartupOptions.FarInstalled && Koe.Retooled.RetooledDragCubeIntegration.UnavailableReason == null)
                    ? null : "Requires the reviewed Retooled physics methods.";
            if (option.Key == "far-integration") return Koe.Retooled.RetooledDragCubeIntegration.UnavailableReason;
            if (option.Key == "far-textures") return Koe.Retooled.RetooledFarTextureRoute.UnavailableReason;
#else
            if (option.Key == StartupOptions.PhysicsAcceleration) return "Requires the reviewed stock KSP 1.12.5 physics runtime.";
#endif
            switch (option.Group)
            {
                case Section.CloudPack:
                    return StartupOptions.AssemblyInstalled("KOE.Retooled.Cloud")
                        ? null : "Requires the Retooled cloud adapter.";
                case Section.Bugfixes:
                    string assembly = option.Key == StartupOptions.DeferredSsrCleanup
                        ? "KOE.Retooled.Cloud" : "KOE.Retooled.CloudVisual";
                    return StartupOptions.AssemblyInstalled(assembly) ? null : "Requires the corresponding Retooled adapter.";
                case Section.FreeIva:
                case Section.CameraTools:
                    return StartupOptions.AssemblyInstalled("KOE.Retooled.Companions")
                        ? null : "Requires the Retooled companion mod adapter.";
                default:
                    return "Requires the corresponding Retooled adapter.";
            }
#else
            if (option.Group == Section.FreeIva)
                return OptionalInteriorPatches.FreeIvaSupported(option.Key) ? null : "The FreeIVA method for this option has changed.";
            if (option.Group == Section.CameraTools)
                return CameraToolsToolbar.Supported ? null : "The CameraTools toolbar callbacks have changed.";
            if (option.Key == StartupOptions.EveMappedDds) return CloudDdsUpload.UnavailableReason;
            if (option.Key == StartupOptions.EveRenderTextureBacking) return CloudRenderTextureBacking.UnavailableReason;
#if !SOE_CLOUD_RELEASE
            if (option.Key == StartupOptions.EveParticleCommandBuffers || option.Key == StartupOptions.EveParticleFieldCleanup)
                return CloudParticleResources.UnavailableReason;
            if (option.Key == StartupOptions.ScattererRendererValidity) return ScattererRendererValidity.UnavailableReason;
            if (option.Key == StartupOptions.ScattererShadowLifetime) return ScattererShadowLifetime.UnavailableReason;
            if (option.Key == StartupOptions.ScattererScreenCopyReuse) return ScattererScreenCopy.UnavailableReason;
            if (option.Key == StartupOptions.EveIntersectionSort) return CloudIntersectionSort.UnavailableReason;
            if (option.Key == StartupOptions.EveOverlapMemo) return CloudOverlapMemo.UnavailableReason;
            if (option.Key == StartupOptions.EveTextureLookup) return CloudTextureLookup.UnavailableReason;
            if (option.Key == StartupOptions.EveRenderLayerOrder) return CloudLayerOrderMemo.UnavailableReason;
            if (option.Key == StartupOptions.EveMaterialMatrices) return CloudLayerOrderMemo.MatrixUnavailableReason;
            if (option.Key == StartupOptions.EveAxisRotation) return CloudAxisRotation.UnavailableReason;
#endif
            if (option.Key == StartupOptions.ScattererMotionMatrices) return ScattererMotionMatrices.UnavailableReason;
            if (option.Key == StartupOptions.EveCurveBake) return CloudCurveBake.UnavailableReason;
            if (option.Key == StartupOptions.EveAlphaNames) return CloudAlphaNames.UnavailableReason;
            if (option.Key == StartupOptions.EveTargetLifetime) return CloudTargetLifetime.UnavailableReason;
            if (option.Key == StartupOptions.DeferredSsrCleanup) return DeferredSsrFix.UnavailableReason;
            if (option.Group == Section.Bugfixes) return VisualBugfixes.UnavailableReason(option.Key);
            if (option.Group == Section.Waterfall) return "Could not bind the Waterfall exhaust hooks. See KSP.log.";
            if (option.Group == Section.PlanetShine) return "Could not bind the reflected lights in this PlanetShine installation.";
            if (option.Group == Section.Firefly) return "Requires the SOE Firefly integration.";
            if (option.Group == Section.Parallax) return ParallaxStartup.UnavailableReason;
            if (option.Key == "far-textures") return "Requires the SOE texture bridge and a compatible KSPCF loader.";
            if (option.Key == "far-integration") return "Requires the SOE drag cube integration.";
            return "Could not bind the FAR aerodynamic calculation. See KSP.log.";
#endif
        }

        private string HeatProjectionUnavailable(string key)
        {
            bool native = key == StartupOptions.SimdHeatProjection;
            if (!native && Environment.ProcessorCount < 3) return "Requires at least three logical processors.";
            if (native && (Environment.OSVersion.Platform != PlatformID.Win32NT || IntPtr.Size != 8))
                return "Requires a supported Windows x64 runtime.";
#if KOE_RETOOLED_STABLE_FAR
            if (native && !hasNativeHeatProjection)
                return "The Retooled native projection kernel is unavailable.";
            return heatProjectionReason;
#elif KOE_RETOOLED
            return "Requires the Retooled 1.13.0 stable adapter.";
#else
            if (Versioning.version_major != 1 || Versioning.version_minor != 12 || Versioning.Revision != 5)
                return "Requires KSP 1.12.5.";
            return native ? MultiCorePhysics.SimdUnavailableReason : MultiCorePhysics.UnavailableReason;
#endif
        }

#if KOE_RETOOLED_STABLE_FAR
        private static Type AdapterType(string assemblyName, string typeName)
        {
            var assembly = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(
                candidate => candidate.GetName().Name == assemblyName);
            return assembly?.GetType("Soe.Menu." + typeName, false);
        }

        private static bool AdapterBoolean(string assemblyName, string typeName, string propertyName)
        {
            var property = AdapterType(assemblyName, typeName)?.GetProperty(propertyName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            try { return property != null && true.Equals(property.GetValue(null, null)); }
            catch (TargetInvocationException error)
            {
                Debug.LogWarning("[KOE Retooled] " + typeName + ": " + error.GetBaseException().Message);
                return false;
            }
        }

        private static string AdapterReason(string assemblyName, string typeName, string key = null)
        {
            var type = AdapterType(assemblyName, typeName);
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
            try
            {
                if (key != null)
                {
                    var method = type?.GetMethod("UnavailableReason", flags);
                    return method == null ? "The corresponding Retooled adapter is unavailable." :
                        (string)method.Invoke(null, new object[] { key });
                }
                var property = type?.GetProperty("UnavailableReason", flags);
                return property == null ? "The corresponding Retooled adapter is unavailable." :
                    (string)property.GetValue(null, null);
            }
            catch (TargetInvocationException error) { return error.GetBaseException().Message; }
        }

        private void RefreshRetooledAdapterReasons()
        {
            const string cloud = "KOE.Retooled.Cloud";
            const string visual = "KOE.Retooled.CloudVisual";
            const string companion = "KOE.Retooled.Companions";
            adapterReasons.Clear();
            adapterReasons[StartupOptions.EveMappedDds] = AdapterReason(cloud, "CloudDdsUpload");
            adapterReasons[StartupOptions.EveRenderTextureBacking] = AdapterReason(cloud, "CloudRenderTextureBacking");
            adapterReasons[StartupOptions.EveCurveBake] = AdapterReason(cloud, "CloudCurveBake");
            adapterReasons[StartupOptions.EveAlphaNames] = AdapterReason(cloud, "CloudAlphaNames");
            adapterReasons[StartupOptions.EveTargetLifetime] = AdapterReason(cloud, "CloudTargetLifetime");
            if (!StartupOptions.AssemblyInstalled("EVEManager"))
                foreach (string key in new[] { StartupOptions.EveMappedDds, StartupOptions.EveRenderTextureBacking,
                    StartupOptions.EveCurveBake, StartupOptions.EveAlphaNames, StartupOptions.EveTargetLifetime })
                    adapterReasons[key] = "Requires Environmental Visual Enhancements.";
            adapterReasons[StartupOptions.ScattererMotionMatrices] = AdapterReason(cloud, "ScattererMotionMatrices");
            adapterReasons[StartupOptions.DeferredSsrCleanup] = AdapterReason(cloud, "DeferredSsrFix");
            adapterReasons[StartupOptions.WetTrees] = AdapterReason(visual, "VisualBugfixes", StartupOptions.WetTrees);
            adapterReasons[StartupOptions.HorizonSeam] = AdapterReason(visual, "VisualBugfixes", StartupOptions.HorizonSeam);
            var interior = AdapterType(companion, "OptionalInteriorPatches")?.GetMethod("FreeIvaSupported",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            foreach (string key in new[] { StartupOptions.FreeIvaRenderers, StartupOptions.FreeIvaHatches })
            {
                try
                {
                    adapterReasons[key] = interior != null && true.Equals(interior.Invoke(null, new object[] { key }))
                        ? null : "Requires the reviewed FreeIVA method.";
                }
                catch (TargetInvocationException error) { adapterReasons[key] = error.GetBaseException().Message; }
            }
            adapterReasons[StartupOptions.CameraToolbar] = AdapterBoolean(companion, "CameraToolsToolbar", "Supported")
                ? null : "Requires compatible CameraTools toolbar callbacks.";
        }
#endif

        private void DrawFooter(Rect rect)
        {
            bool restart = false;
            bool canSave = true;
#if !KOE_RETOOLED
            bool pendingPotato = profile.Potato != StartupOptions.ConfiguredPotatoProfile;
            bool atSpaceCenter = HighLogic.LoadedScene == GameScenes.SPACECENTER;
            canSave = !pendingPotato || atSpaceCenter;
            restart = atSpaceCenter && (pendingPotato || (section == Section.Potato &&
                (profile.Potato != PotatoProfile.Off ||
                    !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KOE_PLAYER_ORIGINAL_ROOT")))));
#endif
            float saveWidth = restart ? 148 : 98;
            var saveButton = new Rect(rect.xMax - saveWidth, rect.y + 8, saveWidth, 33);
            float noticeWidth = saveButton.x - rect.x - 22;
            GUI.Label(new Rect(rect.x + 11, rect.y + (status.Length == 0 ? 13 : 2), noticeWidth, 23),
                canSave ? "Save changes, then restart KSP to apply them." : "Return to Space Center to switch Potato Mode.", caption);
            if (status.Length != 0)
                GUI.Label(new Rect(rect.x + 11, rect.y + 23, noticeWidth, 22), status, caption);
            bool wasEnabled = GUI.enabled;
            GUI.enabled = wasEnabled && canSave && (dirty || restart);
            if (GUI.Button(saveButton, restart ? "Save & Restart" : "Save", action))
            {
                Save(restart);
#if !KOE_RETOOLED
                if (restart && !dirty) RestartWithPotatoLauncher();
#endif
            }
            GUI.enabled = wasEnabled;
        }

#if !KOE_RETOOLED
        private void RestartWithPotatoLauncher()
        {
            try
            {
                string original = Environment.GetEnvironmentVariable("KOE_PLAYER_ORIGINAL_ROOT");
                if (string.IsNullOrEmpty(original)) original = KSPUtil.ApplicationRootPath;
                string launcher = Path.Combine(original,
                    "GameData", "KerbalOverEngineering", "KoePotatoLaunch.exe");
                using (var current = System.Diagnostics.Process.GetCurrentProcess())
                {
                    string arguments = "\"" + Path.GetFullPath(original).TrimEnd(Path.DirectorySeparatorChar) +
                        "\" " + profile.Potato + " \"" + StartupOptions.OptionsPath + "\" " + current.Id;
                    var start = new System.Diagnostics.ProcessStartInfo(launcher, arguments)
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    using (var process = System.Diagnostics.Process.Start(start))
                        if (process == null) throw new InvalidOperationException("The Potato launcher did not start.");
                }
                Application.Quit();
            }
            catch (Exception error)
            {
                status = "Could not restart KSP.";
                Debug.LogError("[KOE Potato Mode] " + error.GetBaseException().Message);
                profile.Potato = StartupOptions.ConfiguredPotatoProfile;
                try { StartupOptions.Save(profile); }
                catch (Exception restoreError)
                {
                    dirty = true;
                    Debug.LogError("[KOE Potato Mode] " + restoreError.GetBaseException().Message);
                }
            }
        }
#endif

        private void Save(bool restart = false)
        {
            try
            {
#if !KOE_RETOOLED
                if (restart) StartupOptions.SaveForLauncher(profile);
                else StartupOptions.Save(profile);
#else
                StartupOptions.Save(profile);
#endif
                dirty = false;
                status = "Saved.";
            }
            catch (Exception error)
            {
                status = "Could not save settings.";
                Debug.LogError("[SOE Settings] " + error);
            }
        }

        private bool ListButton(Rect rect, string text, bool active, int optionIndex, int glyphIndex = -1)
        {
            Metal(rect);
            bool hovered = rect.Contains(Event.current.mousePosition);
            GUI.DrawTexture(new Rect(rect.x, rect.y, 9, rect.height),
                active ? (hovered ? hoverGrip : selectionGrip) : inactiveGrip);
            float textLeft = rect.x + 16;
            if (optionIndex >= 0)
            {
                var tile = new Rect(rect.x + 14, rect.y + 5, 36, 36);
                var option = Options[optionIndex];
                GUI.DrawTexture(tile, IsIntegrated(option) || (IsSupported(option) && draft[option.Key]) ? greenTile : grayTile);
                DrawGlyph(new Rect(tile.x + 3, tile.y + 3, 28, 28), option.Icon);
                textLeft = tile.xMax + 8;
            }
            else if (glyphIndex >= 0)
            {
                DrawGlyph(new Rect(rect.x + 15, rect.y + (rect.height - 22) / 2, 22, 22), glyphIndex);
                textLeft = rect.x + 43;
            }
            GUI.Label(new Rect(textLeft, rect.y, rect.xMax - textLeft - 7, rect.height), text, active ? selectedLabel : label);
            return GUI.Button(rect, GUIContent.none, GUIStyle.none);
        }

        private void DrawGlyph(Rect bounds, int index)
        {
            float tileWidth = 1f / AtlasColumns;
            float tileHeight = (optionIcons.width / (float)AtlasColumns) / optionIcons.height;
            GUI.DrawTextureWithTexCoords(bounds, optionIcons,
                new Rect(index % AtlasColumns * tileWidth,
                    1 - (index / AtlasColumns + 1) * tileHeight, tileWidth, tileHeight));
        }

        private void Metal(Rect rect)
        {
            Surface(metalStyle, rect);
        }

        private void DrawListFrame(Rect rect, string name)
        {
            Well(rect);
            Metal(new Rect(rect.x + 1, rect.y + 1, rect.width - 2, 25));
            GUI.Label(new Rect(rect.x + 9, rect.y + 2, rect.width - 18, 23), name, caption);
        }

        private void Well(Rect rect)
        {
            Surface(wellStyle, rect);
        }

        private static void Surface(GUIStyle style, Rect rect)
        {
            if (Event.current.type == EventType.Repaint)
                style.Draw(rect, GUIContent.none, false, false, false, false);
        }
    }
}
