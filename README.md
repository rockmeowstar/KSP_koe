# Kerbal OverEngineering

<p align="center">
  <img src="docs/benchmarks/0.17.3/overview.png" alt="KOE 0.17.3 benchmark summary comparing stock 720p and the full 1440p graphics stack with and without KOE" width="100%">
</p>

<p align="center">
  <a href="https://github.com/rockmeowstar/KSP_koe/releases/tag/0.17.6">Release 0.17.6</a>
  <img src="docs/badges/ksp.png" height="20" alt="KSP 1.12.5">
  <img src="docs/badges/platform.png" height="20" alt="Windows x64">
  <a href="#tests-and-completed-checks"><img src="docs/badges/release-checks.png" height="20" alt="Release checks passed for a clean install and an upgrade"></a>
</p>

<p align="center">
  <a href="https://github.com/rockmeowstar/KSP_koe/releases/download/0.17.6/KerbalOverEngineering-0.17.6.zip">Download 0.17.6</a> ·
  <a href="https://spacedock.info/mod/4787/KerbalOverengineering%20%28KOE%29">SpaceDock / CKAN</a> ·
  <a href="https://forum.kerbalspaceprogram.com/topic/232077-1125-kerbaloverengineering-koe-performance-optimization-for-ksp-and-its-mods/">Forum</a> ·
  <a href="https://github.com/rockmeowstar/KSP_koe/issues">Report an issue</a>
</p>

KOE improves loading, resource use and flight performance in Kerbal Space Program. The **0.17** series brings the StockOverEngineering work into KOE, with grouped in-game options and optional integrations for popular mods.

**0.17.6** restores the native module used by cloud and planetary ring texture optimizations on **KSP 1.12.5**. The runtime router now makes the packaged module available at the path both optimizations use.

**0.17.5** adds a startup guard for BurstPQS on **KSP 1.12.5**. When both mods are installed, KOE keeps its own terrain optimizations active and disables BurstPQS and its adapters for that session to avoid the terrain initialization conflict.

One ZIP supports **KSP 1.12.5** and **KSP1Retooled 1.13 on Unity 6000.7**. KOE detects the game runtime at startup and loads the matching set of plugins. Retooled uses its own build, verified on RC41.

**0.17.3** includes the qualified stock and resource fixes, the ReStock asset exclusions, and the Firefly 1.0.6 integration. ReStock's loader excludes 78 superseded stock models and 50 associated textures, subject to its whitelist. Firefly reuses compatible draw resources and releases its buffers with the effect. Stock atmospheric trail cameras are retired while Firefly owns that effect. [Release notes](https://github.com/rockmeowstar/KSP_koe/releases/tag/0.17.3)

## Install

1. Close KSP. Install [HarmonyKSP](https://github.com/KSPModdingLibs/HarmonyKSP) and [ModuleManager](https://ksp.sarbian.com/jenkins/job/ModuleManager/).
2. Download [KerbalOverEngineering-0.17.6.zip](https://github.com/rockmeowstar/KSP_koe/releases/download/0.17.6/KerbalOverEngineering-0.17.6.zip) and extract it into the KSP installation directory. The mod folder is `GameData/KerbalOverEngineering`.
3. Start KSP normally. Open the KOE toolbar menu to configure the available categories, then save and restart KSP to apply changes.

**Upgrading.** Move the existing `GameData/KerbalOverEngineering` folder outside `GameData` before extracting. Copy its `PluginData/options.cfg` into the new folder to retain your settings. Also move any separate `GameData/StockOverEngineering` installation outside `GameData`.

The release targets Windows x64 and was checked with KSP **1.12.5.3190** and KSP1Retooled **RC41 (1.13.0.11103-pre)** on Direct3D 11. ReStock, KSPCommunityFixes, Firefly and the other supported mods are installed separately. KOE checks the interfaces and resources each integration uses and falls back to the original path when a check fails. Some Retooled features require a reviewed build of the game or the dependency.

## What is optimized?

| Area | Examples in 0.17.3 |
| --- | --- |
| **Stock physics, parts and resources** | Reduces repeated drag, lift and thermal work, speeds up resource and delta-v lookups, and simplifies part and module access |
| **Stock loading, memory and terrain** | Optimizes supported DDS, PNG and DLC loading paths, reuses terrain and map data, and releases unused resources at scene changes |
| **Save & Load and Fast Portraits** | Reduces temporary allocations while reading stock-format saves. Unlocks portrait rendering and shortens the transition from static to the live portrait |
| **ReStock and KSPCommunityFixes** | Uses ReStock's stock-asset blacklist. Integrates with KSPCF's DLC preparation and supported texture-memory paths |
| **FAR** | Reduces voxel-pool overhead and repeated aerodynamic and drag-cube calculations on compatible installs |
| **Parallax Continued** | Keeps distant views ready, preserves detailed terrain near the surface and manages texture and scatter lifetimes |
| **Firefly and Waterfall** | Reuses Firefly draw resources and suppresses unused stock trails. Batches Waterfall plume updates and releases materials when flight unloads |
| **EVE, Volumetrics, Scatterer and Deferred** | Improves selected texture, cloud and shader paths. Includes wet-tree and horizon-seam fixes and cleanup for selected render resources |
| **Other integrations** | FreeIVA renderer and hatch refresh work, CameraTools toolbar lifetime, and PlanetShine reflected lighting |

The menu groups features by the base game or the mod they affect. Browse [the settings categories](src/settings-and-integrations/OptionsWindow.cs) and [component sources](src/README.md).

## Measured performance

### 0.17.4 Retooled payload

On RC41 at 2560×1440 with full-resolution textures, the test ran one 15-second window at each of 17 orbital checkpoints per configuration. Both used FAR, ReStock, Parallax Continued, Waterfall, Firefly, Deferred and volumetric clouds. Volumetric clouds rendered in both runs.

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

[Stock 720p chart](docs/benchmarks/0.17.3/01-stock-vs-koe-720.png) · [Full stack 1440p chart](docs/benchmarks/0.17.3/02-full-stack-vs-koe-1440.png) · [ReStock 1080p chart](docs/benchmarks/0.17.3/03-restock-four-cases.png) · [Low 720p memory chart](docs/benchmarks/0.17.3/04-low-memory-limits.png) · [Checkpoint data](docs/benchmarks/0.17.3/measurements.csv)

### Historical comparisons

The legacy README preserves the full-cycle comparisons, per-release graphs, test details and original limitations for 0.15.x and 0.16.x. Its 0.15.8 heavy-craft pair recorded **12.79 → 21.70 FPS** in powered flight and **73.45 → 67.45 seconds** total loading time. Those results use the legacy workload and cache protocol. [Historical measurements](https://github.com/rockmeowstar/KSP_koe/blob/adf0611b024705dba462ace23c3a9582941cbb2e/README.md#measured-performance) · [Legacy release notes](https://github.com/rockmeowstar/KSP_koe/blob/adf0611b024705dba462ace23c3a9582941cbb2e/RELEASE_NOTES.md)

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
