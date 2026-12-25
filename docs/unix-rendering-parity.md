# KOE 0.18.4 Unix rendering checks

## Release archive

Use the [Linux launcher guide](../GameData/KerbalOverEngineering/Linux-Launch.md)
for 0.18.4. The candidate numbers below identify earlier experiments. The
release archive adds the launcher, Linux menu switches, version metadata,
runtime indexes and installation notes over r24. The extracted ZIP ran on
the isolated stock Unity player with both switches configured in options.cfg.
The player reported Zink, 48 plugins, 583 warm hits and no rejected icons.
The 353-part craft reached the 60-frame flight capture with 1,380 successful
projection checks. The test supplied settings directly and did not automate
clicks on the two toggles. The earlier Retooled payloads were carried over
from the r11 Unix baseline. No Retooled run was made for this release.

## Docker player checks, 25 December 2026

The local r10 archive has 794 ZIP entries. All 701 runtime manifest rows verified after extraction. This is a side-branch candidate for testing. The published 0.18.3 archive is the input to the candidate packer.

The stand used an isolated Linux x64 Unity 2019.4.18f1 player with Mesa llvmpipe and Xvfb at 1280Г—720. The player, UnityPlayer and Mono matched the Linux 1.12.5 checksums. Local Windows stock data supplied the game assemblies and content. A fixture-only firstpass copy selected the game's no-device SpaceNavigator implementation because the Windows COM device constructor aborts Linux Mono even in the control. The original installation was mounted read-only. This setup exercises Linux native loading and managed platform selection. It cannot validate the whole native Linux distribution or physical GPU performance.

| Check | Observation |
| --- | --- |
| OpenGL startup | The previous libraries exported C++ runtime symbols and the player aborted in the Mesa LLVM compiler. The isolated exports passed the menu, pad and flight checks. Check the **packaged** libraries with `sh tools/Test-LinuxRenderingExports.sh <PluginData/Native>` to catch regressions from manual builds. |
| Vulkan launcher | A Vulkan loader was present but the local player data had no Vulkan shader set. Forcing the API failed during engine initialization. The launcher now lets the player select a supported renderer. Use `-force-vulkan` explicitly only with compatible player builds. The KSP smoke run fell back to OpenGL. |
| Vulkan rendering | A separate Linux Unity 6 test player rendered the same grid in plain Vulkan, layer-only Vulkan, optimized Vulkan and adapted OpenGL. All 307,200 RGBA pixels agreed. The layer observed no duplicate binds in this particular scene. It provides an integration check, not a frame-rate measurement. |
| Stock thermal projection | Linux loaded the paired features and the Unix SIMD module. The native projection passed 1,412 explicit reference comparisons at the pad and 1,380 after a diagnostic velocity change to Mach 2.07. The stock launch had no organic projection hits in the sampled interval. |
| macOS | The universal dylib's Intel and Apple Silicon kernels passed both player capture sets in ABI emulation. Metal graphics, app signing policy and the live Apple player still require a Mac. |
| Retooled | The Windows game assemblies called GetCurrentThread and GetFileInformationByHandle on Linux before the KOE router ran. A control without KOE reproduced the problem. Using the verified Linux native module and asset loader resolved the file call. The Windows load profiler still stopped at the thread API. Full Retooled scene coverage needs native game assemblies. |

### Stock and visual paths

The stock smoke vessel had 353 parts at load. During a separate high-speed test the harness staged the vessel and injected a 750 m/s vertical velocity after liftoff. The capture shows 345 remaining parts and Mach 2.07. Treat this as a synthetic condition. The user save was copied into the disposable filesystem. The harness never writes the source save.

The modded stand mounted Harmony, ModuleManager and the following directories from the visual stand: EnvironmentalVisualEnhancements B9PartSwitch Scatterer StockScattererConfigs Shabby zzz_Deferred Waterfall StockWaterfallEffects. The original horizon classifier expected one of four compiler layouts. The player supplied a fifth shader with a different output register, different angle registers and no trailing line feed. Unity also removed the last LF from both approved EVE programs. Only the scratch copy gains the missing LF before digest comparison. Unknown bodies retain their original byte spans. The new layout has its own exact signature.

The modded player's horizon counter moved from zero to one. The stand separately exercised the loaded wet-surface material's three passes on a small temporary render target. Both wet variants applied. This confirms that the adapter can replace the requested programs. It does not evaluate weather appearance or every camera angle. Six reference programs and the new live horizon variant compiled under Mesa both with and without their final LF. Changed and disabled sources passed through. The test also checks output from direct GL procedure resolution.

For the offline CPU check the captured 1,380 projections were replayed through the Linux Unity Mono host. In 50 alternating pairs of 20 passes the scalar C# reference took a median of 457.78 ns per projection and the managed-to-native SIMD route took 57.63 ns. The median paired ratio was 7.93. Each comparison includes the managed-to-native call. This ratio describes one kernel against a scalar reference. An in-game FPS change cannot be inferred because the direct stock gameplay counter was zero in the sampled interval.

The modded run without KOE and the r10 run both captured the 353-part vehicle. Both kept the same dark tank appearance on this software-rendered Deferred stack. Neither logged a managed exception before the flight capture. Both reported a CrewHatchController UI exception during direct application shutdown. Four add-on binding errors and the missing audio device were also visible on the stand. The graphics scene uses a disposable user profile without sound.

### OpenGL candidate r11

The r11 ZIP replaces only the Linux OpenGL shared object and the universal macOS OpenGL library in r10. The adapter checks the possible body length before reserving a string. If the marker or terminator crosses a fragment boundary, it defers to the original full check. Digest verification and the trial compilation remain mandatory.

The seven reference programs compiled both with and without a trailing LF, with a single span, with the input split in half, with the camera declaration split and with the closing character split. The tests also rejected equal-length edits. On the deliberately mismatched inputs (one extra space, one and two spans per program), the collector copied 775,474 bytes in 14 copies before the change and zero afterwards. These are avoided temporary source bytes in a synthetic test. They do not measure peak RAM.

The isolated Linux 1.12.5 player reached Kerbin flight with 353 parts from the extracted r11 archive, with 2 wet replacements, 1 horizon replacement and 3 explicit wet passes. The 701 runtime hashes and ELF export lists passed. The shutdown-only CrewHatchController exception was still present. ZIP SHA-256: `6501b06f63239350febda3d720262a269e439f55d4e83b25e1899e6f59ffcba6`.

