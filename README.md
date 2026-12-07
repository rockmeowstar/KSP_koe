# Kerbal OverEngineering 0.17.3

Kerbal OverEngineering (KOE) improves startup, flight performance and resource use in Kerbal Space Program 1.12.5. It includes stock optimizations and automatically enables supported integrations when their mods are present.

## Install

1. Use KSP 1.12.5 on 64-bit Windows and install [HarmonyKSP](https://github.com/KSPModdingLibs/HarmonyKSP) and [ModuleManager](https://forum.kerbalspaceprogram.com/topic/50533-18x-112x-module-manager-423/).
2. Close KSP and download `KerbalOverEngineering-0.17.3.zip` from the [release](https://github.com/rockmeowstar/KSP_koe/releases/tag/0.17.3).
3. Extract the archive into the KSP installation. The mod folder is `GameData/KerbalOverEngineering`.
4. Launch KSP normally. Restart KSP after changing KOE options.

To upgrade, move the old `GameData/KerbalOverEngineering` folder out of `GameData` before extracting, then copy its `PluginData/options.cfg` into the new folder. Move any pre-0.17 `GameData/StockOverEngineering` folder out of `GameData` as well. The command below performs the upgrade and preserves the options file automatically. It requires Python 3.10 or newer.

```powershell
python release.py install "D:/Games/Kerbal Space Program" "D:/Downloads/KerbalOverEngineering-0.17.3.zip"
```

ReStock, Firefly, KSP Community Fixes and visual mods are separate optional installations. The ReStock integration excludes superseded stock models and textures through ReStock's own blacklist. The verified Firefly 1.0.6 integration reuses particle rendering resources and retires stock atmospheric trail cameras while Firefly is active.

## Build the release ZIP

```powershell
python release.py build
```

The packager verifies hashes against `release-manifest.json` and archives the qualified `GameData` payload. This reproduces the release ZIP from the tracked payload. Component source and provenance are under [src](src/). See [LICENSE](LICENSE) and [LICENSES.md](LICENSES.md) for the project and third-party terms.
