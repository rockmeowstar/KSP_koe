# Kerbal OverEngineering for stock KSP and Retooled

Close KSP and replace any existing `GameData/KerbalOverEngineering` folder.
Keep a copy of any custom `PluginData/options.cfg` if you are replacing an
older KOE installation, then place it in the same location in the new folder.
Install HarmonyKSP and ModuleManager as required by the main release.
Copy the archive's `GameData` folder into the game directory and launch KSP normally.

The router selects the unchanged main-release plugin binaries for KSP 1.12.5.
For KSP1Retooled 1.13 with the Unity 6000.7 runtime, it selects the separate
Retooled binaries. Its two payloads are under `PluginData/Runtimes`.
The first start prepares the selected payload in
`KOE-cache`. Later starts reuse that runtime.
Existing Retooled feature-specific compatibility checks still apply.

The Retooled tiled D3D11 cache and other rendering pilots are included for
testing. Normal launches use the portable texture residency path.
