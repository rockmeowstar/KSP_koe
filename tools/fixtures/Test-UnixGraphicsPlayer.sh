#!/bin/sh
# SPDX-License-Identifier: MIT
# Use a disposable build of UnixGraphicsScene, never a KSP installation.
set -eu
cd "${1:?Pass the Unity test build directory}"
evidence=${2:?Pass an empty absolute output directory}
case "$evidence" in /*) ;; *) exit 2 ;; esac
test -x ./KSP.x86_64
test -f KSP_Data/Managed/Assembly-CSharp.dll
test ! -e GameData/Squad
test ! -e GameData/KOESmoke
test ! -e saves
grep -aq 'UnixGraphicsScene' KSP_Data/Managed/Assembly-CSharp.dll
unset KOE_VK_BINDINGS_LAYER KOE_FIXTURE_CACHE KOE_VK_PUSH_CONSTANTS KOE_VK_BINDINGS_AUDIT
export KOE_VK_BINDINGS_COUNTERS=1
for mode in plain layer cache push gl; do
    export KOE_FIXTURE_OUTPUT="$evidence/$mode"
    mkdir "$KOE_FIXTURE_OUTPUT"
    log="$KOE_FIXTURE_OUTPUT/player.log"
    set -- -noaudio -screen-width 640 -screen-height 480 -screen-fullscreen 0 -logFile "$log"
    case "$mode" in
        plain) ./KSP.x86_64 -force-vulkan -force-device-index 0 "$@" ;;
        layer|cache|push)
            if [ "$mode" = cache ]; then export KOE_FIXTURE_CACHE=1; fi
            if [ "$mode" = push ]; then export KOE_FIXTURE_CACHE=1 KOE_VK_PUSH_CONSTANTS=1; fi
            sh GameData/KerbalOverEngineering/KoeLinuxVulkanLaunch.sh -force-vulkan -force-device-index 0 "$@" ;;
        gl) unset KOE_FIXTURE_CACHE KOE_VK_PUSH_CONSTANTS; sh GameData/KerbalOverEngineering/KoeUnixOpenGlLaunch.sh "$@" ;;
    esac
    grep '^KOE_FIXTURE' "$log"
    if [ "$mode" = push ]; then grep -q "^KOE_FIXTURE pushes=" "$log"; fi
    test -s "$KOE_FIXTURE_OUTPUT/grid.png"
    if [ "$mode" = gl ]; then
        grep -q '^KOE_FIXTURE backend=OpenGLCore' "$log"
    else
        grep -q '^KOE_FIXTURE backend=Vulkan' "$log"
    fi
    if [ "$mode" = layer ] || [ "$mode" = cache ]; then
        grep -Eq '^KOE_FIXTURE inspected=[1-9][0-9]* ' "$log"
    fi
done

python3 - "$evidence" <<'PY'
from pathlib import Path
import sys
from PIL import Image

def pixels(mode):
    with Image.open(Path(sys.argv[1]) / mode / "grid.png") as image:
        if image.size != (640, 480):
            raise SystemExit(f"{mode}: unexpected viewport {image.size}")
        return image.convert("RGBA")

reference = pixels("plain")
if reference.getpixel((320, 240)) == reference.getpixel((0, 0)):
    raise SystemExit("Missing foreground")
for mode in ("layer", "cache", "push", "gl"):
    if pixels(mode).tobytes() != reference.tobytes():
        raise SystemExit(f"{mode}: grid differs")
print("PASS: all five frames agree at 640x480")
PY
