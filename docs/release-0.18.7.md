# KOE 0.18.7 - Rain puddles, Kerbal portraits and FreeIVA

- **Wet Trees:** restores puddles on flat ground in two EVE volumetric cloud shader variants on Direct3D 11. The slope check still excludes steep surfaces, including vertical surfaces with upward-facing shading normals.
- **Scatterer:** keeps screen copies, ocean rendering and atmospheric scattering out of Kerbal portrait cameras, including external command seats. The main flight camera keeps its ocean effects. The camera guard targets Scatterer assembly versions 0.878 and 0.908 on KSP 1.12.5 and Retooled stable.
- **FreeIVA:** reduces instrument updates in disconnected cabins. Two new options under FreeIVA require **Interior Renderers** and default to off. **Shared Speed Readout** reuses formatted speed within a frame. **Hatch Visibility** is experimental and skips props outside the view through paired hatches.

**Test coverage:** KSP 1.12.5 on Windows with Direct3D 11. Both EVE patches loaded in flight. In isolated shader tests, both variants restored all 1,024 flat-ground pixels after a 90-degree rotation and kept the vertical wall dry. The original rainy town and tree models still need an in-game visual check.

With Scatterer 0.908 over Kerbin's ocean, two portrait cameras copied the screen before the patch and neither did afterward. The reported giant face in the water and incorrect portrait angle did not appear in the control run. AVP was absent. Retooled was compile-checked only.

FreeIVA tests covered two 16-cabin layouts with FAR and ShineFix installed. At the bend, the interior camera took 0.159 ms less GPU time per frame by median (4.7%). Straight corridors showed little benefit. This measures the interior camera alone.

[Download KerbalOverEngineering 0.18.7](https://github.com/rockmeowstar/KSP_koe/releases/download/0.18.7/KerbalOverEngineering-0.18.7.zip)
