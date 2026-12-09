using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
        private const string Risk = "This can cause uneven frame rates, freezes, or game crashes. If it makes the game less stable, turn it off and restart KSP.";
        private const float ScrollWidth = 10;
        private static readonly Color Border = new Color32(55, 69, 83, 255);
        private static readonly Color Background = new Color32(19, 26, 34, 255);
        private static readonly Color Sidebar = new Color32(24, 33, 43, 255);
        private static readonly Color Text = new Color32(237, 242, 246, 255);
        private static readonly Color Muted = new Color32(167, 183, 198, 255);
        private static readonly Color Accent = new Color32(130, 223, 190, 255);
        private static readonly Color SwitchOn = new Color32(30, 146, 238, 255);
        private static readonly Color SwitchOff = new Color32(199, 200, 200, 255);
        private static readonly Color Warning = new Color32(255, 203, 128, 255);

        private enum Section { Stock, Experimental, Community, Far, Firefly, Parallax, Waterfall, CloudPack, Bugfixes, FreeIva, CameraTools, PlanetShine }
        private static readonly KeyValuePair<Section, string>[] Categories = {
            Category(Section.Stock, "Base game"), Category(Section.Experimental, "Experimental"),
            Category(Section.Community, "KSP Community Fixes"), Category(Section.Far, "FAR"),
            Category(Section.Firefly, "Firefly"), Category(Section.Parallax, "Parallax"),
            Category(Section.Waterfall, "Waterfall"), Category(Section.PlanetShine, "PlanetShine"),
            Category(Section.CloudPack, "Clouds"), Category(Section.FreeIva, "FreeIVA"),
            Category(Section.CameraTools, "CameraTools"), Category(Section.Bugfixes, "Mod fixes")
        };

        private static readonly Option[] Options = {
            new Option(Section.Experimental, StartupOptions.MultiCorePhysics, "Multi-core physics",
                "Shares heat shielding calculations across CPU cores on large vessels. Requires Flight calculations."),
            new Option(Section.Stock, "physics", "Flight calculations",
                "Reduces repeated work when KSP calculates drag, lift, and heat during flight."),
            new Option(Section.Stock, "parts", "Parts and fuel",
                "Speeds up looking up vessel parts, calculating their mass, and moving fuel between them."),
            new Option(Section.Stock, "rendering", "Lights and effects",
                "Reduces repeated work when drawing lights, shadows, and particles."),
            new Option(Section.Stock, "loading", "Loading and memory",
                "Speeds up loading game assets and frees unused memory when switching scenes."),
            new Option(Section.Stock, "terrain", "Terrain and maps",
                "Reuses map data and reduces work when generating and drawing terrain."),
            new Option(Section.Stock, "portraits", "Smoother crew portraits",
                "Makes the live crew portraits appear sooner and update more smoothly."),
            new Option(Section.Community, "community-loading", "Faster expansion loading",
                "Prepares expansion files early so KSP Community Fixes can load them faster."),
            new Option(Section.Community, "community-textures", "Graphics memory",
                "Reduces dedicated GPU memory for reviewed textures loaded by KSPCF. Supported on Windows x64 with Direct3D 11."),
            new Option(Section.Far, "far-aerodynamics", "FAR flight calculations",
                "Reduces the work FAR does to calculate aerodynamic forces."),
            new Option(Section.Far, "far-geometry", "Vessel shape calculations",
                "Uses less memory to model vessel shapes. Compatible FAR builds can also calculate them faster."),
            new Option(Section.Far, "far-integration", "Part drag calculations",
                "Updates KSP’s part drag data faster when FAR is installed."),
            new Option(Section.Far, "far-textures", "Graphics memory",
                "Reduces dedicated GPU memory on supported FAR and KSPCF installations."),
            new Option(Section.Stock, "save-load", "Loading saves",
                "Uses less temporary memory when reading a saved game."),
            new Option(Section.Firefly, StartupOptions.FireflyEffects, "Atmospheric and reentry effects",
                "Releases resources when Firefly windows close. With Direct3D 11 and Lights and effects enabled, " +
                "also skips redundant draws in Firefly's depth camera."),
            new Option(Section.Parallax, StartupOptions.ParallaxMemory, "Terrain graphics memory",
                "Frees unused textures and surface objects while keeping close-up terrain detail."),
            new Option(Section.Waterfall, StartupOptions.WaterfallEffects, "Engine exhaust effects",
                "Reduces work when drawing engine plumes and frees their materials when leaving flight."),
            new Option(Section.PlanetShine, StartupOptions.PlanetShineLighting, "Combined reflected lighting",
                "Combines reflected lights into one while keeping planet colors and ambient lighting."),
            new Option(Section.Bugfixes, StartupOptions.WetTrees, "Overly shiny trees",
                "Corrects the wet-surface shader in EVE to prevent distant trees from appearing white or overly shiny."),
            new Option(Section.Bugfixes, StartupOptions.HorizonSeam, "Dashed line at the horizon",
                "Corrects the Scatterer shader that can draw a dashed line below the horizon."),
            new Option(Section.Bugfixes, StartupOptions.DeferredSsrCleanup, "Reflection memory cleanup",
                "Frees reflection resources when a Deferred camera or its reflections are removed."),
            new Option(Section.FreeIva, StartupOptions.FreeIvaRenderers, "Interior rendering",
                "Reuses the visible-object list when you enter or leave a crew interior."),
            new Option(Section.FreeIva, StartupOptions.FreeIvaHatches, "Hatch updates",
                "Skips duplicate updates to the same hatch in a single frame."),
            new Option(Section.CameraTools, StartupOptions.CameraToolbar, "Camera toolbar button",
                "Reconnects the toolbar button to the active camera after a scene change."),
#if !SOE_CLOUD_RELEASE
            new Option(Section.Bugfixes, StartupOptions.EveParticleFieldCleanup, "Weather effects cleanup",
                "Removes unused weather effects and cameras from EVE’s renderer."),
#endif
            new Option(Section.CloudPack, StartupOptions.EveMappedDds, "Cloud texture loading",
                "Uses less temporary memory when loading large cloud textures."),
            new Option(Section.CloudPack, StartupOptions.EveRenderTextureBacking, "Cloud texture memory",
                "Keeps selected cloud textures in graphics memory and restores a copy when the game needs one."),
            new Option(Section.CloudPack, StartupOptions.EveCurveBake, "Cloud setup",
                "Reuses values when preparing how cloud properties vary across a layer."),
#if !SOE_CLOUD_RELEASE
            new Option(Section.CloudPack, StartupOptions.EveParticleCommandBuffers, "Weather draw instructions",
                "Reuses graphics instructions for weather effects after EVE releases them."),
            new Option(Section.CloudPack, StartupOptions.ScattererShadowLifetime, "Scatterer shadow memory",
                "Frees old shadow resources and removes connections to objects that no longer exist."),
            new Option(Section.CloudPack, StartupOptions.ScattererScreenCopyReuse, "Scatterer camera copies",
                "Reuses instructions when Scatterer needs another copy of the camera view."),
            new Option(Section.CloudPack, StartupOptions.EveIntersectionSort, "Cloud overlap sorting",
                "Sorts overlapping cloud regions without creating an extra list."),
            new Option(Section.CloudPack, StartupOptions.EveOverlapMemo, "Cloud overlap calculations",
                "Reuses results when the cloud layers and their boundaries stay the same."),
            new Option(Section.CloudPack, StartupOptions.EveTextureLookup, "Finding cloud textures",
                "Looks for textures already in memory before looking on disk."),
#endif
            new Option(Section.CloudPack, StartupOptions.EveAlphaNames, "Cloud transparency setup",
                "Reuses the names EVE sends to the graphics card for cloud transparency."),
#if !SOE_CLOUD_RELEASE
            new Option(Section.CloudPack, StartupOptions.EveRenderLayerOrder, "Cloud draw order",
                "Reuses the draw order until layers or their priorities change."),
            new Option(Section.CloudPack, StartupOptions.EveMaterialMatrices, "Cloud camera calculations",
                "Reuses camera calculations while setting up cloud materials."),
            new Option(Section.CloudPack, StartupOptions.EveAxisRotation, "Cloud detail rotation",
                "Skips repeated math when rotating cloud detail."),
            new Option(Section.CloudPack, StartupOptions.ScattererRendererValidity, "Scatterer craft visibility checks",
                "Reduces time spent checking whether craft renderers still exist."),
#endif
            new Option(Section.CloudPack, StartupOptions.EveTargetLifetime, "Cloud graphics cleanup",
                "Frees cloud textures and drawing resources when they are no longer used."),
            new Option(Section.CloudPack, StartupOptions.ScattererMotionMatrices, "Scatterer motion checks",
                "Speeds up checks for whether a craft renderer has moved.")
        };

        private struct Option
        {
            internal readonly Section Group;
            internal readonly string Key, Name, Detail;

            internal Option(Section group, string key, string name, string detail)
            {
                Group = group;
                Key = key;
                Name = name;
                Detail = detail;
            }
        }

        private struct Row
        {
            internal readonly Option Option;
            internal readonly string Unavailable;

            internal Row(Option option, string unavailable)
            {
                Option = option;
                Unavailable = unavailable;
            }
        }

        private readonly List<Texture2D> styleTextures = new List<Texture2D>();
        private readonly List<Row> rows = new List<Row>();
        private readonly HashSet<string> availableModules = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> expanded = new HashSet<string>(StringComparer.Ordinal);
        private ApplicationLauncherButton button;
        private Texture2D icon;
        private GUISkin menuSkin;
        private GUIStyle title, heading, rowTitle, detail, warningText, tab, activeTab, on, off, fineTune, unavailable, save, close;
        private GUIStyle offPreset, selectedPreset;
        private Dictionary<string, bool> draft, saved, custom;
        private OptimizationPreset preset, savedPreset;
        private Vector2 sectionScroll, optionScroll;
        private Rect area;
        private Section section;
        private string status = "", experimentalUnavailable;
        private bool visible, dirty, locked, choosingPreset;
        private bool communityAvailable, farAvailable, farPhysicsSupported, farIntegrationSupported;
        private bool farTexturesSupported, farVoxelPoolSupported;
        private bool fireflyAvailable, fireflyPortAvailable;
        private bool parallaxAvailable, parallaxMemorySupported;
        private bool waterfallAvailable, waterfallPortAvailable;
        private bool planetShineAvailable, planetShineSupported;
        private bool cloudPackAvailable, freeIvaAvailable, cameraToolsAvailable;
