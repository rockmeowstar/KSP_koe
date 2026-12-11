# Component source

The folders contain the KOE stock routines, options UI, optional integration code, native helpers and their third-party source. The archived stock feature folders correspond to the runtime entries in `PluginData/modules.tsv` within the KSP 1.12.5 payload.

The legacy components retain their original paths under `legacy-components`. They come from the qualified source snapshot at [commit 5b1d346](https://github.com/rockmeowstar/KSP_koe/tree/5b1d34658985881ed9a742d23bf57979581f844e). The GPL-licensed point-light component's source is under `legacy-components/stock/InstancedPointLights`, `legacy-components/shader-sources`, and `legacy-components/third_party/Deferred`. License texts and notices are in `legacy-components/licenses` and in the installed mod.

The release packager builds the ZIP from the hash-locked binaries and resources in `GameData`. The [runtime router](distribution/RuntimeRouter.cs) selects one of the payloads in `PluginData/Runtimes`. The [BurstPQS startup guard](settings-and-integrations/BurstPqsStartupGuard.cs) ships in the KSP 1.12.5 payload. The [Retooled port](retooled/README.md) covers the Unity 6 runtime. Rebuilding individual modules from source requires their KSP, Unity, Harmony and feature-specific build dependencies.

## Build the release ZIP

From the repository root, run the developer packaging command.

```powershell
python tools/build_release.py
```

The packager verifies the files against [the release manifest](../release-manifest.json) before writing the archive.
