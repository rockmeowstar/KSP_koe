# KOE Retooled compatibility branch

Base release: KOE 0.17.3. This branch stages a separate payload for the community
KSP1Retooled runtime (KSP 1.13.x on Unity 6000.7). The retail release package
continues to use its original build.

[Feature validation and evidence](FEATURES.md) · [Flight measurements](MEASUREMENTS.md)

## Candidate installation

Extract the archive into a Windows KSP1Retooled RC41 install with Harmony
in `GameData/000_Harmony`. Replace the existing `GameData/KerbalOverEngineering`
directory when switching between KOE variants. Launch KSP normally. The
adapter loads integrations when their dependency assemblies are present.
The feature table records the current validation status.

The focused RC38 candidate targets game build `1.13.0.11072` on Windows
Direct3D 11. Its Parallax profile binds to that game's assembly and was
tested with Parallax Continued and the Retooled KSPTextureLoader 1.0.47.
It includes the managed Waterfall integration tested with Waterfall 0.11.0.
The RC38 skybox uses its six stock BC7 mip chains. RC41 uses its own BC6H
profile. Each package checks its game assembly identity before loading the
Parallax profile.

## Local build and validation

### Direct3D 11 rendering pilots

These pilots are disabled by default. Use one pilot per isolated run.
The rendering features require a reviewed Retooled build and the built-in
Direct3D 11 renderer.

| Pilot | Candidate build options | Environment variable |
| --- | --- | --- |
| Firefly native depth | `-Firefly`, `-FireflyAPI`, `-Harmony`, `-RetooledD3D11Pilot` | `KOE_RETOOLED_FIREFLY_NATIVE_DEPTH=1` |
| Stock point-light batching | `-RetooledPointLightsPilot`, `-RetooledD3D11Pilot` | `KOE_RETOOLED_POINT_LIGHTS=1` |
| Stock shadow batching | `-RetooledShadowPilot` | `KOE_RETOOLED_SHADOW_BATCH=1` |
| Constant-buffer upload audit | `-RetooledUniformAudit`, `-RetooledD3D11Pilot` | `KOE_RETOOLED_UNIFORM_AUDIT=1` |

`rendering/Build-RetooledD3D11Pilot.ps1` builds the private native payload.
Use `-Shadow` with `-Rustc` for the separate shadow adapter.
`FEATURES.md` records what the RC41 flight actually exercised.

- `Build-RetooledCandidate.ps1` creates an isolated GameData staging directory.
  Point `-Managed` at the official Retooled managed libraries. The residency,
  lifecycle, and optional Waterfall builds also need the corresponding Harmony
  reference. Waterfall needs its own DLL at build time.
- `gpu/Build-RetooledD3D11TextureCache.ps1` builds the independent exact-digest
  texture cache pilot. The candidate packaging switch accepts its output for
  isolated profiling.
- `BuildRetooledTextureCatalog.py` is a developer inspection utility. It verifies
  the complete payload digest for each texture and writes the Retooled byte
  ranges. The game uses the generated catalog.
- `AuditRetooledReferences.cs` resolves Unity and KSP references in the original
  package. Its results cover metadata; Unity callback timing, Harmony patches,
  native offsets, and optional dependencies need their own checks.
- `validation` contains the detector fixtures and scripts for the KSP Retooled
  Harness. The flight test preserves a 15-second physics window. The external
  sampler reads process working set, private bytes, and per-process dedicated and
  shared GPU bytes. The orbit test compares shader texture slots. The reload test
  uses the game save writer, upgrade pipeline, and loader.

## RC38 feedback trial

The reported Windows game build and Unity version matched the official RC38
patch. A 15-second flight with the same craft and launch profile measured 74.94 median FPS both ways and
56.04 versus 53.94 mean FPS (control and candidate). Working set was
4,695 versus 4,212 MiB and dedicated GPU memory was 3,723 versus 3,562 MiB.
These are single-run observations.

Parallax verified all 35 indexed stock texture payloads, prepared 176 distant
textures, and uploaded its exact BC7 cubemap in the main menu. Flight reused
that cubemap. Seven orbit checks preserved the shader and material slot
dimensions. The cold Kerbin transition reached 533 ms in the candidate versus
347 ms in the control.

Waterfall installed the managed material cleanup and numeric loop hooks.
The 73 FX modules produced increasing plume bounds at 1%, 25%, and 100%
throttle in the candidate. The Unity 6 native batch pilot also ran on RC38
with Waterfall 0.11.0. That test executed 59,055 native writes in 20,293
batches and preserved the increasing plume bounds across all three settings.

The flight camera settings matched across all recorded samples in this
fixture. The fixture used zero MSAA samples and had no TUFX or Deferred.
Flickering with the reporter's render stack still needs a targeted replay.

The later RC38 full-stack candidate enables the managed Cloud Pack, Firefly,
FreeIVA, CameraTools and PlanetShine integrations on the reviewed RC38
assembly. These integrations retain their dependency checks. The reviewed
ReStock adapter also runs before the Retooled DDS pipeline on RC38. In a
live test it excluded all 78 listed models and all 50 listed textures.
The same test entered IVA, toggled CameraTools, rendered volumetric clouds
and produced nonzero Firefly plasma. The PlanetShine patch bound, and
lighting parity remains a separate comparison.

## RC41 evidence

The official Windows RC41 patch reports game build 11103 and Unity 6000.7.0b11.
Live recognition requires both Retooled marker types and matching version
families. The detector passed seven fixtures. Retooled's managed KSPCF
placeholder has no external KSPCF entry point.

