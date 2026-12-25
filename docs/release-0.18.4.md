## Kerbal OverEngineering 0.18.4 - Linux launcher and Unix compatibility

On native Linux x86-64, **we recommend starting stock KSP 1.12.5 through the included script every time**. Run this from the KSP folder or point a desktop shortcut at the script using `sh`.

```sh
sh GameData/KerbalOverEngineering/KoeLinuxLaunch.sh
```

Set your preferences in **KOE > Stock**, save and exit. The script reads the active configuration before Unity starts on the next launch. You only need one shortcut. Both options default to off.

- **Loading & Memory > PNG cache (Linux launcher)** reuses previously compressed stock part thumbnails. Keep Loading & Memory enabled.
- **Rendering & Effects > Zink (Linux launcher)** routes OpenGL through Vulkan on compatible Mesa drivers. If Zink fails, launch KSP.x86_64 directly to switch it off. No Steam edits or automatic restart required.

## How much of KOE has been ported?

| Platform | Estimated feature coverage in 0.18.3 | Estimated feature coverage in 0.18.4 |
| --- | ---: | ---: |
| Windows x64 | 100% reference | 100% reference |
| Native Linux x86-64 | 65-75% | 80-85% |
| macOS | 60-70% | 70-75% |

These are rough engineering estimates across KOE's stock and mod features, including partial and optional implementations. They describe the breadth of the port, not a measured pass rate, speedup or guarantee for a particular mod list. The estimates give partial credit to portable code where a Windows-specific backend still has no equivalent. In the stock runtime, 47 of 53 Windows plugin DLLs pass the Unix platform filter, plus one Unix-specific plugin. A DLL can contain several features with different renderer requirements.

## What's changed

- Linux and macOS gain portable texture memory and loading controls, visibility calculations and additional managed fallbacks. Platform-specific adapters extend OpenGL coverage, including reviewed EVE and Scatterer shader paths.
- Linux adds opt-in Vulkan vertex binding reuse via Mesa Zink. The tested flight skipped about 0.10% of binding calls. No FPS gain is claimed.
- Windows-specific Potato Mode, driver memory trimming and some Direct3D rendering paths remain Windows-only. The experimental Metal batching prototype is outside the release.

## Checks and limits

The packaged launcher passed all four switch combinations. With both enabled, the isolated Linux player loaded 48 plugins, reused 583 stock thumbnails and completed a 353-part flight. The fixture used stock game data with a Linux Unity player and software rendering in Docker. Native macOS gameplay, physical GPU performance and dedicated VRAM remain unverified. The previous Windows flight suite was not repeated for this build.

[Linux setup](https://github.com/rockmeowstar/KSP_koe/blob/0.18.4/GameData/KerbalOverEngineering/Linux-Launch.md) / [Technical checks](https://github.com/rockmeowstar/KSP_koe/blob/0.18.4/docs/unix-rendering-parity.md)