#if KOE_RETOOLED
        private readonly HashSet<string> stockOptions = new HashSet<string>(StringComparer.Ordinal);
#endif

        private static KeyValuePair<Section, string> Category(Section section, string title)
        {
            return new KeyValuePair<Section, string>(section, title);
        }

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
            DontDestroyOnLoad(gameObject);
            MultiCorePhysics.Install();
            try
            {
                byte[] pixels = File.ReadAllBytes(Path.Combine(StartupOptions.DataDirectory, "KOE.png"));
                icon = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!ImageConversion.LoadImage(icon, pixels, true))
                    throw new InvalidDataException("Could not decode KOE.png");
                icon.wrapMode = TextureWrapMode.Clamp;
            }
            catch (Exception error)
            {
                Debug.LogError("[KOE Settings] " + error);
                Destroy(this);
                return;
            }
            GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
            GameEvents.onGUIApplicationLauncherDestroyed.Add(RemoveButton);
            GameEvents.onGameSceneLoadRequested.Add(SceneChanging);
            if (ApplicationLauncher.Ready) AddButton();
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
            draft = StartupOptions.Read(out preset);
            savedPreset = preset;
            custom = new Dictionary<string, bool>(draft, StringComparer.Ordinal);
            choosingPreset = false;
            expanded.Clear();
            RefreshAvailableModules();