### Firefly depth validation on Linux

The disposable scene uses stock 1.12.5, ModuleManager, Harmony, Firefly and FireflyAPI. Keep both Firefly directories present. Reject a test if the loader reports a missing dependency or if the Firefly binary or shader bundle differs from the fingerprints in `src/firefly/FireflyIdleFix.cs`. Use the 353-part save and the impulse from the stock fixture. With `KOE_OFFLINE_FIREFLY=1`, wait for mission time above six seconds and supersonic flight. Read the loaded vessel count separately. The first test with clamps still loaded at MET 2.04 had nine cameras and stayed on the original path. An isolated test after the debris unloaded had one camera on one loaded vessel at MET 6.04, Mach 2.075 and altitude 4,095 m.

The ordinary Unix opt-in (`KOE_UNIX_FIREFLY_DEPTH=1`) rejected the stock flag's KSP/Alpha/Cutoff shader. Reusing one hierarchy query list avoids an array for each part. Trying the previously rejecting renderer first still reads the live owner, layer, enabled state, materials and shader. With `KOE_OFFLINE_FIREFLY_REPLAY=1` the fixture checks the renderer set and owners and alternates the original order with the current one, restoring both arrays after the test. Only the eligibility call is timed. The ordinary lighting path must still run when this returns false.

For the optional depth oracle, compile `tools/fixtures/UnixDepthOracle.cpp` as a shared library with C++17, PIC and libGL, then copy `libKoeOfflineDepth.so` into the disposable Linux player's Plugins directory. The library is only for the OpenGL 4.5 diagnostic when Unity lacks asynchronous readback. Compile the same file with `tools/Test-UnixDepthOracle.cpp` and link libGL and libEGL with assertions on. Mesa surfaceless passed all 1,536 depth values on both texture and framebuffer routes. Set `KOE_OFFLINE_FIREFLY_DEPTH_ORACLE=1` alongside the replay flags. Capture a separate forward camera with the source matrices and target descriptor, with original lighting, then reduced lighting, then original lighting again. Non-uniform data, zero reference drift, a real change to the pixel light budget and zero changed bytes are required. A skipped or failed readback is inconclusive. This fixture adds synchronous GPU reads and must stay out of a normal performance run and release ZIP.

On KSP 1.12.5 with Unity 2019.4.18f1 and the Firefly 1.0.6 gate, the extended material path additionally requires `KOE_UNIX_FIREFLY_STOCK=1` and a restored pixel light count of one. Both environment variables are off by default. The extra stock checks apply only to Linux OpenGL Core. Linux Vulkan, macOS and unreviewed materials retain the previous behavior. Extra materials require matching live shader objects, including shader support. The Standard shader is confined to the observed particle owners. Test code stays in the fixture. Never deploy the oracle to the main installation.

The 512?512 depth oracle on Linux llvmpipe collected 1,048,576 bytes per image, with 148,147 bytes differing from the first byte. Reference drift and change after removing one pixel light and demoting one forced light both measured zero. A single render of a cloned camera cannot establish arbitrary weather or third-party shader compatibility.

| Run | First unsupported material | Real camera passes optimized at 6.04 s | Eligibility replay, original / reordered ?s |
| --- | --- | ---: | ---: |
| r15 | Flag cutout | 0 | 2.290 / 1.655 |
| r16 | Legacy particle additive | 0 | 37.360 / 1.985 |
| r17 | Standard on SparksBurst | 0 | 37.775 / 1.700 |
| r18 | Unreviewed Standard exhaust owner | 0 | 45.145 / 1.970 |
| r19 | None | 53 | 426.385 / 395.490 |

The active camera takes the full eligibility scan. The comparison within each row uses 20 pairs on the same 1,097 renderers. Rows represent different decisions and cannot be used to calculate a frame-rate gain. Three more natural renders occurred before r19 shut down. One exception in Part.OnDestroy after the screenshot affected the r15 and r16 teardown; count shutdown issues separately and do not claim a fully clean exit. The camera replay and depth capture are independent observations.

Use `python tools/Test-UnixFireflyFlight.py <run> fallback` for r15?r18. Use `active` for r19. An independent `guard` run with `KOE_OFFLINE_FIREFLY_GUARDS=1` temporarily adds an unrelated mesh owner sharing the same Standard particle material to the private diagnostic renderer list. It checks rejection, disable, reactivation and restoration without rendering the probe object. Do not count that run as a second depth capture.

#### Boundary and process results

Candidate r20 contains the per-owner check. Linux OpenGL stock experimentation requires all of the following: both opt-ins above, the original supported game and Firefly fingerprints, an audited Unity version, one pixel light, a single loaded vessel, its registered mono Forward depth target on mask 1, and eligible active materials. The extra Standard check matches the exact supported stock shader, a ParticleSystemRenderer and either SparksBurst or fx_exhaustFlame_blue_small(Clone). Even a shared material object is checked per owner. The renderer that most recently rejected the optimization moves to the front of the test order. No unsupported state is recorded as permanently rejected.

The guard run completed with 53 ordinary optimized renders before capture, 56 total by exit. An unrelated enabled MeshRenderer with the same Standard material forced the original lighting, disabling the mesh made the camera eligible and reactivation forced the original path again. The pixel-light setting returned to one. r19 performed the same number of real optimized renders and supplied the A/B/A capture. Its CPU eligibility cost was 395.49 ?s averaged over 20 replays. r20 took 409.495 ?s on its active coverage check. These are separate runs. The r20 guard probes did not repeat the native depth readback. Both r19 and r20 had zero logged managed exceptions through shutdown.

| Player | Peak process RSS MiB | Median flight RSS MiB | Process CPU % of one core |
| --- | ---: | ---: | ---: |
| r15 stock flag fallback | 3338.00 | 3145.67 | 224.2 |
| r16 particle fallback | 3336.99 | 3128.30 | 224.9 |
| r17 Standard fallback | 3333.41 | 3108.98 | 222.8 |
| r18 shared shader fallback | 3333.89 | 3129.98 | 222.2 |
| r19 depth active with readback | 3332.38 | 3106.36 | 212.0 |
| r20 depth active with owner test | 3334.87 | 3117.14 | 212.4 |

