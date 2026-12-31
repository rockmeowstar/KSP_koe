# Kerbal OverEngineering

<p align="center">
  <img src="docs/benchmarks/0.18.0/potato-mode-metrics.png" alt="KOE 0.18.0 Potato Mode benchmarks at 720p. Rare used 503.36 MiB VRAM, Epic used 219.00 MiB, and Legendary used 128.27 MiB. All three ran at about 74 median FPS." width="100%">
</p>

<p align="center">
  <a href="https://github.com/rockmeowstar/KSP_koe/releases/tag/0.18.6">Release 0.18.6</a>
  <img src="docs/badges/ksp.png" height="20" alt="KSP 1.12.5">
  <img src="docs/badges/platform.png" height="20" alt="Windows x64">
  <a href="#tests-and-completed-checks"><img src="docs/badges/release-checks.png" height="20" alt="Release checks passed for a clean install and an upgrade"></a>
</p>

<p align="center">
  <a href="https://github.com/rockmeowstar/KSP_koe/releases/download/0.18.6/KerbalOverEngineering-0.18.6.zip">Download 0.18.6</a> В·
  <a href="https://spacedock.info/mod/4787/KerbalOverengineering%20%28KOE%29">SpaceDock / CKAN</a> В·
  <a href="https://forum.kerbalspaceprogram.com/topic/232077-1125-kerbaloverengineering-koe-performance-optimization-for-ksp-and-its-mods/">Forum</a> В·
  <a href="https://github.com/rockmeowstar/KSP_koe/issues">Report an issue</a>
</p>

KOE improves loading, resource use and flight performance in Kerbal Space Program, with grouped in-game options and optional integrations for popular mods.

## What's new in 0.18.6

- **EVE Volumetric Clouds:** fixes a crash when switching between planets with clouds. KOE now leaves EVE's GPU textures under EVE's control. The CPU memory optimization stays active. Cloud textures may use more VRAM.
- [How we tested the fix](docs/release-0.18.6.md).

### Previous release (0.18.5)