#if KOE_RETOOLED
            RefreshRetooledStockOptions();
#endif
            saved = new Dictionary<string, bool>(draft, StringComparer.Ordinal);
            dirty = false;
            status = "";
            communityAvailable = StartupOptions.CommunityInstalled;
            farAvailable = StartupOptions.FarInstalled;
            fireflyAvailable = StartupOptions.FireflyInstalled;
            fireflyPortAvailable = fireflyAvailable && StartupOptions.FireflyPortInstalled;
            parallaxAvailable = StartupOptions.ParallaxInstalled;
#if KOE_RETOOLED
            parallaxMemorySupported = parallaxAvailable &&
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
            cloudPackAvailable = StartupOptions.AssemblyInstalled("EVEManager");
            freeIvaAvailable = StartupOptions.AssemblyInstalled("FreeIva");
            cameraToolsAvailable = StartupOptions.AssemblyInstalled("CameraTools");
            experimentalUnavailable = MultiCorePhysics.UnavailableReason;
            SelectSection(Section.Stock);
            sectionScroll = Vector2.zero;
            float width = Math.Min(860, Screen.width - 24);
            float height = Math.Min(596, Screen.height - 24);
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
            if (icon != null) Destroy(icon);
            if (menuSkin != null) Destroy(menuSkin);
            foreach (var texture in styleTextures) Destroy(texture);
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
            if (Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape)
            {
                Event.current.Use();
                SceneChanging(HighLogic.LoadedScene);
                return;
            }

            area.width = Math.Min(860, Screen.width - 24);
            area.height = Math.Min(596, Screen.height - 24);
            area.x = Mathf.Clamp(area.x, 0, Screen.width - area.width);
            area.y = Mathf.Clamp(area.y, 0, Screen.height - area.height);
            bool inside = area.Contains(Event.current.mousePosition);
            if (inside && !locked)
            {
                InputLockManager.SetControlLock(ControlTypes.ALL_SHIP_CONTROLS | ControlTypes.CAMERACONTROLS, Lock);
                locked = true;
            }
            else if (!inside) ReleaseLock();

            var previous = GUI.skin;
            if (menuSkin == null)
                CreateStyles(previous);
            try
            {
                GUI.skin = menuSkin;
                area = GUI.Window(GetInstanceID(), area, Draw, GUIContent.none, GUIStyle.none);
            }
            finally { GUI.skin = previous; }
        }

        private void CreateStyles(GUISkin previous)
        {
            menuSkin = Instantiate(previous);
            title = TextStyle(23, Text, FontStyle.Bold);
            heading = TextStyle(19, Text, FontStyle.Bold);
            rowTitle = TextStyle(15, Text, FontStyle.Bold);
            detail = TextStyle(13, Muted, FontStyle.Normal);
            warningText = TextStyle(13, Warning, FontStyle.Normal);

            tab = ButtonStyle(new Color32(24, 33, 43, 255), new Color32(36, 49, 61, 255), Muted);
            activeTab = ButtonStyle(new Color32(42, 66, 65, 255), new Color32(49, 78, 75, 255), Accent);
            tab.alignment = activeTab.alignment = TextAnchor.MiddleLeft;
            tab.padding.left = activeTab.padding.left = 10;
            on = SwitchStyle(SwitchOn, true);
            off = SwitchStyle(SwitchOff, false);
            fineTune = ButtonStyle(Background, new Color32(35, 55, 74, 255), new Color32(170, 216, 251, 255));
            offPreset = ButtonStyle(new Color32(40, 52, 64, 255), new Color32(51, 67, 82, 255), Text);
            selectedPreset = ButtonStyle(new Color32(35, 65, 93, 255), new Color32(47, 82, 109, 255), Text);
            unavailable = TextStyle(12, Muted, FontStyle.Normal);
            unavailable.alignment = TextAnchor.MiddleCenter;
            save = ButtonStyle(Accent, new Color32(159, 237, 208, 255), Background);
            close = ButtonStyle(Background, new Color32(47, 62, 76, 255), Text);

            menuSkin.verticalScrollbar = ScrollStyle(Sidebar);
            menuSkin.verticalScrollbarThumb = ScrollStyle(Border);
            menuSkin.verticalScrollbarUpButton = GUIStyle.none;
            menuSkin.verticalScrollbarDownButton = GUIStyle.none;
        }

        private static GUIStyle TextStyle(int size, Color color, FontStyle weight)
        {
            var style = new GUIStyle
            {
                fontSize = size,
                fontStyle = weight,
                alignment = TextAnchor.UpperLeft,
                wordWrap = true
            };
            style.normal.textColor = color;
            return style;
        }

        private GUIStyle ButtonStyle(Color background, Color hover, Color foreground)
        {
            var style = TextStyle(13, foreground, FontStyle.Bold);
            style.wordWrap = false;
            style.clipping = TextClipping.Clip;
            style.alignment = TextAnchor.MiddleCenter;
            style.normal.background = SolidTexture(background);
            style.hover.background = style.active.background = style.focused.background = SolidTexture(hover);
            style.hover.textColor = style.active.textColor = style.focused.textColor = foreground;
            return style;
        }

        private GUIStyle ScrollStyle(Color color)
        {
            var style = new GUIStyle { fixedWidth = ScrollWidth };
            style.normal.background = style.hover.background = style.active.background = SolidTexture(color);
            return style;
        }

        private GUIStyle SwitchStyle(Color track, bool enabled)
        {
            const int width = 44, height = 25;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            var pixels = new Color[width * height];
            for (int y = 0; y < height; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    float cy = y + 0.5f - height * 0.5f;
                    float cx = x + 0.5f;
                    float edge = cx - Mathf.Clamp(cx, height * 0.5f, width - height * 0.5f);
                    float knob = cx - (enabled ? width - height * 0.5f : height * 0.5f);
                    var color = Color.Lerp(track, Color.white, Mathf.Clamp01(10f - Mathf.Sqrt(knob * knob + cy * cy)));
                    color.a *= Mathf.Clamp01(13f - Mathf.Sqrt(edge * edge + cy * cy));
                    pixels[y * width + x] = color;
                }
            }
            texture.SetPixels(pixels);
            texture.Apply(false, true);
            styleTextures.Add(texture);
            var style = new GUIStyle();
            style.normal.background = style.hover.background = style.active.background = style.focused.background = texture;
            return style;
        }

        private Texture2D SolidTexture(Color color)
        {
            var texture = new Texture2D(1, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave };
            texture.SetPixel(0, 0, color);
            texture.Apply(false, true);
            styleTextures.Add(texture);
            return texture;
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
            const float header = 57;
            float width = area.width;
            float footer = area.height - 58;
            float sidebarWidth = Mathf.Min(184, width * .31f);

            Fill(new Rect(0, 0, width, area.height), Border);
            Fill(new Rect(1, 1, width - 2, area.height - 2), Background);
            Fill(new Rect(1, header, sidebarWidth - 1, footer - header), Sidebar);
            Fill(new Rect(1, header, width - 2, 1), Border);
            Fill(new Rect(sidebarWidth, header, 1, footer - header), Border);
            Fill(new Rect(1, footer, width - 2, 1), Border);

            GUI.Label(new Rect(18, 15, width - 76, 31), "Kerbal OverEngineering", title);
            if (GUI.Button(new Rect(width - 46, 12, 34, 32), new GUIContent("×", "Close settings"), close))
            {
                SceneChanging(HighLogic.LoadedScene);
                return;
            }
            DrawSections(new Rect(10, header + 12, sidebarWidth - 17, footer - header - 24));
            DrawOptions(new Rect(sidebarWidth + 18, header + 14, width - sidebarWidth - 32, footer - header - 20));
            DrawFooter(new Rect(18, footer + 11, width - 36, 36));
            GUI.DragWindow(new Rect(0, 0, width - 51, header));
        }

        private void DrawSections(Rect bounds)
        {
            const float rowHeight = 37;
            float content = Categories.Count(category => SectionAvailable(category.Key)) * rowHeight;
            float width = BeginScroll(bounds, ref sectionScroll, content);
            float y = 0;
            foreach (var category in Categories)
            {
                if (!SectionAvailable(category.Key)) continue;
                if (GUI.Button(new Rect(0, y, width, rowHeight - 3), category.Value,
                        category.Key == section ? activeTab : tab) && category.Key != section)
                    SelectSection(category.Key);
                y += rowHeight;
            }
            EndScroll(bounds, ref sectionScroll, content);
        }

        private bool SectionAvailable(Section entry)
        {
            switch (entry)
            {
                case Section.Community: return communityAvailable;
                case Section.Far: return farAvailable;
                case Section.Firefly: return fireflyAvailable;
                case Section.Parallax: return parallaxAvailable;
                case Section.Waterfall: return waterfallAvailable;
                case Section.PlanetShine: return planetShineAvailable;
                case Section.CloudPack: return cloudPackAvailable;
                case Section.FreeIva: return freeIvaAvailable;
                case Section.CameraTools: return cameraToolsAvailable;
                default: return true;
            }
        }

        private void SelectSection(Section next)
        {
            section = next;
            optionScroll = Vector2.zero;
            rows.Clear();
            foreach (var option in Options)
            {
                if (option.Group != section) continue;
                rows.Add(new Row(option, IsSupported(option) ? null : UnsupportedReason(option) ?? "Requires a compatible installation."));
            }
        }

        private void DrawOptions(Rect bounds)
        {
            DrawPreset(ref bounds);
            GUI.Label(new Rect(bounds.x, bounds.y, bounds.width, 26),
                Categories.First(category => category.Key == section).Value, heading);
            bounds.yMin += 36;

            float width = bounds.width - ScrollWidth - 4;
            float content = rows.Sum(row => RowHeight(row, width));
            if (section == Section.Experimental)
                content += WarningHeight(width);
            BeginScroll(bounds, ref optionScroll, content);
            float y = 0;
            if (section == Section.Experimental)
            {
                float height = WarningHeight(width);
                Fill(new Rect(0, 0, width, height - 10), new Color32(59, 45, 30, 255));
                GUI.Label(new Rect(10, 9, width - 20, height - 28), Risk, warningText);
                y += height;
            }
            foreach (var row in rows)
            {
                float height = RowHeight(row, width);
                DrawRow(new Rect(0, y, width, height), row);
                y += height;
            }
            EndScroll(bounds, ref optionScroll, content);
        }

        private void DrawPreset(ref Rect bounds)
        {
            var picker = new Rect(bounds.xMax - 104, bounds.y + 3, 104, 26);
            GUI.Label(new Rect(bounds.x, bounds.y, bounds.width - 114, 20), "Optimization preset", rowTitle);
            var description = new GUIContent(OptimizationSettings.Description(preset));
            float descriptionHeight = detail.CalcHeight(description, bounds.width - 114);
            GUI.Label(new Rect(bounds.x, bounds.y + 21, bounds.width - 114, descriptionHeight), description, detail);
            if (GUI.Button(picker, preset + "  ▾", offPreset)) choosingPreset = !choosingPreset;
            bounds.yMin += Mathf.Max(43, descriptionHeight + 28);
            if (!choosingPreset) return;

            float width = bounds.width / OptimizationSettings.Presets.Length;
            for (int i = 0; i < OptimizationSettings.Presets.Length; ++i)
            {
                var choice = OptimizationSettings.Presets[i];
                if (GUI.Button(new Rect(bounds.x + i * width, bounds.y, width - 3, 27), choice.ToString(),
                        choice == preset ? selectedPreset : offPreset))
                {
                    ApplyPreset(choice);
                    choosingPreset = false;
                }
            }
            bounds.yMin += 34;
        }

        private float WarningHeight(float width)
        {
            return warningText.CalcHeight(new GUIContent(Risk), width - 20) + 29;
        }

        private float RowHeight(Row row, float width)
        {
            float height = Mathf.Max(54, rowTitle.CalcHeight(new GUIContent(row.Option.Name), width - 103) +
                detail.CalcHeight(new GUIContent(row.Option.Detail), width - 103) +
                (row.Unavailable == null ? 0 : detail.CalcHeight(new GUIContent(row.Unavailable), width - 103) + 4) + 23);
            var modules = DetailsFor(row);
            if (!modules.Any()) return height;
            height += 23;
            if (expanded.Contains(row.Option.Key)) height += modules.Sum(module => ModuleHeight(module, width - 24));
            return height;
        }

        private void DrawRow(Rect bounds, Row row)
        {
            float textWidth = bounds.width - 103;
            var name = new GUIContent(row.Option.Name);
            var description = new GUIContent(row.Option.Detail);
            float nameHeight = rowTitle.CalcHeight(name, textWidth);
            float detailHeight = detail.CalcHeight(description, textWidth);
            GUI.Label(new Rect(0, bounds.y + 8, textWidth, nameHeight), name, rowTitle);
            GUI.Label(new Rect(0, bounds.y + 11 + nameHeight, textWidth, detailHeight), description, detail);
            var toggle = new Rect(bounds.xMax - 49, bounds.y + 9, 44, 25);
            if (row.Unavailable != null)
            {
                GUI.Label(new Rect(bounds.xMax - 84, bounds.y + 9, 84, 29), "Unavailable", unavailable);
                float reasonHeight = detail.CalcHeight(new GUIContent(row.Unavailable), textWidth);
                GUI.Label(new Rect(0, bounds.y + 15 + nameHeight + detailHeight, textWidth, reasonHeight),
                    row.Unavailable, detail);
            }
            else
            {
                bool enabled = draft[row.Option.Key];
                if (GUI.Button(toggle, new GUIContent("", row.Option.Name + (enabled ? " is on" : " is off")), enabled ? on : off))
                    SetOption(row.Option.Key, !enabled);
            }
            DrawDetails(bounds, row, nameHeight + detailHeight + 14);
            Fill(new Rect(0, bounds.yMax - 1, bounds.width, 1), Border);
        }

        private IEnumerable<ModuleOption> DetailsFor(Row row)
        {
            if (preset != OptimizationPreset.Custom || row.Unavailable != null) return Enumerable.Empty<ModuleOption>();
            return OptimizationSettings.Modules.Where(module => module.Category == row.Option.Key && availableModules.Contains(module.Name));
        }

        private float ModuleHeight(ModuleOption module, float width)
        {
            return Mathf.Max(44, rowTitle.CalcHeight(new GUIContent(module.Label), width - 64) +
                detail.CalcHeight(new GUIContent(module.Description), width - 64) + 12);
        }

        private void DrawDetails(Rect bounds, Row row, float textBottom)
        {
            var modules = DetailsFor(row);
            if (!modules.Any()) return;
            var key = row.Option.Key;
            bool open = expanded.Contains(key);
            float top = bounds.y + Math.Max(38, textBottom);
            if (GUI.Button(new Rect(bounds.xMax - 95, top, 95, 21), open ? "Fine-tune  ▴" : "Fine-tune  ▾", fineTune))
            {
                if (open) expanded.Remove(key);
                else expanded.Add(key);
            }
            if (!open) return;
            float y = top + 22;
            float width = bounds.width - 24;
            foreach (var module in modules)
            {
                float height = ModuleHeight(module, width);
                Fill(new Rect(12, y, bounds.width - 12, height - 1), Sidebar);
                var name = new GUIContent(module.Label);
                float nameHeight = rowTitle.CalcHeight(name, width - 64);
                GUI.Label(new Rect(22, y + 4, width - 64, nameHeight), name, rowTitle);
                GUI.Label(new Rect(22, y + 5 + nameHeight, width - 64, height - nameHeight - 5), module.Description, detail);
                bool enabled = draft[key] && draft[module.Key] &&
                    (module.Requires == null || draft["module." + module.Requires]);
                if (GUI.Button(new Rect(bounds.xMax - 43, y + 7, 36, 21),
                        new GUIContent("", module.Label + (enabled ? " is on" : " is off")), enabled ? on : off))
                {
                    if (!enabled)
                    {
                        draft[key] = true;
                        if (module.Requires != null) draft["module." + module.Requires] = true;
                    }
                    SetOption(module.Key, !enabled);
                }
                y += height;
            }
        }

        private static float BeginScroll(Rect bounds, ref Vector2 scroll, float content)
        {
            float width = bounds.width - ScrollWidth - 4;
            var viewport = new Rect(bounds.x, bounds.y, width, bounds.height);
            scroll = GUI.BeginScrollView(viewport, scroll, new Rect(0, 0, width, Mathf.Max(content, bounds.height)),
                false, false, GUIStyle.none, GUIStyle.none);
            return width;
        }

        private static void EndScroll(Rect bounds, ref Vector2 scroll, float content)
        {
            GUI.EndScrollView();
            if (content > bounds.height)
                scroll.y = GUI.VerticalScrollbar(new Rect(bounds.xMax - ScrollWidth, bounds.y, ScrollWidth, bounds.height),
                    scroll.y, bounds.height, 0, content);
        }

        private void SetOption(string key, bool value)
        {
            draft[key] = value;
            if (key == StartupOptions.FireflyEffects)
                foreach (var legacy in StartupOptions.Keys)
                    if (legacy.StartsWith("Firefly.", StringComparison.Ordinal)) draft[legacy] = false;
            if (key != StartupOptions.MultiCorePhysics)
            {
                preset = OptimizationPreset.Custom;
                custom = new Dictionary<string, bool>(draft, StringComparer.Ordinal);
            }
            RefreshDirty();
        }

        private void ApplyPreset(OptimizationPreset choice)
        {
            if (choice == preset) return;
            bool experiment = draft[StartupOptions.MultiCorePhysics];
            if (choice == OptimizationPreset.Custom)
                draft = new Dictionary<string, bool>(custom, StringComparer.Ordinal);
            else
            {
                foreach (var option in Options)
                {
                    if (!SectionAvailable(option.Group) || option.Group == Section.Experimental || !IsSupported(option)) continue;
                    draft[option.Key] = choice >= OptimizationSettings.MinimumFor(option.Key);
                    if (option.Key == StartupOptions.FireflyEffects)
                        foreach (var legacy in StartupOptions.Keys)
                            if (legacy.StartsWith("Firefly.", StringComparison.Ordinal)) draft[legacy] = false;
                }
                foreach (var module in OptimizationSettings.Modules)
                    if (availableModules.Contains(module.Name)) draft[module.Key] = choice >= module.Minimum;
            }
            draft[StartupOptions.MultiCorePhysics] = experiment;
            preset = choice;
            RefreshDirty();
        }

        private void RefreshDirty()
        {
            dirty = preset != savedPreset || draft.Any(entry => entry.Value != saved[entry.Key]);
            status = "";
        }

        private void RefreshAvailableModules()
        {
            availableModules.Clear();
#if KOE_RETOOLED
            const string filename = "retooled-modules.tsv";
#else
            const string filename = "modules.tsv";
#endif
            string manifest = Path.Combine(StartupOptions.DataDirectory, filename);
            try
            {
                if (!File.Exists(manifest)) return;
                foreach (string row in File.ReadLines(manifest))
                {
                    int separator = row.IndexOf('\t');
                    if (separator > 0 && row[0] != '#') availableModules.Add(row.Substring(0, separator));
                }
            }
            catch (IOException error) { Debug.LogWarning("[KOE Settings] " + error.Message); }
            catch (UnauthorizedAccessException error) { Debug.LogWarning("[KOE Settings] " + error.Message); }
        }

        private bool IsSupported(Option option)
        {
            if (option.Group == Section.Experimental) return experimentalUnavailable == null;
#if KOE_RETOOLED
            if (option.Group == Section.Stock) return stockOptions.Contains(option.Key);
#endif
            if (option.Group == Section.Bugfixes || option.Group == Section.CloudPack ||
                option.Group == Section.FreeIva || option.Group == Section.CameraTools)
                return UnsupportedReason(option) == null;
            if (option.Group == Section.Waterfall) return waterfallPortAvailable;
            if (option.Group == Section.PlanetShine) return planetShineSupported;
            if (option.Group == Section.Firefly) return fireflyPortAvailable;
            if (option.Group == Section.Parallax) return parallaxMemorySupported;
            if (option.Group != Section.Far) return true;
            if (option.Key == "far-integration") return farIntegrationSupported;
            if (option.Key == "far-geometry") return farPhysicsSupported || farVoxelPoolSupported;
            return option.Key == "far-textures" ? farTexturesSupported : farPhysicsSupported;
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
            foreach (string module in availableModules)
                stockOptions.Add(Koe.Retooled.RetooledOptions.StockCategory(module));
        }
#endif

        private string UnsupportedReason(Option option)
        {
            if (option.Group == Section.Experimental) return experimentalUnavailable;
#if KOE_RETOOLED
            switch (option.Group)
            {
                case Section.Stock:
                    return "This optimization is unavailable in this version of Retooled.";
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

        private void DrawFooter(Rect rect)
        {
            var saveButton = new Rect(rect.xMax - 96, rect.y, 96, 34);
            GUI.Label(new Rect(rect.x, rect.y + 5, rect.width - 108, rect.height),
                status.Length == 0 ? "Restart KSP after saving changes." : status, detail);
            if (!dirty)
            {
                GUI.Label(saveButton, "Save", unavailable);
                return;
            }
            if (GUI.Button(saveButton, "Save", save))
                Save();
        }

        private void Save()
        {
            try
            {
                StartupOptions.Save(draft, preset);
                saved = new Dictionary<string, bool>(draft, StringComparer.Ordinal);
                savedPreset = preset;
                dirty = false;
                status = "Saved. Restart KSP to apply your changes.";
            }
            catch (Exception error)
            {
                status = "Could not save settings. See KSP.log.";
                Debug.LogError("[KOE Settings] " + error);
            }
        }
    }
}
