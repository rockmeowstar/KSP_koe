# KOE 0.18.3 Unix rendering candidate

The candidate extends the retail 1.12.5 and Retooled 1.13 stable lanes. The release archive and the reviewed Retooled RC payload are preserved. The experiments use isolated managed-runtime hosts, Unity's batch shader compiler, and Mesa software rendering.

The local `KerbalOverEngineering-0.18.3-unix-r6.zip` candidate passed integrity checks for all 792 entries and all 701 runtime index rows. Its SHA-256 is `7f16c1cd4ed5d6efe7e288e96732a6c113b1f9d35f836b8b04467461c5b7119b`.

## Compatibility

| Optimization or fix | Linux | macOS |
| --- | --- | --- |
| EVE compressed texture lifetime, stock texture residency, Parallax distant mips | Unity texture API with exact source and format checks | The same path with macOS bundle resolution and Metal texture capabilities |
| Stock loading budgets for PNG, DDS and terrain noise | Available RAM from `/proc/meminfo`, bounded by cgroup memory limits and pressure thresholds | Physical bytes and page counts from Darwin `sysctl`. The calculations were tested with both Intel and Apple Silicon page sizes |
| Vertex binding reuse | Optional Vulkan layer, verified command recording and rendered pixels | A cross-compiled prototype caches calls through the public Metal render encoder API. Unity integration remains open |
| EVE Wet Trees | Two reviewed OpenGL fragments compiled through Unity-style dynamic lookups | The OpenGL adapter is built for Intel and Apple Silicon. A Metal version needs compatible EVE shaders |
| Scatterer Horizon Seam | Four reviewed OpenGL fragments compiled through Unity-style dynamic lookups | The OpenGL adapter is built for Intel and Apple Silicon. A Metal version needs compatible Scatterer shaders |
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
| Vulkan offscreen raster | 64 exact RGBA pixels across two vertex buffer offsets and two push-constant values. Two duplicate pushes removed from four |
| OpenGL shader admission | Six reviewed variants compiled. Disabled options and modified sources were forwarded unchanged. |
| Linux Retooled Waterfall ABI probe | Exact ordered writes in Unity Mono. The synthetic 320,000-write case took 0.80 ms through the fixture's managed path and 0.34 ms through the batch |
| Metal command-state replay | 1,000,000 matching operations, 27,663 skipped calls, and 1,328 bytes of state per encoder in a simulated command stream |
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

## Candidate entry points

Use the ordinary launch for the managed texture paths. The optional Linux x64 shell launchers select OpenGL or Vulkan for their respective adapters. OpenGL is the renderer to evaluate with the visual mod bundles inspected here. The Vulkan launcher is for stock or mod stacks with Vulkan-compatible shaders. It selects the layer only for that process. `KOE_VK_PUSH_CONSTANTS=1` enables the experimental push-constant path. `KOE_RETOOLED_WATERFALL_NATIVE_BATCH=1` enables the optional Waterfall batch for reviewed Retooled builds.

Run the wrappers with `sh GameData/KerbalOverEngineering/KoeUnixOpenGlLaunch.sh` or `sh GameData/KerbalOverEngineering/KoeLinuxVulkanLaunch.sh` from the game folder.

The Linux OpenGL adapter uses an ELF audit companion for Unity's direct symbol queries, in addition to its GL procedure wrappers. The OpenGL and Waterfall Linux binaries have no dynamic `libstdc++` dependency and import only glibc symbols through version 2.16. The Vulkan layer uses the GNU C++ runtime and the loader's dynamic TLS descriptors. The macOS OpenGL adapter needs a player that offers OpenGL Core and loads the interposer. The two Apple native slices were cross-compiled and inspected as Mach-O binaries. Their attachment to real Unity players remains to be tested. Unity's Metal compiler and build pipeline validated the atlas bundle without opening the player. [Unity shader variant compiler](https://docs.unity3d.com/6000.0/Documentation/ScriptReference/ShaderData.Pass.CompileVariant.html)

The Metal argument-cache prototype requires an owner for each render encoder. The owner must invalidate cached slots for offset, range, and resource mutations and invalidate both tables after indirect execution. It stays outside the installable ZIP until it is connected to a Unity render path. [Metal render command encoder](https://developer.apple.com/documentation/metal/MTLRenderCommandEncoder?language=objc)

The shadow experiment reuses `ShadowQueue.rs` and tests banked object transforms with synthetic geometry. The point-light fixture compares translated serial and instanced shaders using the existing 128-vector light records and five synthetic G-buffer textures. The smaller bank holds eight lights and fits the Vulkan 1.0 guaranteed uniform-buffer range. Build both profiles with `sh tools/Translate-DirectXShaders.sh OUTPUT_DIRECTORY` using vkd3d-compiler, SPIRV-Tools, and SPIRV-Cross. Both experiments stay outside the installable ZIP until Unity's real draw-state and replay boundaries can be qualified. [Vulkan required and roadmap limits](https://docs.vulkan.org/spec/latest/appendices/roadmap.html)
