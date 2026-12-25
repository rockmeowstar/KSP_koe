# Kerbal OverEngineering for stock KSP and Retooled

Close KSP and replace any existing `GameData/KerbalOverEngineering` folder.
Keep a copy of any custom `PluginData/options.cfg` if you are replacing an
older KOE installation, then place it in the same location in the new folder.
Install HarmonyKSP and ModuleManager as required by the main release.
Copy the archive's `GameData` folder into the game directory and launch KSP normally.

The router selects the stock plugin binaries for KSP 1.12.5.
For KSP1Retooled 1.13 with the Unity 6000.7 runtime, it selects the separate
Retooled binaries. The first stable release (build 11134) has a dedicated
runtime and stock texture profile. The previous RC runtime is retained.
All payloads are under `PluginData/Runtimes`.
The first start prepares the selected payload in
`KOE-cache`. Later starts reuse that runtime.
Existing Retooled feature-specific compatibility checks still apply.

On macOS and Linux, compatible managed optimizations are loaded automatically.
Cloud texture readers can use portable memory mapping when the runtime and
texture format support it. Additional managed flight cleanup and save-loading
patches qualify by matching the reviewed stock method implementations. Native
Windows rendering backends and the Potato launcher require Windows; the game
uses its original rendering paths on other operating systems. Check the
`[KOE Runtime]`, `[KOE Unix Contract]` and `[KOE Retooled Unix Contract]`
entries in KSP.log for diagnostics.

The Retooled tiled D3D11 cache and other rendering pilots are included for
testing. Normal launches use the portable texture residency path.

Potato Mode uses `KoePotatoLaunch.exe` with the supported stock KSP runtime and
HarmonyKSP. A failed profile falls back to the next less restrictive profile,
ending in Off. Additional GameData mods, expansions and Retooled use Off.
Launcher recovery decisions are recorded in `KOE-cache/potato-recovery.log`.

## Native Linux x64

We recommend launching KSP through the supplied script every time. From the game folder run

```sh
sh GameData/KerbalOverEngineering/KoeLinuxLaunch.sh
```

See [Linux launch instructions](Linux-Launch.md) for PNG cache and Mesa Zink settings.
