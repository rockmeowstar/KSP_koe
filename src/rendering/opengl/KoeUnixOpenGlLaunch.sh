#!/bin/sh
set -eu

mod=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd -P)
game=$(CDPATH= cd -- "$mod/../.." && pwd -P)
case "$(uname -s):$(uname -m)" in
    Linux:x86_64)
        player="$game/KSP.x86_64"
        library="$mod/PluginData/Native/OpenGL/Linux-x64/libKoeOpenGl.so"
        audit="$mod/PluginData/Native/OpenGL/Linux-x64/libKoeGlAudit.so"
        [ -x "$player" ] && [ -r "$library" ] && [ -r "$audit" ] || exit 1
        # The ELF loader splits LD_PRELOAD on spaces, including spaces in file names.
        exec 9<"$library"
        exec 8<"$audit"
        KOE_GL_ADAPTER=/proc/self/fd/9
        LD_PRELOAD="$KOE_GL_ADAPTER${LD_PRELOAD:+:$LD_PRELOAD}"
        LD_AUDIT="/proc/self/fd/8${LD_AUDIT:+:$LD_AUDIT}"
        export LD_PRELOAD LD_AUDIT
        ;;
    Darwin:x86_64|Darwin:arm64)
        player="$game/KSP.app/Contents/MacOS/KSP"
        if [ ! -x "$player" ]; then player="$game/KSP.app/Contents/MacOS/Kerbal Space Program"; fi
        library="$mod/PluginData/Native/OpenGL/macOS/libKoeOpenGl.dylib"
        [ -x "$player" ] && [ -r "$library" ] || exit 1
        KOE_GL_ADAPTER="$library"
        DYLD_INSERT_LIBRARIES="$KOE_GL_ADAPTER${DYLD_INSERT_LIBRARIES:+:$DYLD_INSERT_LIBRARIES}"
        export DYLD_INSERT_LIBRARIES
        ;;
    *) printf '%s\n' 'No KOE OpenGL adapter for this architecture.' >&2; exit 1 ;;
esac

unset KOE_GL_WET_SLOPE KOE_GL_HORIZON_SEAM
export KOE_GL_ADAPTER
cd -- "$game"
exec "$player" -force-glcore "$@"
