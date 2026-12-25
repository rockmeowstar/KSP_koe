#!/bin/sh
# SPDX-License-Identifier: MIT
# Use an empty test project with Linux build support. Never target a game directory.
set -eu
root=$(CDPATH= cd -- "$(dirname -- "$0")/../.." && pwd -P)
project=$(CDPATH= cd -- "${1:?supply an isolated Unity project}" && pwd -P)
[ -d "$project/Assets" ] && [ -f "$project/ProjectSettings/ProjectVersion.txt" ]
[ ! -d "$project/GameData" ] && [ ! -e "$project/Assets/csc.rsp" ]
[ ! -e "$project/ShadowBuild" ]
[ -z "$(find "$project/Assets" -type f -print -quit)" ] || exit 1
plugin="$project/Assets/Plugins/x86_64"
mkdir -p "$plugin"
printf '%s\n' '-unsafe' > "$project/Assets/csc.rsp"
cp "$root/src/rendering/shadows/UnityShadowBank.cs" "$root/src/rendering/shadows/UnityShadowInstances.cs" "$root/src/rendering/shadows/ShadowBatchPosition.hlsl" \
    "$root/tools/fixtures/ShadowBankProof.shader" "$root/tools/fixtures/ShadowPlayer.cs" "$project/Assets/"
rustc --edition=2021 --crate-type cdylib -C opt-level=3 -C panic=abort --crate-name koe_shadow_queue \
    "$root/src/legacy-components/stock/ShadowDrawBatching/ShadowQueue.rs" -o "$plugin/libKoeShadowQueue.so"
# Unity strips instancing from an empty test scene in Auto mode.
grep -q 'm_InstancingStripping: 2' "$project/ProjectSettings/GraphicsSettings.asset" || {
    echo "In the fixture project, choose Graphics > Instancing Variants > Keep All before building." >&2
}
# Build with the editor on the licensed host. Keep native libraries on the isolated fixture only.
printf '%s\n' "Prepared $project for -batchmode -quit -buildTarget Linux64 -executeMethod BuildShadowPlayer.Build"