Read VmHWM, VmRSS and the player CPU ticks in /proc every two seconds. Use the high water mark observed during the capture, the median resident size in the flight interval excluding three seconds at each boundary, and the user plus system ticks over the instrumented process interval at 100 Hz. Software rendering runs on CPU. There is no physical VRAM measurement here. Treat small process differences as noise. The replay and probes add work at the end of the flight. Two independent flights can differ in exhaust particles, clock and crew animation. Compare the A/B/A depth reads for optical equivalence at the sampled instant.

### Replaying the checks

For a graphics-only test, copy `tools/fixtures/UnixGraphicsScene.cs` into an empty Unity project with Linux Mono support. Run the batch editor entry point `BuildUnixGraphicsScene.Build`, put the staged KOE GameData beside the disposable player and use `tools/fixtures/Test-UnixGraphicsPlayer.sh` under X11. The test selects device 0 explicitly for software Vulkan. Its output checker requires Pillow. This fixture stays outside the mod ZIP.

For the KSP scene test compile `tools/fixtures/UnixKspSceneSmoke.cs` against the stand's game and Unity assemblies. Install it only in the isolated copy. Set `KOE_OFFLINE_STAND_LOG` to a fresh writable directory. The probe captures the menu and exits. To enter flight, provide a disposable single-vessel save at `saves/KoeUnixSmoke/persistent.sfs` and set `KOE_OFFLINE_STAND_FLIGHT=1`. If EVE is installed, `KOE_OFFLINE_STAND_WET=1` requests the wet-surface material probe. The optional `KOE_OFFLINE_STAND_LAUNCH=1` activates the next stage. Adding `KOE_OFFLINE_STAND_MACH=1` requests a 750 m/s upward velocity on that test vessel. Inspect the recorded speed and Mach value before classifying the result.

Set `KOE_OFFLINE_STAND_CORNERS=1` to replay four axes per live part using independent bounds objects. The first pass uses the stock implementation and validates the shadow calculation. The second uses the SIMD kernel. The application count logged before both passes is the gameplay diagnostic. Build `tools/fixtures/UnixOcclusionTest.cpp` with C++17, assertions and `-ffp-contract=off` and pass the resulting executable `corners.bin`. On MSVC use `/arch:AVX2 /fp:strict`. For a universal macOS library, use `python3 tools/fixtures/Test-MacOcclusion.py libKoeOcclusionProject.dylib corners.bin` with Unicorn 2. The emulation checks the leaf function and both output layouts, with a test stack guard. No Apple OS or graphics services run in this test.

The candidate extends the retail 1.12.5 and Retooled 1.13 stable lanes. The release archive and the reviewed Retooled RC payload are preserved. The experiments use isolated managed-runtime hosts, Unity's batch shader compiler, and Mesa software rendering.

The r6 archive below is retained as the pre-player baseline. The current candidate also includes native Linux and macOS occlusion kernels and isolated ELF exports.

## Compatibility

| Optimization or fix | Linux | macOS |
| --- | --- | --- |
| EVE compressed texture lifetime, stock texture residency, Parallax distant mips | Unity texture API with exact source and format checks | The same path with macOS bundle resolution and Metal texture capabilities |
| Stock loading budgets for PNG, DDS and terrain noise | Available RAM from `/proc/meminfo`, bounded by cgroup memory limits and pressure thresholds | Physical bytes and page counts from Darwin `sysctl`. The calculations were tested with both Intel and Apple Silicon page sizes |
| Vertex binding reuse | Optional Vulkan layer, verified command recording and rendered pixels | A cross-compiled prototype caches calls through the public Metal render encoder API. Unity integration remains open |
| EVE Wet Trees | Two reviewed OpenGL fragments compiled through Unity-style dynamic lookups | The OpenGL adapter is built for Intel and Apple Silicon. A Metal version needs compatible EVE shaders |
| Scatterer Horizon Seam | Five reviewed OpenGL fragments compiled through Unity-style dynamic lookups | The OpenGL adapter is built for Intel and Apple Silicon. A Metal version needs compatible Scatterer shaders |
| Firefly depth camera | Experimental managed Forward-camera path, opt-in with `KOE_UNIX_FIREFLY_DEPTH=1` | Same managed path where the renderer and the effect shaders are available |
| SPVE ring texture tiles | OpenGL and Vulkan player readbacks after retiring the private source, with guarded material ownership | Metal compilation only. The mod loader and shader must still be integrated on all APIs |
| Waterfall | Managed effects and material lifetime paths. Optional native batching for the pinned Retooled stable Mono material setter | Same managed behavior and optional native batching, cross-compiled for Intel and Apple Silicon |
| Point-light and shadow draw batching | Both D3D11 point-light variants matched their serial shaders in an OpenGL raster test and built native Vulkan pipelines. The shadow packer and portable depth shader also passed. Production integration still requires Unity draw-state tracking | Unity compiled a Metal shadow prototype and both stages of both translated point-light variants. Both production integrations still require Unity draw-state tracking |
| Small shader constant updates | Optional Vulkan push-constant duplicate removal up to 128 bytes. Storage and mapped buffer updates still need their own path | The prototype also deduplicates inlined vertex and fragment arguments up to 128 bytes |
| Stock part thumbnails | Opt-in managed warm replay of the stock BC3 output before decoding, tested on OpenGL | Same opt-in path on a compatible player when DXT5 is supported. Needs a physical Mac |
| Native Unity encoder, D3D11 startup texture cache, Potato driver trim and launcher | The portable residency paths apply where eligible. These native paths remain Windows-specific | The portable residency paths apply where eligible. These native paths remain Windows-specific |