- **Stock KSP 1.12.5 on Wine and Proton:** KOE detects the compatibility layer before loading graphics plugins. It skips four native D3D11 optimizations implicated in [issue #7](https://github.com/rockmeowstar/KSP_koe/issues/7) and keeps their cached files separate from Windows.
- **Native Linux:** keep using the [Linux launch script](GameData/KerbalOverEngineering/Linux-Launch.md). Steam Proton runs the Windows player and needs no Linux launch script.
- [Test results and diagnostic switches](docs/release-0.18.5.md). The reported DXVK crash still needs confirmation on the affected setup.

### Previous release (0.18.4)

- **Native Linux x86-64:** we recommend starting stock KSP through the [KOE Linux launcher](GameData/KerbalOverEngineering/Linux-Launch.md) every time. It reads the saved PNG cache and Mesa Zink switches before Unity starts. Both default to off.
- **Linux and macOS:** portable memory budgeting and texture residency improvements, managed visibility checks and optional graphics adapters. See the [platform matrix](docs/unix-rendering-parity.md) for renderer and hardware requirements.
- **Testing:** stock Linux player fixture in Docker with software OpenGL and Zink. Native macOS gameplay and physical GPU performance remain unverified.

### Previous release (0.18.3)

- **KSP1Retooled 1.13.0 stable:** all 29 applicable KOE menu options are supported on the tested Windows runtime. FAR Physics Integration, FAR Texture Memory, Stock Physics Acceleration, and Terrain & Maps are now available.
- **Mod compatibility:** extended FAR support across 0.16.2 and 0.17 builds, improved cloud, planetary texture and resource lifetimes, and verified Waterfall, Firefly, Parallax, FreeIVA and ShineFix paths.
- **Additional fixes:** corrected free Scatterer EVA portrait rendering, guarded external BurstPQS startup, and improved KerbalFX particle cleanup.
- **Validation:** completed stock and full-stack flights and all 17 celestial-body visits. Experimental rendering paths remain opt-in. Linux stand and macOS test limits for 0.18.4 are listed above.

[Retooled compatibility and validation details](src/retooled/FULL_COVERAGE.md)

### 0.18.2

This update continues the work on compatibility across game versions, operating systems and supported mods.

- **KSP1Retooled 1.13.0 stable:** the runtime now recognizes the official stable build and selects a dedicated set of compatible optimizations and resource catalogs. The reviewed RC runtime is still supported.
- **macOS and Linux:** compatible managed optimizations can initialize automatically, including portable cloud texture loading and guarded flight and save-loading patches. Windows-specific native acceleration and Potato Mode remain Windows-only. Stock Linux completed an isolated player flight. Native macOS gameplay remains unverified.
- **Mod compatibility:** ongoing work on FAR acceleration, Parallax planetary textures and scatter residency, Waterfall, cloud resource handling, and Retooled save loading.

### 0.18.1

- **Physics Acceleration** in Stock enables the new stock heat shielding, coefficient caching, fuel routing and collision optimizations. **FAR Acceleration** in FAR independently enables compatible mesh, stress, crossflow and voxel optimizations. Both options are enabled by default on KSP 1.12.5.
- **Potato Mode recovery** automatically falls back to a less restrictive profile after a preparation or startup failure. Modded KSP and Retooled safely use Off, and Retooled now displays the Potato Mode section.
- **Safer startup** checks HarmonyKSP before registering runtime plugins and clears inherited Potato boot flags when switching profiles.

### 0.18.0

- **Potato Mode** adds three optional profiles for stock Windows KSP. Rare targets 512 MiB of VRAM, Epic targets 256 MiB, and Legendary targets 128 MiB. A clean installation starts in **Off**.
- **Direct launch** opens KSP from the profile picker and remembers your selection. Saves and user preferences are shared with the regular installation.
- **Lower resource residency** loads stock part assets on demand in the editor. Epic and Legendary prepare their resource caches from the installed game, and Legendary streams detailed planet textures as needed.

### Previous updates

**0.17.10** adds CPU presets and a persistent Custom profile. Presets preserve memory and visual settings. Parallel Heat Shielding is experimental on Windows KSP 1.12.5 and is off by default.

**0.17.9** fixes the main flight view showing through EVA portraits with Scatterer 0.0878 on KSP 1.12.5.

**0.17.8** repairs missing or damaged runtime cache files and skips native batching overhead for single Waterfall writes. Tested on KSP 1.12.5 and KSP1Retooled RC41.

**0.17.7** restores the native Direct3D 11 stock texture cache on fresh KSP 1.12.5 installations. On verified mod builds, it also avoids mesh copies during default KSPCommunityFixes drag cube generation and releases CPU copies of selected textures from KSPCommunityFixes and EVE.

**0.17.6** restores the native module used by cloud and planetary ring texture optimizations on **KSP 1.12.5**. The runtime router now makes the packaged module available at the path both optimizations use.

**0.17.5** adds a startup guard for BurstPQS on **KSP 1.12.5**. When both mods are installed, KOE keeps its own terrain optimizations active and disables BurstPQS and its adapters for that session to avoid the terrain initialization conflict.

One ZIP supports **KSP 1.12.5** and **KSP1Retooled 1.13 on Unity 6000.7**. KOE detects the game runtime at startup and loads the matching set of plugins. Retooled uses separate builds for the reviewed RC and official stable 1.13.0 (build 11134).

**0.17.3** includes the qualified stock and resource fixes, the ReStock asset exclusions, and the Firefly 1.0.6 integration. ReStock's loader excludes 78 superseded stock models and 50 associated textures, subject to its whitelist. Firefly reuses compatible draw resources and releases its buffers with the effect. Stock atmospheric trail cameras are retired while Firefly owns that effect. [Release notes](https://github.com/rockmeowstar/KSP_koe/releases/tag/0.17.3)

## Install

1. Close KSP. Install [HarmonyKSP](https://github.com/KSPModdingLibs/HarmonyKSP) and [ModuleManager](https://ksp.sarbian.com/jenkins/job/ModuleManager/).
2. Download [KerbalOverEngineering-0.18.6.zip](https://github.com/rockmeowstar/KSP_koe/releases/download/0.18.6/KerbalOverEngineering-0.18.6.zip) and extract it into the KSP installation directory. The mod folder is `GameData/KerbalOverEngineering`.
3. Start KSP normally. Open the KOE toolbar menu to configure the available categories, then save and restart KSP to apply changes.

**Upgrading.** Move the existing `GameData/KerbalOverEngineering` folder outside `GameData` before extracting. Copy its `PluginData/options.cfg` into the new folder to retain your settings. Also move any separate `GameData/StockOverEngineering` installation outside `GameData`.

ReStock, KSPCommunityFixes, Firefly and the other supported mods are installed separately. KOE checks the interfaces and resources each integration uses and falls back to the original path when a check fails. Some Retooled features require a reviewed build of the game or the dependency.

### Potato Mode

Open `GameData/KerbalOverEngineering/KoePotatoLaunch.exe` directly, select a profile and click **Launch KSP**. The next launcher start remembers your choice. You can also change the profile in the KOE menu at the Space Center and select **Save & Restart**.

| Profile | VRAM target at 720p | RAM target |
|---|---:|---:|
| Rare | 512 MiB | 2048 MiB |
| Epic | 256 MiB | 1536 MiB |
| Legendary | 128 MiB | 1024 MiB |

Potato Mode uses stock KSP 1.12.5.3190 on Windows with Direct3D 11. The first launch builds a profile cache from your local game files. Saves, ships and player preferences are shared with the regular installation. Potato graphics limits apply within the chosen profile. The launcher preserves the installed game's icon.

If a Potato player cannot be prepared or exits with an error, the launcher tries the next less restrictive profile and ultimately Off. Modded installations, Retooled and ordinary KSP launches use Off. Recovery decisions are recorded in `KOE-cache/potato-recovery.log` when made by the launcher.

### Screenshots

<img src="docs/screenshots/0.18.0/launcher.png" alt="The released KOE launcher showing Potato Mode set to Off with the Launch KSP button">

*The 0.18.0 launcher on a clean installation.*

<img src="docs/screenshots/0.18.0/legendary-kerbin-orbit.png" alt="The 345-part test craft orbiting Kerbin in Legendary Potato Mode at 1280 by 720" width="720">

*Kerbin orbit during Legendary Potato validation at 1280 Г— 720.*

## What is optimized?

| Area | Examples |
| --- | --- |
| **Stock physics, parts and resources** | Reduces repeated drag, lift and thermal work, speeds up resource and delta-v lookups, and simplifies part and module access |
| **Stock loading, memory and terrain** | Optimizes supported DDS, PNG and DLC loading paths, reuses terrain and map data, and releases unused resources at scene changes |
| **Save & Load and Fast Portraits** | Reduces temporary allocations while reading stock-format saves. Stock KSP skips hidden portraits and shares a render budget among visible portraits. Stable Retooled limits portrait refresh on vessels with more than four crew. |
| **ReStock and KSPCommunityFixes** | Uses ReStock's stock-asset blacklist. Integrates with KSPCF's DLC preparation and supported texture-memory paths |
| **FAR** | Reduces voxel-pool overhead and repeated aerodynamic and drag-cube calculations on compatible installs |
| **Parallax Continued** | Keeps distant views ready, preserves detailed terrain near the surface and manages texture and scatter lifetimes |
| **Firefly and Waterfall** | Reuses Firefly draw resources and suppresses unused stock trails. Batches Waterfall plume updates and releases materials when flight unloads |
| **EVE, Volumetrics, Scatterer and Deferred** | Improves selected texture, cloud and shader paths. Includes wet-tree and horizon-seam fixes and cleanup for selected render resources |
| **Other integrations** | FreeIVA renderer and hatch refresh work, CameraTools toolbar lifetime, and PlanetShine reflected lighting |

The menu groups features by the base game or the mod they affect. Browse [the settings categories](src/settings-and-integrations/OptionsWindow.cs) and [component sources](src/README.md).

In this development build, open **Physics** on KSP 1.12.5 or stable Retooled 1.13.0. Keep **Physics & Aerodynamics** and **Physics Acceleration** enabled to use the two independent heat projection settings. Save changes and restart KSP.

- **Multicore Heat Shielding** distributes large batches of thermal occlusion calculations across CPU cores. Small jobs stay on the calling thread. Unity still handles rigidbodies, joints and collisions.
- **Vectorized Heat Projection** uses the native CPU kernel on supported Windows installations. It can run on one thread or alongside multicore heat shielding.

## Measured performance

### 0.18.0 Potato Mode

The chart above compares startup, a powered flight with 345 airborne parts, and 17 orbital visits in stock KSP 1.12.5 at 1280 Г— 720 with Direct3D 11. RAM is the peak process working set. VRAM uses the higher of the dedicated process counter and WDDM local usage. FPS is the median during powered flight.

| Profile | Peak RAM | Peak VRAM | Median flight FPS |
| --- | ---: | ---: | ---: |
| Rare | 1,684.13 MiB | 503.36 MiB | 74.14 |
| Epic | 1,175.60 MiB | 219.00 MiB | 74.17 |
| Legendary | 1,005.49 MiB | 128.27 MiB | 74.07 |

[Full-size benchmark chart](docs/benchmarks/0.18.0/potato-mode-metrics.png)

### 0.17.4 Retooled payload

On RC41 at 2560Г—1440 with full-resolution textures, the test ran one 15-second window at each of 17 orbital checkpoints per configuration. Both used FAR, ReStock, Parallax Continued, Waterfall, Firefly, Deferred and volumetric clouds. Volumetric clouds rendered in both runs.

| Median across checkpoints | Without KOE | With KOE |
| --- | ---: | ---: |
| FPS | 48.16 | 48.86 |
| Process RAM, GB | 9.18 | 6.89 |
| Dedicated VRAM, GB | 5.08 | 4.93 |

[Per-body Retooled comparison](docs/benchmarks/0.17.4/retooled-1440p.png)

### 0.17.3 release payload

Measured on KSP 1.12.5 with a 345-part flight craft, a Core i5-14600K and a GeForce RTX 4060 8 GB. The performance matrix ran on the qualified candidate. The published ZIP changes the version and documentation and carries the same gameplay binaries and resources.

| Configuration | Menu startup, s | Base FPS | Physics speed | RAM, GB | Dedicated VRAM, GB |
| --- | ---: | ---: | ---: | ---: | ---: |
| Stock 720p | 112.35 | 27.45 | 91.84% | 4.383 | 2.016 |
| **Stock 720p + KOE** | **67.64** | **47.83** | **99.47%** | **2.930** | **1.155** |
| Full graphics stack 1440p | 156.55 | 50.89 | 99.15% | 9.322 | 6.622 |
| **Full graphics stack 1440p + KOE** | **85.28** | **56.39** | **99.95%** | **7.093** | **5.007** |
| ReStock 1080p | 121.63 | 69.06 | 99.91% | 4.191 | 2.026 |
| ReStock 1080p + KOE | 55.16 | 71.17 | 99.93% | 3.032 | 1.238 |
| ReStock 1080p + KSPCF | 26.23 | 73.66 | 99.85% | 4.056 | 2.018 |
| ReStock 1080p + KOE + KSPCF | 31.06 | 72.45 | 99.96% | 3.011 | 1.256 |
| Low 720p + KOE | 67.44 | 59.88 | 100.02% | 2.881 | 0.922 |
| Low 720p + KSPCF | 26.02 | 65.56 | 99.55% | 4.078 | 1.155 |

- **Stock 720p and Low 720p** use ten 10-second flight windows per configuration. The Low preset reduces texture quality and lighting and disables shadows and MSAA.
- **Full graphics stack** runs at full quality with ReStock, Deferred, Parallax, Volumetrics, Firefly and Waterfall. Each configuration completed one route with 15 seconds per body across 17 bodies. Volumetric clouds rendered in both runs.
- **ReStock** uses the same 1080p graphics preset for all four cases. Startup is the median of five launches. Flight metrics come from six 15-second orbital windows on the fifth launch.

Startup ends at the first ready main-menu frame. Flight results are medians across the recorded windows. Physics speed compares simulated time with wall time. RAM is the process working set, and both memory columns use decimal GB. These observations describe the stated hardware, craft and settings.

[Stock 720p chart](docs/benchmarks/0.17.3/01-stock-vs-koe-720.png) В· [Full stack 1440p chart](docs/benchmarks/0.17.3/02-full-stack-vs-koe-1440.png) В· [ReStock 1080p chart](docs/benchmarks/0.17.3/03-restock-four-cases.png) В· [Low 720p memory chart](docs/benchmarks/0.17.3/04-low-memory-limits.png) В· [Checkpoint data](docs/benchmarks/0.17.3/measurements.csv)

### Historical comparisons

The legacy README preserves the full-cycle comparisons, per-release graphs, test details and original limitations for 0.15.x and 0.16.x. Its 0.15.8 heavy-craft pair recorded **12.79 в†’ 21.70 FPS** in powered flight and **73.45 в†’ 67.45 seconds** total loading time. Those results use the legacy workload and cache protocol. [Historical measurements](https://github.com/rockmeowstar/KSP_koe/blob/adf0611b024705dba462ace23c3a9582941cbb2e/README.md#measured-performance) В· [Legacy release notes](https://github.com/rockmeowstar/KSP_koe/blob/adf0611b024705dba462ace23c3a9582941cbb2e/RELEASE_NOTES.md)

## Tests and completed checks

The 0.17.6 fix was tested on KSP 1.12.5 with a reconstructed mod pack. The craft completed the flight check with 345 airborne parts. GPU texture data matched for the tested clouds and the rings of Jool and Dres.

The 0.17.5 compatibility candidate loaded a 353-part craft on the Kerbin runway with BurstPQS 1.0.36 installed alongside Kopernicus and its common dependencies.

The 0.17.4 ZIP was checked against its file hashes. Isolated launches verified that stock KSP and Retooled each load their own runtime. The deeper performance checks are described with each benchmark.

### 0.17.3 results

| Check | Result | Scope |
| --- | --- | --- |
| Package verification | 157 files matched the release manifest | Rebuilding the ZIP from the tagged payload produced the published SHA-256 |
| Clean installation | Passed | Standard KSP launch reached the main menu with KOE active |
| Upgrade from 0.17.1 | Passed | Standard KSP launch reached the main menu and retained `options.cfg` byte for byte |
| In-game resource matrix | 26 valid launches and 98 flight windows | Stock and Low presets, ReStock with and without KSPCF, and the full graphics stack |

The clean and upgrade checks used the released ZIP and no diagnostic plugin. Performance windows came from the isolated test stand. Legacy algorithm, GPU and runtime checks are documented separately. [Legacy test inventory](https://github.com/rockmeowstar/KSP_koe/blob/adf0611b024705dba462ace23c3a9582941cbb2e/README.md#tests-and-completed-checks)

### Known limits

Compatibility depends on the installed mods, their interfaces and the graphics backend. The published comparisons cover the configurations listed above. Low-preset memory lines are reference thresholds. Hardware sizing should account for startup peaks, system memory and the GPU's available memory budget.

## Code style and engineering standards

- Keep C# and native changes scoped to the affected module and follow the project's existing formatting.
- Validate dependency interfaces and patch ownership. Keep the original code path available when a guard fails.
- Preserve saves, user options and resource lifetimes across reloads. Check physics ordering where it affects the result.
- Report static checks, algorithm comparisons, in-game tests and visual reviews separately.

The [source map](src/README.md) records module provenance and the developer build procedure.

## AI disclosure

KOE uses AI-assisted code and tests alongside maintainer work. The legacy README recorded maintainer estimates of **39% for code** and **80% for tests** for its own snapshot. [Legacy disclosure](https://github.com/rockmeowstar/KSP_koe/blob/adf0611b024705dba462ace23c3a9582941cbb2e/README.md#ai-disclosure)

## License

Original KOE code is [MIT](LICENSE). The Deferred-derived lighting shaders and their combined plugin carry [GPL-3.0](GameData/KerbalOverEngineering/licenses/Deferred-GPL-3.0.txt). See [third-party notices](LICENSES.md) and [corresponding source](src/README.md).
