# Retooled RC41 flight measurements

These samples use the same 345-part ascent fixture on Windows Direct3D 11 at
1280×720. The measurement spans 15 seconds of simulated physics. The working
set and private commit are process metrics. Dedicated VRAM is the Windows
per-process GPU allocation. The 75 Hz display caps the median in many runs.
Startup ends at the ready main menu and includes the observed cache state.
Several controls performed Burst work that a later run reused.

| Run | Median FPS | Mean FPS | Physics % | RAM MiB | Private MiB | VRAM MiB | Startup s |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| stock-r7-control | 75.06 | 70.00 | 99.85 | 3,096 | 6,001 | 2,696 | 11.36 |
| stock-d3d11-exact-pilot | 75.06 | 69.21 | 99.96 | 3,090 | 5,486 | 2,196 | 12.55 |
| stock-r7e | 75.06 | 69.13 | 99.90 | 3,038 | 5,854 | 2,570 | 11.97 |
| restock-baseline | 74.95 | 59.80 | 99.65 | 3,306 | 7,093 | 3,461 | 19.74 |
| restock-candidate | 74.96 | 60.11 | 99.95 | 3,305 | 6,408 | 2,822 | 14.78 |
| far-complete-deps-control | 74.97 | 64.62 | 99.83 | 3,457 | 6,696 | 2,794 | 15.46 |
| far-complete-deps-both | 74.97 | 64.56 | 99.91 | 3,206 | 6,295 | 2,705 | 12.27 |
| parallax-complete-deps-control | 74.97 | 64.28 | 99.62 | 4,578 | 8,685 | 3,707 | 19.13 |
| parallax-complete-deps-fixed | 75.06 | 63.78 | 98.96 | 4,189 | 7,964 | 3,354 | 18.45 |
| parallax-complete-deps-fixed-repeat | 75.06 | 64.82 | 99.68 | 4,088 | 7,805 | 3,273 | 16.24 |
| cloud-control | 75.06 | 64.89 | 99.91 | 5,965 | 10,436 | 3,844 | 23.66 |
| cloud-candidate | 74.97 | 63.33 | 99.64 | 4,848 | 9,087 | 3,663 | 23.05 |
| waterfall-plume-control | 74.93 | 57.10 | 99.52 | 3,189 | 6,232 | 2,805 | 14.18 |
| waterfall-numeric | 74.94 | 61.61 | 99.93 | 3,134 | 6,141 | 2,715 | 13.44 |

The numeric table records completed ascent measurements. The
`stock-r7e` topology fingerprint matched the control. Its subsequent
buoyancy scenario stayed clear of the water and recorded zero patched
calls. The verifier now enters an ocean before testing the live path.

## Open issues

- The first complete-dependency Parallax run raised Duna and Vall transition
  peaks to 546.8 ms. Trace entries show cumulative synchronous restores for
  surface features and landmarks. A Retooled-only residency policy keeps
  those groups warm in the next candidate.
- The isolated cloud candidate displayed clouds and submitted two wet-tree
  and one horizon-seam shader replacements. The exit from its orbital tour
  produced shutdown exceptions in part and Scatterer teardown.
- The exact D3D11 cache completed its isolated ascent and orbit tests.
  Delaying the upload-buffer switch reproduced the stall before that switch.
  The subsequent native candidate avoids a global admission wait on first
  texture read and avoids tagging shader views during asset import. It reached
  the menu in three of four RC41 starts. The equivalent portable package
  reached the menu in four of four. The working package uses portable
  texture residency. Raw logs and dumps are in the `texture-startup` folder
  of the artifacts directory.
- Full-stack runtime validation is pending on the staged RC41 instance.

Run logs, checks, screenshots, and memory snapshots are kept in
`KerbalOverEngineering/artifacts/Retooled-Compatibility`. The individual
flight rows are in the corresponding `rc41-<run>-flight.json` files.

## Stock import and terrain call sites

The Windows retail and RC41 gameplay assemblies were inspected with Mono.Cecil.
The retail PNG iterator has 344 CIL instructions and calls UnityWebRequest,
`ImageConversion.LoadImage`, and `Texture2D.Compress`. The RC41 primary
iterator has 185 instructions and uses `TexturePipeline.TakeTexture`, with
`LoadStock` as its fallback.

The retail DLC loader matches the original patch at `HashAlgorithm.ComputeHash`
and `AssetBundle.LoadFromMemory`. In RC41, the preload path uses
`AssetBundle.LoadFromFileAsync`. The 309-instruction iterator reads the resulting
`AssetBundleCreateRequest` and retains a memory-load fallback. The stock control
recorded both DLCs loaded in 0.764 s.

Stock `Simplex.noise(double, double, double)` calls
`KSP.Retooled.Mathematics.Noise.SimplexNoise.Noise` in RC41. Its Burst direct
call dispatches to a compiled function pointer when Burst is enabled and
otherwise uses the managed implementation.
