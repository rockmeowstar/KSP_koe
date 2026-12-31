# KOE 0.18.6 ? EVE cloud crash fix

Fixed a crash when moving a vessel between planets with volumetric clouds. KOE now lets EVE manage its own GPU textures. You can leave **EVE Cloud Texture Memory** enabled. Its CPU memory optimization still works. Cloud textures may use more VRAM.

On Windows with KSP 1.12.5 and Direct3D 11, the original build crashed on the eighth transfer between Laythe and Kerbin. The patched build completed 12 transfers and two reloads through the tracking station. A second run completed six transfers, one reload and orbital views of both bodies.

[Download KerbalOverEngineering 0.18.6](https://github.com/rockmeowstar/KSP_koe/releases/download/0.18.6/KerbalOverEngineering-0.18.6.zip)