The original stock texture catalog had 35 stale offsets. The RC41 catalog
identified 35 new offsets with identical complete texture payloads. Scaled and
scenery residency, part DDS residency, and fallback atlases initialized in game.
Retooled's loader needs its native EntityId for texture restoration and the
stock normal-map flag when restoring part DDS textures.

The residency-04 trial rendered the same seven orbital material slot inventories
as the unmodified runtime. Its warmed, windowed 1280×720 launch had 345 parts
after clamp release, 75.06 median FPS, 69.61 mean FPS, 99.90% physics progress,
3,075 MiB working set, and 2,476 MiB dedicated GPU allocation. The corresponding
baseline had 75.06 median FPS, 70.32 mean FPS, 99.84% physics progress, 3,099 MiB
working set, and 2,696 MiB dedicated GPU allocation. These are single-run samples.

The first-render overlay hook installed on Retooled's post-render callback.
Retooled's existing portrait interval setting supplies full cadence. The flight UI cleanup
reported seven destroyed objects. The streaming save reader reported all three
loads handled. All reloads kept the vessel identity and 345 parts.

The same trial exposed a regression during instantaneous body transitions.
Jool's transition peaked at 186.7 ms against 26.7 ms for the control. Individual
gas texture restores took 54–120 ms. The residency-05 trial held those textures
resident and brought Jool's peak to 26.7 ms. Kerbin still peaked at 426.8 ms
against 240.0 ms for the control. The next variant retains the Kerbin city
and facility textures. The measured orbital material slot inventory matched
the control in both trials.

The residency-05 trace also recorded four successful first-render overlay
releases, 825 materials, 76 dormant PQS colliders, three orbit materials,
four alarm audio owners, and six inventories released. Its three stock
save reloads preserved the vessel and passed through the streaming reader.
These counts come from the in-game lifecycle hooks. The trial had one
KnowledgeBase exception during game shutdown and a lower flight mean than the
first control, so it still requires qualification.

The stock RC41 loader reported 906 DDS cache textures and no legacy DDS source
reads at boot. Retooled already has frame-keyed raycast synchronization on the
engine exhaust, surface FX, and deployment tracking paths. It also owns the
new conic solver, orbit render batching, and scheduled portrait rendering.

FAR ran after adding the fixture's TweakScale redistributable and using the
official Retooled KSPBurst variant. The force and voxel hooks installed.
One run each produced 74.91/74.89 median FPS, 53.13/48.78 mean FPS, and
3,465/3,264 MiB working set (control/candidate). The combined candidate
still needs independent force and voxel trials.

Waterfall loaded 73 effect modules. After splitting the managed hooks, the
control, cleanup-only, and numeric-only runs measured 74.93, 74.95, and
74.94 median FPS and 57.10, 57.22, and 61.61 mean FPS. The numeric
trial measured 2,715 MiB dedicated GPU allocation versus 2,805 MiB in the
control. Its total plume bounds increased at 1%, 25%, and 100% throttle
with 438 active renderers at each setting. The earlier combined run
showed a frame-time regression. The original native batch uses a Unity
2019 ABI. The opt-in RC41 pilot instead resolves the reviewed Unity 6
Mono internal call for `Material.SetFloatImpl_Injected`. It checks the player,
CoreModule and Mono digests and reads back a batch probe before patching
Waterfall. The flight exercised 67,158 native writes with the same 73
modules and renderer counts as the managed control. Build staging takes
`-WaterfallNativeBatchPilot` with the Windows x64 DLL. The test process
enables it with `KOE_RETOOLED_WATERFALL_NATIVE_BATCH=1`.

The ReStock gate ran before Retooled captured the import lists. In the
ReStock control, 78 replaced model URLs and 50 replaced texture URLs
were still present. The candidate removed them all. Dedicated GPU
allocation changed from 3,461 to 2,822 MiB, working set from 3,306 to
3,305 MiB, and median FPS from 74.95 to 74.96. Each configuration was
sampled once.

Firefly 1.0.6 produced plasma on the test craft. The first port called
Unity material getters on properties declared as uniforms and triggered
runtime errors. The current candidate observes the writes to those
uniforms instead. The same plasma scenario produced zero uniform-read
errors with the zero-effect, envelope, trail, and cleanup hooks active.
The Unity 2019 native depth patch is separate from the managed port.

Parallax uses the original archives on Retooled. A conversion experiment
increased startup from 18.49 to 48.79 seconds. Using the original
archives returned it to 19.34 seconds. The RAM regression persisted with
the original archives and with the Parallax payload disabled. Native
memory sampling identified two private allocations of 3,184,508,928 bytes
each in the main menu. They also persisted with the generated cache moved
outside GameData. Unity's own reserved-memory counter stayed at about
3.2 GiB in all three menu snapshots.

The same instance with only the KOE data files reproduced both allocations.
Kopernicus attempted to open seven of those `.bin` files as Unity bundles.
Changing only the private file extensions removed both allocations and the
seven load attempts. Main-menu private commit was 7,251 MiB with the KOE
directory absent, 13,225 MiB with data only, and 7,316 MiB with the renamed
files. Retooled builds now use `.koepayload` for private assemblies and
`.koedata` for bundle recipes. The generated Parallax cache lives in the
game root's PluginData directory.

The initial combined managed trial regressed physics and frame time. Its
individual modules require separate parity and performance checks. The original
Unity 2019 native recipes need separate retargeting or an equivalent supported
Unity 6 path. The build script treats the managed list as explicit test selection.
