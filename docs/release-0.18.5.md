## Wine and Proton compatibility for stock KSP 1.12.5

This update addresses [issue #7](https://github.com/rockmeowstar/KSP_koe/issues/7), a crash reported at the main menu with Full Res textures under Proton and DXVK.

**What went wrong?** The Windows KSP player reports Windows and Direct3D 11 even when Proton translates the graphics calls through DXVK. The KOE runtime loader used those signals to admit native Windows graphics modules without checking for Wine first. The crash trace includes four KOE modules. It does not identify which one caused the access violation.

**What changed?** On Wine or Proton, KOE now skips shadow draw batching, the native D3D11 texture cache, vertex binding reuse and shared texture tiles before loading the stock runtime. A separate cache directory prevents old Windows files from reactivating these paths. Saved options carry over. Native Windows keeps its regular settings.

### Installation and verification

Install the single ZIP over a clean KOE mod folder. [Installation instructions](https://github.com/rockmeowstar/KSP_koe/blob/0.18.5/GameData/KerbalOverEngineering/INSTALL.md). If you already installed the issue #7 test DLL, this release includes it.

In Steam, use your normal Proton launch settings. The native Linux shell script is for the Linux player only. Look for `[KOE Runtime] Wine/Proton detected` in KSP.log. If the crash continues, please attach the new KSP.log and error.log to the issue and include your Proton version and texture quality.

### Testing

The stock package passed eight loader scenarios with simulated Proton environment variables, including repeated starts and individual module selection. Switching back to native Windows restored all 53 plugin registrations in the fixture. The isolated native Linux player reached the main menu. The original Proton/DXVK crash has not yet been reproduced or confirmed fixed on the reported hardware.

### Optional troubleshooting

Only if you are helping diagnose the crash, start with the default settings. Then try one Steam launch option per run. Each option re-enables one potentially unstable module and can bring back the crash. Remove the option afterwards to restore the default protection.

| Steam launch option | Module enabled for the test |
| --- | --- |
| `KOE_PROTON_TEST=shadow %command%` | Shadow draw batching |
| `KOE_PROTON_TEST=cache %command%` | Native D3D11 texture cache |
| `KOE_PROTON_TEST=vertex %command%` | Vertex binding reuse |
| `KOE_PROTON_TEST=tiles %command%` | Shared texture tiles |