The installed EVE, Firefly and Deferred shader bundles contain D3D11 and OpenGL programs. The installed Scatterer bundles provide D3D11 and OpenGL separately. Kopernicus has Vulkan and Metal programs in its corresponding platform bundles. The Retooled maintainers document the effect of missing Metal shaders on visual mods. [Retooled mod support](https://github.com/KSP1Retooled/#mod-support)

## Offline measurements

| Check | Result |
| --- | ---: |
| Windows routing, archive and memory mapping checks | 4,195 passed in .NET and Unity Mono |
| Linux routing, archive and memory mapping checks | 4,190 passed in .NET and Unity Mono |
| Windows-only data skipped during Unix staging | 2.207 MiB in the stock lane and 1.913 MiB in Retooled stable |
| Cold staging and warm repair of the complete ZIP | Stock 48 and Retooled stable 11 selected plugins under each Unix route. Windows simulation selected 53 and 13. All six cases repaired the intentionally corrupted DLL |
| Stock loader budgets in a real Unity Mono Linux process with a 768 MiB cgroup limit | Reservation caps of 24 MiB for PNG, 6 MiB for DDS and 6 MiB for PQS |
| Parallax preflight reads avoided for the default profile | 20.18 MiB of rewritten-block checks. Each emitted mip still has its own exact digest check. |
| Vulkan repeated binds, median of 15 runs with counters disabled | 18.950 to 1.015 ms |
| Vulkan binds with half of the commands redundant, same sample count | 19.987 to 10.511 ms |
| Vulkan binds with changing offsets, same sample count | 18.968 to 19.901 ms |
| Vulkan offscreen raster | 64 exact RGBA pixels across two vertex buffer offsets and two push-constant values. Seven redundant updates removed from twelve, including overlapping ranges |
| OpenGL shader admission | Six reviewed variants compiled. Disabled options and modified sources were forwarded unchanged. |
| Linux Retooled Waterfall ABI probe | Exact ordered writes in Unity Mono. The synthetic 320,000-write case took 0.80 ms through the fixture's managed path and 0.34 ms through the batch |
| Metal command-state replay | 1,000,000 matching operations on x64 and emulated ARM64. Omitted calls rose from 27,663 to 27,888 and state fell from 1,328 to 1,312 bytes per encoder |
| Translated point-light shaders | For each of the two variants, 12 draws grouped into one with a 64 KiB uniform bank or two with a 16 KiB bank. Both produced 2,560 identical RGBA pixels including 1,728 illuminated pixels in OpenGL 4.1. |
| Native Vulkan point-light pipelines | The serial, 16 KiB and 64 KiB pipelines for both variants passed Khronos validation. The restricted route selected the serial and 16 KiB variants for both shaders. |
| Portable shadow depth replay | 24 draws grouped into one, 27,648 identical depth pixels and 12,052 covered pixels in Mesa. All seven existing Rust packet tests passed. |
| Native Vulkan shadow pipelines | Both translations of the D3D11 shadow shader passed Khronos validation. The regular bank holds 585 objects at 65,520 bytes. The compact bank holds 146 at 16,352 bytes. |
| Unity Metal compilation of translated point lights | Four nonempty stage binaries for the compact bank and a 20,479-byte Metal AssetBundle containing both shaders. The shader translation keeps Unity's texture-sampler pairing separate from the original register numbers. [Unity sampler conventions](https://docs.unity3d.com/Manual/SL-SamplerStates.html) |

The Vulkan runs record 200,000 synthetic binding commands using Mesa llvmpipe. The GL binding-cache experiment took about 97 ms for a million redundant commands versus about 4 ms through Mesa directly, so that experiment ended. The OpenGL shader-build fixtures use the 4.1 core profile and exercise direct `dlsym` and EGL procedure queries. The next qualification requires in-game FPS, RAM and VRAM measurements.

| SPVE ring | RGBA8 mips in the fixture | Atlas plus page table | Space saved |
| --- | ---: | ---: | ---: |
| Dres | 68.472 MiB | 1.450 MiB | 97.88% |
| Jool | 68.472 MiB | 0.896 MiB | 98.69% |

Each ring passed over 22 million exact texel comparisons, including tile borders. The Mesa trilinear comparisons checked 107,520 channels per ring and color space. The largest difference was 0.003763 in linear sampling and 0.000025 with an sRGB texture. The atlas uses the driver's LOD query with the original texel footprint. It remains a separate prototype. A ring material and every consumer of its texture, including shadow renderers, must agree on the texture representation before KOE can release the original texture.

### Vulkan push ranges, r12

The optional layer tracks initialized four-byte words in a 128-byte region per active command buffer. The cache uses 152 bytes on x64. It forgets the range on changes to stage mask, layout or layout generation. Unknown or out-of-range updates bypass the cache and clear the mask. This change applies only to vkCmdPushConstants.

Mesa llvmpipe, ten measured pairs per workload following one discarded warm-up pair, alternating the order of r11 and r12. Each process recorded 200,000 four-byte writes. The 64-pixel raster oracle checked the two subsequent draws in each run. The recording delta samples Linux VmRSS immediately before and after recording, without GPU submission in the measured window.

| Pattern | r11 median ms | r12 median ms | r11 median RSS growth KiB | r12 median RSS growth KiB |
| --- | ---: | ---: | ---: | ---: |
| Same word and value | 1.305 | 1.316 | 0 | 0 |
| Alternating unchanged words | 16.154 | 1.397 | 37,440 | 0 |
| Value changes each call | 16.532 | 16.248 | 37,440 | 37,440 |

The extracted r12 layer also ran in the isolated Unity 6 Linux player with push filtering enabled. All 307,200 pixels matched plain Vulkan, layer-only Vulkan, vertex caching and OpenGL. In this 49-quad scene the layer observed 1,700 vertex binds, zero redundant binds and zero classic push commands. The alternating pattern above therefore has no demonstrated benefit for that scene. A renderer that streams data through a mapped uniform buffer requires different handling.

Use `tools/Measure-VulkanPushConstants.sh` with two layer directories and the fixture directory. The performance run disables counters. Separate validation runs checked all three streams with counters on and the Khronos validation layer. The independent per-word reference in `tools/Test-VulkanPushConstants.cpp` matched one million writes under ASan and UBSan. These numbers describe CPU command recording on a software driver. They exclude KSP FPS and hardware VRAM.

### Vulkan command buffer storage, r13

A diagnostic-only build of the Unity grid observed 1,693 ordinary vertex bindings. 1,043 ended at slot zero and the other 650 fit in slots 0 through 3. The same run contained 2,845 descriptor binds with dynamic offsets and no calls to vkCmdUpdateBuffer. Counting exact repeated descriptor sequences including offsets yielded zero for the tracked sequences. Mapping calls alone cannot identify shader payloads.

The shipping candidate keeps slots 0 through 3 inline. On the first wider bind the recording allocates a reusable bank for slots 4 through 31. Allocation failure invalidates cached state and forwards the original call. On x86-64 the inline cache went from 520 to 80 bytes. A recording using all slots can spend 16 bytes more than the old inline structure plus allocator bookkeeping. A million randomized comparisons with the original dense cache passed under ASan and UBSan. The extracted layer in the Linux Unity player returned all five matching frames and observed 1,702 vertex bindings without duplicates in push mode.

Set `KOE_TEST_RECORDINGS=1` in the Linux vertex fixture to allocate 4,096 extra Vulkan command buffers in one call, sample the process RSS increase, then free the buffers. Ten pairs per case with alternating order after one warm-up pair on llvmpipe gave these medians. Timings are for the subsequent 200,000 binds after freeing the extra buffers.

| Pattern | r12 RSS growth KiB | r13 RSS growth KiB | r12 ms | r13 ms |
| --- | ---: | ---: | ---: | ---: |
| Repeated | 25,760 | 24,000 | 1.028 | 1.003 |
| Mixed | 25,600 | 23,840 | 10.188 | 10.446 |
| Changing | 25,760 | 23,920 | 19.562 | 19.955 |

This stress case magnifies the memory cost of thousands of simultaneous command buffers. Actual savings scale with the number of command buffers owned by the game. The packaged layer remains optional.

## Candidate entry points

Use the ordinary launch for the managed texture paths. The optional OpenGL launcher requests OpenGL Core. The Linux Vulkan launcher registers the layer and lets Unity choose a supported API. OpenGL is the renderer to evaluate with the visual mod bundles inspected here. The Vulkan launcher is for stock or mod stacks with Vulkan-compatible shaders. It selects the layer only for that process. `KOE_VK_PUSH_CONSTANTS=1` enables the experimental push-constant path. `KOE_RETOOLED_WATERFALL_NATIVE_BATCH=1` enables the optional Waterfall batch for reviewed Retooled builds.

Run the wrappers with `sh GameData/KerbalOverEngineering/KoeUnixOpenGlLaunch.sh` or `sh GameData/KerbalOverEngineering/KoeLinuxVulkanLaunch.sh` from the game folder.

The Linux OpenGL adapter uses an ELF audit companion for Unity's direct symbol queries, in addition to its GL procedure wrappers. The OpenGL and Waterfall Linux binaries have no dynamic `libstdc++` dependency and import only glibc symbols through version 2.16. The Vulkan layer uses the GNU C++ runtime and the loader's dynamic TLS descriptors. The macOS OpenGL adapter needs a player that offers OpenGL Core and loads the interposer. The two Apple native slices were cross-compiled and inspected as Mach-O binaries. Their attachment to real Unity players remains to be tested. Unity's Metal compiler and build pipeline validated the atlas bundle without opening the player. [Unity shader variant compiler](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/ShaderData.Pass.CompileVariant.html)

The Metal prototype splits the same 128-byte payload per stage between two arguments of up to 64 bytes each. Larger writes through 128 bytes use the whole region. In the artificial alternating two-slot case only the first two of 10,000 writes needed dispatch. The old single-slot cache forwarded all 10,000. Run both `tools/Test-MetalRenderBindings.cpp` and `tools/Test-MetalDispatch.cpp` as separate C++17 programs. The second uses a mock Objective-C receiver and checks both stages, buffer replacement, invalidation and encoder lifetime. No Metal GPU timings are implied.

The Metal argument-cache prototype requires an owner for each render encoder. The owner must invalidate cached slots for offset, range, and resource mutations and invalidate both tables after indirect execution. It stays outside the installable ZIP until it is connected to a Unity render path. [Metal render command encoder](https://developer.apple.com/documentation/metal/MTLRenderCommandEncoder?language=objc)

The shadow experiment reuses `ShadowQueue.rs` and tests banked object transforms with synthetic geometry. The point-light fixture compares translated serial and instanced shaders using the existing 128-vector light records and five synthetic G-buffer textures. The smaller bank holds eight lights and fits the Vulkan 1.0 guaranteed uniform-buffer range. Build both profiles with `sh tools/Translate-DirectXShaders.sh OUTPUT_DIRECTORY` using vkd3d-compiler, SPIRV-Tools, and SPIRV-Cross. Both experiments stay outside the installable ZIP until Unity's real draw-state and replay boundaries can be qualified. [Vulkan required and roadmap limits](https://docs.vulkan.org/spec/latest/appendices/roadmap.html)

### Ring atlas ownership and sampling

The standalone Unity player now tests the compact sampler after its private source has
been destroyed and one frame has elapsed. Two materials share one lease. An unrelated
material, or a replaced atlas on either owner, vetoes the transfer before any sampler
is cleared. Disposal preserves bindings set later by another owner. Only the fixture
owns and destroys its source. KSPTextureLoader handles, material property blocks and
other non-material references must be checked separately before retiring any game asset.

| Original RGBA8 mip chain | Original bytes | Tiles + page bytes | OpenGL Core max error | Vulkan max error |
| --- | ---: | ---: | ---: | ---: |
| Dres ring | 71,797,840 | 1,520,256 | 1/255 | 1/255 |
| Jool ring | 71,797,840 | 939,648 | 1/255 | 1/255 |

These are logical GPU payloads, excluding driver alignment, staging allocations and
frame buffers. The two-channel linear page texture stores a 16-bit tile index as two
bytes. Both textures discard their CPU copies. The lab tested four scales per fixture
at 512 Г— 256 (1,048,576 pixels per API), with no channel outside tolerance. Linux
Unity 6 ran on Mesa llvmpipe in Docker. Metal vertex and fragment stages compiled
in the editor. The lease also compiled against the stock 1.12.5 managed assemblies.
The Unity 6 test shader is not a shipping Unity 2019 Kopernicus replacement.

For an isolated Unity project copy RingTileAtlas.cs, RingAtlasLease.cs and
RingTileSampling.hlsl from src/rendering/rings and RingReadback.shader and
RingPlayer.cs from tools/fixtures to Assets. Use BuildRingPlayer.Build with Linux
build support, set KOE_RING_FIXTURES to the directory with the two local
*.mips.gz files (little-endian level count, width, height and RGBA8 bytes per
level). Run the player sequentially with -force-glcore and -force-vulkan and
-logFile pointing to glcore.log and vulkan.log respectively. Check both logs
with `python tools/fixtures/verify-ring-player.py LOG_DIRECTORY`.

### Stock 1.12.5 part thumbnail replay

The Unix companion offers an opt-in warm path for the CPU PNG conversion in the
stock loading screen. Set `KOE_UNIX_PNG_CACHE=1` before launching the player.
It is disabled by default. The shipping Windows encoder and its DLL remain separate.
The stock path still handles normal maps, mips, flags and any file outside the
stock `Squad/Parts/@thumbs` directory. The accepted suffix is `_icon` plus an optional
digit and .png. The bank stores only the original readable 256 x 256 single-level
DXT5 outputs. It requires the reviewed coroutine, Unity 2019.4.18f1, DXT5 support,
the loading group, a little-endian Unix player and no conflicting loader patches.
The existing KOE PNG queue is supported.

A miss calls the stock decoder and compressor. The key comes from the bytes
returned by that request. A hit rechecks the current PNG contents, the record key
and the BC3 payload before creating a compressed texture and resuming stock Apply
and publication. Unity's content IDs are for change and corruption detection.
Keep the local bank private to the installation. Per player, API and color space,
the file is bounded at 96 MiB and closed at database completion. The cache in
`KerbalOverEngineering-cache/png-icons-v3` can be cleared with KSP closed.
An unreadable or truncated bank leaves loading to the original path. A damaged
payload bypasses only that record. The cache never rewrites game assets.

Measurements were taken in isolated, non-overlapping Docker runs on the hybrid
stock stand above, using the ordinary OpenGL Core launch. Three CPUs were available.
The reference is the same KOE candidate with replay disabled. Clock and CPU
samples end at the database event **before** the inventory scan. Menu times
include the scan. The working set and Mono values are snapshots at that event.
Texture memory is Unity's global estimate, not hardware VRAM.

| Cache state | Database s | Process CPU s | Menu s | RSS MiB | Used Mono MiB | Unity textures MiB |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Off A (r21) | 19.670 | 42.43 | 46.642 | 1569.95 | 80.21 | 1904.83 |
| Empty (r22) | 19.474 | 42.28 | 45.959 | 1561.27 | 80.46 | 1904.83 |
| Warm A (r22) | 12.983 | 27.79 | 39.682 | 1534.12 | 76.00 | 1904.83 |
| Off B (r22) | 19.278 | 41.98 | 45.999 | 1587.71 | 77.59 | 1904.83 |
| Warm B (r22) | 12.906 | 27.68 | 39.580 | 1664.34 | 196.60 | 1904.83 |

Two controls and two warm runs give a 33.5% lower median database time, 34.3%
lower process CPU time through that callback and 14.4% less time to menu.
The second warm snapshot used more managed memory. There is no demonstrated
RAM or VRAM reduction. The warm bank occupied 36,980,352 bytes for 564 distinct
images. All 583 eligible icons were replayed and the normal bounded queue started
244 requests instead of 807. Fresh loading already reused 19 identical sources.

For stand verification, compile `tools/fixtures/UnixPngAudit.cs` with the stock
references and /unsafe. Put it only on the isolated copy and set
`KOE_OFFLINE_STAND_LOG` to the smoke evidence directory. Use
`python tools/fixtures/check-png-replay.py CONTROL RUN --mode warm` and repeat
with `cold`, `disabled`, `damaged` and `fallback` for the other cases. The checker compares
a multiset of 807 stock PNG records (804 readable) including internal name, dimensions, mip count,
format, sampler, readability and readable pixel content IDs. Flip one payload byte
on a private bank copy for the damaged case and keep only its first 11 bytes on
another test copy for fallback. The player rejected the two references to the damaged
block, and a truncated bank ran all 807 requests through Unity. Both inventories
matched the control. A separate warm run reached flight with 353 parts, passed 1,380 projection checks
and captured Mach 2.073 on Kerbin. The observed process high-water mark through
capture was 3,293.46 MiB. The updated loading-policy guard (r23) also replayed all
583 icons with the same inventory. The Vulkan and Metal paths require their own
player verification.

#### Matched flight pair, r23

Same isolated payload on each run. The cache flag was off, then on with the prepared bank.
Each player ran the same staged launch with the one-time vertical impulse and stopped
after the flight capture. Each run reached Mach 2.073 with 353 parts, 60 sampled
flight frames and 1,380 matching projection checks. The raw texture inventory matched.
The PNG timing observer was present in both cases. No GL replay probe was attached.

| Cache | Database s | Process CPU to database s | Menu s | Peak RSS MiB | Flight RSS median MiB | Anonymous median MiB | Swap MiB | Flight CPU % |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Off | 19.526 | 42.26 | 46.064 | 3298.58 | 2941.09 | 2835.05 | 0 | 212.11 |
| Warm | 12.858 | 27.75 | 39.279 | 3295.93 | 2939.68 | 2833.45 | 0 | 212.46 |

The two measured process RSS peaks were about 2.65 MiB apart. This pair supports
faster loading. Flight CPU and memory are effectively flat within run-to-run noise.
Both database callbacks reported 1,997,356,939 texture bytes. Software rendering
charges graphics work to process CPU and memory. No hardware VRAM data was available.
The median covers the flight-ready to capture interval with two seconds omitted
at both boundaries. Run the read-only stand sampler
`sh tools/fixtures/sample-ksp-resources.sh` in the background just before the player.
Use `python tools/fixtures/check-ksp-resources.py RUN...` after exit on the
100 Hz Linux fixture. Preserve the original .tsv modification times. CPU is process
user plus system ticks as a percentage of one logical core.

### OpenGL shader vector uploads

A Linux Unity 2019.4.18f1 OpenGL Core trace of the stock 353-part flight used the
legacy vertex attribute API, not glBindVertexBuffer. In one sampled prefix there
were 570,259 attribute pointer definitions and no separate vertex-buffer binding
calls. Of 477,035 vector uploads, 113,019 would have looked identical based on
input arguments alone. That count is not safe to suppress.

The separate player proof in `tools/fixtures/GlUniformReplayProof.cpp` compared
every cache match with driver state. At the last 8,192-call reporting boundary
there were 483,328 calls, 112,204 candidates and **1,988 rejections**. Only
110,216 calls matched and were skipped. The player finished the pad and Mach 2
flight and passed all 1,380 projection checks. Both stand replay experiments
logged null references on shutdown after the flight capture. This is not clean-exit
evidence. No general OpenGL call filter is in the candidate. Use of the cheap
comparison is limited to a context and linked program where the caller owns
all uniform writes, including array aliases. Other owners must clear it first.

`tools/Test-OpenGlUniformReplay.cpp` checks one million mixed cases against an
independent reference including overlap, slot boundaries, signed zero and NaN
payloads. The cache uses 4,128 bytes. Build with C++17 and -O2.
`tools/Test-OpenGlUniformReplayDriver.cpp` adds a 4.1 core context via surfaceless
Mesa. Link -lEGL -lGL and use LIBGL_ALWAYS_SOFTWARE=1. The three 4,096-pixel
RGBA8 results matched exactly even with 252 unannounced external writes on
cached inputs. The checked path caught every one. The owned path explicitly
invalidates at each external write.

The diagnostic player fixture is intentionally outside GameData and the native
build. For the Linux offline stand only, build it with g++ -std=c++17 -O2 -shared
-fPIC and use that audit library only on the test process in place of the ordinary
OpenGL adapter. Its CPU timing includes synchronous queries and log output.
It counts API submissions and cannot measure the speed of an uninstrumented GPU.

The CPU reference also passed under AArch64 Linux QEMU. The driver test used
desktop OpenGL 4.1 on Linux. Below are median CPU milliseconds over 15 rounds
of 250,000 calls after three warmups. Each call stages four vec4s.

| Repetition | Original | Exclusive writer | Driver queries on matches |
| --- | ---: | ---: | ---: |
| 25% | 2.943 | 2.700 | 6.664 |
| Every call after first | 2.506 | 0.474 | 16.344 |
| No repetition | 3.248 | 3.644 | 3.763 |

The readback path costs more than the original on this driver, and the unguarded
path does extra work if every payload changes. No game-wide optimization is enabled
from this test. ARM64 execution of a CPU reference does not test the macOS driver.

### Portable shadow submissions on captured stock meshes

The Linux 1.12.5 stock player executed the Rust queue through its C ABI and
uploaded the resulting immutable Unity mesh. A separate isolated replay tested
the portable caster and the instance-index variant. Neither fixture changes
camera rendering or replaces the game's shadow queue.

| Test | Result |
| --- | --- |
| In-game offscreen material probe | 24 ordinary submissions versus four groups sharing four mesh identities. 6,373 covered pixels and zero differing RGBA values in the 384 x 384 output |
| Admission boundary | The original draws used 24 material instances. The proof used one private copy for both sides, with the same shader and pass. The renderer reported no named ShadowCaster pass. Real draws cannot be merged by shader alone |
| Stock capture | 18,235 vertices, 61,854 indices. Native queue to sealed mesh took 4,218 microseconds once, including the first call |
| Extra packed geometry | 510,580 vertex bytes and 247,416 index bytes versus 110,460 bytes of unique position/normal/16-bit triangle streams. Instancing reuses the original meshes |
| Linux Unity 6.0+ replay | 512 x 512 on software OpenGL Core and Vulkan. Serial, packed and instanced outputs were identical for all pixels including 10,132 covered ones. Overlapping test objects, state boundaries, capacity limits and transform-only refresh also passed |
| Metal compiler | All three shader variants produced nonempty vertex and fragment programs. No Apple GPU or macOS KSP draw was exercised |

The 24-draw reference, one merged bank and four instance groups recorded 2,204,
272 and 268 command bytes respectively in the standalone player. These are
command buffer sizes, not total GPU allocations. With the driver drained by a
one-pixel readback every eight passes, nine rotating rounds gave 13.84/14.02/14.09
ms for OpenGL and 14.87/14.66/14.65 ms for Vulkan in the identity replay.
The command submission reduction did not establish a real FPS win. Keep serial
dispatch for unreviewed passes and mutable geometry. Submit an instance set only
for shared meshes in a single explicitly owned, order-independent depth pass with
a retained instancing variant. The managed proof owns the commands. The native
bank requires its own shader, and the sealed mesh must outlive command execution.

For a repeat, use the isolated KSP scene smoke with UnixShadowCapture.cs, both
managed shadow classes, /unsafe and a local release build of the Rust queue. The
stock vessel trace stays in the stand. Run `tools/fixtures/stage-unity-shadow-bank.sh`
against an empty Unity 6000.6.5f1 fixture with Linux build support. Set Graphics
Settings instancing stripping to Keep All in the fixture. Auto mode removed the
instanced pass in the empty project and failed the pixel check on both APIs.
Run the printed build command, then set `KOE_SHADOW_FIXTURES` to the local directory
containing geometry.bin in the Linux player. Capture `glcore.log` and `vulkan.log`
in sequence. Check them with `python tools/fixtures/check-shadow-replay.py KSP_RUN PLAYER_RUN`.
Never distribute the stock trace or Unity player data with the plugin.

### Metal vertex arguments from a stock geometry capture

The command adapter now keeps one optional vertex-stage matrix block as well as
its original two short arguments per stage. It compares the entire caller payload.
Only writes above 128 bytes and up to 24 full 4 x 4 matrices are eligible. The
first eligible write allocates 1,552 bytes, including metadata. Smaller encoders
carry only the optional pointer. Slot changes, a buffer or short argument replacing
the same slot, table invalidation, and a fresh encoder require a new write.
Fragment updates cannot hit the vertex payload. Allocation failure forwards to
the driver. All encoder mutations still have to be owned by the caller.

The CPU receiver in tools/Test-MetalDispatch.cpp accepted the opaque pointer
and Objective-C selector argument order for both x86_64 and AArch64 under QEMU.
Pass the isolated geometry.bin trace as the only argument. It reads the 24 captured
matrices and skips the local vertex and index payloads. A synthetic loop repeated
the complete 1,536-byte packet 10,000 times with alternating stage writes.
The receiver observed one vertex upload for the stable block and forwarded a
single-bit change at the very end. The smaller cache still matched one million
mixed operations per architecture. x64 ASan and UBSan also completed the trace.
This artificial repetition rate is not a game workload or an Apple GPU measurement.

The two new macOS slices were cross-linked for macOS 10.15 x86_64 and 11.0 arm64
and combined. Both exported the five existing functions. The universal library
remains outside the player archive. Only an owner of the actual command encoder
can enable this suppression safely.

### Zink-backed flight, stock 1.12.5

An additional route uses the stock GL shaders through Mesa Zink. Unity reports
OpenGLCore, and Zink itself submits to Vulkan. The isolated player used Xvfb,
Mesa 22.3.6 and CPU Vulkan. This does not add native Vulkan shaders to KSP.
The diagnostic harness ran with the pre-existing launcher and an already
loaded KOE Vulkan layer. The native receiver confirmed one supported device.

The r24 stock vertex payload also recognizes the translation route when
`KOE_VK_ZINK=1` is explicitly requested, Linux reports OpenGLCore, the device
name identifies Zink, and the already loaded command layer confirms a reviewed
device. Ordinary GL, Vulkan and Windows retain their existing gates. The fixture
invoked Install and SetEnabled on the actual packaged payload before collecting
counts. This proves the backend, not a particular settings-window action. No
automatic driver switch, Vulkan override, or implicit system layer is installed.

| Flight | Vertex bindings examined | Redundant | Forwarded | Peak RSS MiB | Flight RSS median MiB | Process CPU % |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| r23 observe | 148605 | 153 | 148605 | 3641.68 | 3337.09 | 208.73 |
| r23 direct stand toggle | 148508 | 153 | 148355 | 3622.93 | 3372.18 | 208.52 |
| r24 managed adapter | 147722 | 152 | 147570 | 3631.34 | 3294.90 | 209.02 |

All captures reached the same 1,287.59 m, 721.41 m/s and Mach 2.0734 after the
stand's diagnostic impulse. Counts differ with actual frame counts. Only about
0.10% of the binding commands were redundant. No FPS improvement is established.
The frame evidence is not a bit-exact replay. No push-constant calls were observed
in this GL translation path. No physical GPU VRAM could be sampled.

For offline proof use the isolated profile sampler and the standalone
`tools/fixtures/UnixZinkReplay.cs` addon under the Unity 2019 stock references.
Check `glxinfo -B` for zink before the player starts. The control sets
`KOE_VK_BINDINGS_AUDIT=1` and `KOE_OFFLINE_ZINK_WRITES=0`.
The filtered case removes the audit flag, sets `KOE_VK_BINDINGS_COUNTERS=1`,
`KOE_VK_ZINK=1` and `KOE_OFFLINE_ZINK_WRITES=managed`. Both use the same
warm icon bank. Preserve log, capture and .tsv files and run
`python tools/fixtures/check-zink-replay.py AUDIT FILTERED --managed`.
The controller is test-only and is never put into the KOE runtime ZIP.

### r24 full-resolution stock comparison

Both sides load the same 0.18.3 candidate, stock KSP 1.12.5, Linux Unity
2019.4.18f1 player fixture, 1280 x 720, texture quality 0, AA off. The fixture
uses the isolated stock data with a Linux player and one stand-only first-pass
adjustment for SpaceNavigator. Xvfb, llvmpipe, three CPU cores and a 10 GiB
container cap apply. The observer records database readiness and menu readiness
relative to the fixture's initialization. The process sampler records the whole
player high-water mark and trims two seconds at both ends of steady flight.
100 percent CPU is one logical core. The software renderer uses host RAM.

| OpenGL cache | Database s | CPU to database s | Menu s | Peak RSS MiB | Flight median RSS MiB | Flight median anonymous MiB | Swap MiB | Flight CPU % |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Disabled | 19.626 | 42.96 | 46.284 | 6515.14 | 5572.12 | 5465.74 | 0 | 211.87 |
| Warm | 13.188 | 28.83 | 40.264 | 6511.66 | 5552.23 | 5446.51 | 0 | 211.98 |

The warm run consumed the bank populated at texture quality 3. All 583 stock
thumbnail requests hit, with zero misses and rejects. All 807 PNG records
matched, including the readable raw payloads. The Unity texture counter was
1,997,356,939 bytes at database readiness on both sides. This counter is not
a physical GPU measurement. Managed usage at that instant was **higher** with
replay, 164,515,840 vs 86,990,848 bytes. One pair supports a shorter load here,
but does not establish a memory saving, flight speedup or a frame-rate result.

Recheck from the repository with the original capture timestamps:

```text
python tools/fixtures/check-png-replay.py r24-full-off r24-full-warm --mode warm
python tools/fixtures/check-ksp-resources.py r24-full-off r24-full-warm
python tools/fixtures/check-unix-candidate.py BASE_R11.zip CANDIDATE_R24.zip --staged payload-r24
```

The offline ZIP check found 794 entries, 701 runtime payload hashes and
11 changes against r11. The stock replacements cover the managed lifetime
assembly, Firefly, vertex bindings and their indexes. The Linux Vulkan layer
is the only other changed entry. The staged files matched all ZIP entries.
The check of non-stock files is a byte comparison only.

### r24 full-quality translated Vulkan control

Same r24 ZIP, observation plugin and layer counters on both sides, no PNG
replay. The stock GLCore player used Zink over Mesa software Vulkan.
The audit explicitly selected disabled forwarding optimization through the
stand controller, leaving instrumentation on. The managed case called the
packaged feature through the isolated controller. This tests the backend
decision and native execution, not menu activation on a retail machine.

| Layer mode | Examined | Duplicates skipped | Forwarded | Peak RSS MiB | Median flight RSS MiB | Median flight anonymous MiB | Peak swap MiB | Flight CPU % |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Observe | 150946 | 0 | 150946 | 6834.46 | 6039.95 | 5932.64 | 0 | 208.85 |
| Managed | 150534 | 152 | 150382 | 6843.14 | 6059.19 | 5951.20 | 0 | 208.53 |

The control recorded 152 duplicate candidates. Each arm had zero push
commands. Both had identical boot settings, PNG inventories, 353 parts,
1,380/1,380 matching projections and a Mach 2.0734 capture at 2.04 seconds
of simulated time. The 60 diagnostic frames have different CPU render times.
Mean absolute RGB errors for the two flight captures were 0.550, 0.547,
0.503 on the 0-255 scale. Dynamic elements can vary. Peak RSS rose by
8.68 MiB and median flight RSS by 19.24 MiB in this pair. Keep this path
opt-in. The 0.10% command reduction alone does not justify a performance claim.

```text
python tools/fixtures/check-zink-replay.py r24-zfull-audit r24-zfull-managed --managed --paired
python tools/fixtures/check-png-replay.py r24-zfull-audit r24-zfull-managed --mode disabled
python tools/fixtures/check-ksp-resources.py r24-zfull-audit r24-zfull-managed
```

The paired gate rejects diverging settings, missing stages, incomplete samples,
projection failures and different physics endpoints. Negative controls changed
the hit count, flight speed and sample count separately. All three were rejected.

### Metal receiver isolation

The mock in tools/Test-MetalDispatch.cpp now records the arguments that reach
each of two interleaved render encoders independently. It checks the value
after every pair of writes, including changed offsets above 32 bits, changes
to the same byte array, inline payloads outside the cache, both stages, all
31 slots and periodic indirect invalidation. These inputs test dispatch
bookkeeping only, not valid GPU memory ranges. On x86-64 and QEMU AArch64
each run forwarded 121,779 of 200,000 writes with no state mismatch. The
million-operation reference replay and the captured 24-matrix bank passed
on both architectures. No Apple driver or native Metal player was involved.
