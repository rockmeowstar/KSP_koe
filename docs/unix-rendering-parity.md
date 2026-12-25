# KOE 0.18.3 Unix rendering candidate

## Docker player checks, 25 December 2026

The local r10 archive has 794 ZIP entries. All 701 runtime manifest rows verified after extraction. This is a side-branch candidate for testing. The published 0.18.3 archive is the input to the candidate packer.

The stand used an isolated Linux x64 Unity 2019.4.18f1 player with Mesa llvmpipe and Xvfb at 1280Р В Р’В Р вЂ™Р’В Р В Р вЂ Р В РІР‚С™Р РЋРЎв„ўР В Р’В Р В РІР‚В Р В Р’В Р Р†Р вЂљРЎв„ўР В Р вЂ Р В РІР‚С™Р РЋРЎС™720. The player, UnityPlayer and Mono matched the Linux 1.12.5 checksums. Local Windows stock data supplied the game assemblies and content. A fixture-only firstpass copy selected the game's no-device SpaceNavigator implementation because the Windows COM device constructor aborts Linux Mono even in the control. The original installation was mounted read-only. This setup exercises Linux native loading and managed platform selection. It cannot validate the whole native Linux distribution or physical GPU performance.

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
| SPVE ring texture tiles | Exact-mip atlas prototype compiled into a Unity AssetBundle for OpenGL and Vulkan | Unity built the Metal AssetBundle. Ring ownership integration is still required |
| Waterfall | Managed effects and material lifetime paths. Optional native batching for the pinned Retooled stable Mono material setter | Same managed behavior and optional native batching, cross-compiled for Intel and Apple Silicon |
| Point-light and shadow draw batching | Both D3D11 point-light variants matched their serial shaders in an OpenGL raster test and built native Vulkan pipelines. The shadow packer and portable depth shader also passed. Production integration still requires Unity draw-state tracking | Unity compiled a Metal shadow prototype and both stages of both translated point-light variants. Both production integrations still require Unity draw-state tracking |
| Small shader constant updates | Optional Vulkan push-constant duplicate removal up to 128 bytes. Storage and mapped buffer updates still need their own path | The prototype also deduplicates inlined vertex and fragment arguments up to 128 bytes |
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
