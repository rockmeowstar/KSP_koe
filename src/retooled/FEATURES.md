# RC41 feature validation

The Windows test runtime reports KSP `1.13.0.11103-pre` and Unity
`6000.7.0b11`. All measurements on this page refer to Direct3D 11.
The artifacts directory is `KerbalOverEngineering/artifacts/Retooled-Compatibility`.

| KOE 0.17.3 feature | Retooled status | Evidence |
| --- | --- | --- |
| Runtime version detection | Live | Startup log confirms both Retooled markers. Seven detector fixtures passed. |
| Settings and icons | Live | Menu screenshot in the Parallax trial. |
| Stock scaled textures | Live | All seven orbital material slot inventories matched. The index relocates 35 complete, byte-identical payloads. |
| Stock gas giant texture residency | Retooled policy | Keeping the gas textures resident reduced the first Jool transition from 186.7 to 26.7 ms in the stock trial. |
| Dormant stock DDS and part variants | Live | Residency logs record 93 retired textures with 276,389,576 nominal bytes. |
| Fallback atlases | Live | Seven verified fallback atlases retired. |
| Verified static font backing | Pilot | Uses Unity 6 TMP static atlas access and retains the original full-payload digest check. |
| Stock CPU upload-buffer lifetime | Pilot | The portable stock package reached the menu in four consecutive tests. The tiled-cache pilot changes the Unity 6 upload setting after cache startup. PNG ownership qualification is separate. |
| Stock tiled texture cache | Isolated pilot; startup stall remains | D3D11 context protection kept all 232 worker textures admitted on successful starts. Nine of ten startups reached the menu versus seven of ten before protection. The new flight used 2,227 MiB dedicated GPU allocation versus 2,569 MiB with portable residency. All 400 D3D11 mip checks passed. |
| Stock flight UI cleanup | Live | Seven retired stock UI objects in the stock reload trial. |
| Stock materials and PQS colliders | Live | 825 materials and 76 dormant colliders retired in the residency-05 trial. |
| Stock alarm and inventory cleanup | Live | Four alarm audio owners and six inventory views retired in the same trial. |
| Stock orbit material cleanup | Live | Three retired after an ownership check. |
| Streaming save reader | Live | Three stock reloads handled with the same vessel ID and 345 parts. |
| Fast portraits | Live | Retooled's portrait cadence set to every render, with the first-render overlay callback. |
| Flight integrator, atmosphere, thermal occlusion and module raycasts | Retooled implementations reviewed | See [method inventory](flight-passes/README.md). The native integrator and shared raycasts cover the shipped flight-pass entry points. |
| Tangent reuse for thermal occlusion | Pilot | 172,500 matching RC41 Mono fixture calls. Repeating values accelerated and distinct values regressed. |
| Part buoyancy and resource mass | Offline parity | Recorded pose and mass results match bitwise. Individual in-game qualification follows. |
| D3D11 vertex bindings | Pilot | The in-game replay checks native state and requires zero mismatches. |
| ReStock replaced stock assets | Live | 78 model URLs and 50 texture URLs removed before importer capture. Dedicated GPU allocation fell from 3,461 to 2,822 MiB. |
| FAR force and normalization kernels | Live | Released Burst compiler and actual FAR part modules verified. Aero and voxel optimizations together held 74.97 median FPS, with 251 MiB less working set and 89 MiB less dedicated GPU allocation. |
| FAR voxel chunk allocation | Live | Voxel setup transpiler installed. Independent geometry trial reduced working set by 235 MiB. |
| FAR worker lifetime | Runtime qualification pending | Bound through the confirmed FAR worker contract. |
| Firefly zero-effect, envelope and trails | Live | Firefly 1.0.6 plasma rendered. The corrected material uniform tracking emitted zero invalid getter errors. |
| Firefly native depth | Opt-in RC41 pilot | Matched all 950 paired D3D11 replays. At 43 km the candidate omitted 448,279 calls without writes and the plasma remained visible with all 345 parts. Performance acceptance is pending. |
| Stock instanced point lights | RC41 adapter tested | D3D11 hooks initialized, but no reviewed shader pairs matched and no batches ran. |
| Stock shadow draw batching | RC41 adapter tested | Some individual shaders matched. No draw passed all batching checks. |
| Stock shader constant updates | RC41 upload path measured | The legacy writer signature differs. The D3D11 flight recorded 893,019 writable constant-buffer mappings and zero subresource uploads to those buffers. |
| Waterfall plume transitions | Live | 73 modules, 438 active renderers. Plume bounds increased at 1%, 25%, and 100% throttle. |
| Waterfall managed cache and cleanup | Live, combined replay pending | Split trials maintained median FPS. The numeric-only control pair improved mean FPS from 57.10 to 61.61. |
| Waterfall native material batching | Opt-in RC38/RC41 pilot | Resolves the Unity 6 Mono material setter after verifying the player, managed bindings and Mono binaries. RC38 executed 59,055 native writes and RC41 executed 67,158. RC41 renderer counts matched the managed control at 1%, 25% and 100% throttle. |
| Parallax texture and scatter memory | Live | With the released Burst compiler, working set 4,578 → 4,189 MiB and dedicated GPU 3,707 → 3,354 MiB. Transition tail qualification follows. |
| Parallax stock skybox | Live | The exact BC6H cubemap replaced the failing Unity 6 legacy copy route. |
| Parallax archive transformation | Experimental | Original archives yielded 19.34 s startup versus 48.79 s with the conversion route. |
| Volumetric clouds, EVE, Scatterer and Deferred | Live, shutdown qualification pending | Active renderers and visible clouds in both images. The candidate measured 4,848 MiB RAM and 3,663 MiB VRAM versus 5,965 and 3,844 MiB in the control. |
| Wet trees and Scatterer horizon seam | Live shader matches | Two wet-tree shader replacements and one seam replacement in the isolated cloud flight. Combined appearance pending. |
| CameraTools and FreeIVA | Live | The RC38 and RC41 fixtures entered IVA and toggled the CameraTools window. The corresponding KOE hooks were present. |
| PlanetShine lighting | Hook active | The reviewed callback binds on RC38 and RC41. Pixel comparison remains open. |
| Kerbal Engineer and ShineFix lifetimes | Live | The support fixture recorded display and interior-lifetime hooks. The KER gravity readout guard prevented the previously observed exception through three RC41 reloads and one RC38 reload. |
| Craft link index | Live | Same 345-part topology fingerprint as control. 3,256 lookups used the index, replacing 580,568 linear probes with 353 index-build reads. |
| ConfigNode allocation growth | Retooled implementation reviewed | `ValueList.Add` no longer calls `List.set_Capacity` on the retail growth path. |
| Stock DDS scheduler and import | Retooled implementation reviewed | Native texture batches loaded 906 cache textures. The RC41 texture pipeline replaces the retail managed iterator being patched. |
| Stock PNG pipeline and texture encoder | RC41 primary route reviewed | The PNG loader takes ready textures from Retooled's TexturePipeline. The legacy `LoadStock` fallback still needs separate qualification. |
| DLC preload and cache | RC41 preload reviewed | Retooled preloads from disk with `AssetBundle.LoadFromFileAsync`. The old hash-gated transplant does not match RC41's iterator. The `LoadFromMemory` fallback still needs qualification. |
| PQS simplex noise | Retooled implementation reviewed | RC41 routes stock simplex calls through its Burst direct-call implementation with a managed fallback. PQS callback preparation is a separate obligation. |
