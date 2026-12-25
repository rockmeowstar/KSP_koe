#!/bin/sh
# Recommended entry point for native Linux KSP. Never source a game config.
set -eu
mod=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd -P)
game=$(CDPATH= cd -- "$mod/../.." && pwd -P)
cd -- "$game"
if [ "$(uname -s):$(uname -m)" != Linux:x86_64 ] || [ ! -x ./KSP.x86_64 ]; then
    echo 'KOE: install this script in GameData/KerbalOverEngineering under native Linux x64 KSP.' >&2
    exit 1
fi

cfg="$mod/PluginData/options.cfg"
lane="$game/KOE-cache/stock"
if [ -f "$lane/active.txt" ] && [ -r "$lane/active.txt" ]; then
    digest=$(tr -d '\r\n' < "$lane/active.txt")
    case "$digest" in
        *[!0-9a-fA-F]*) ;;
        *)
            if [ "${#digest}" -eq 64 ]; then
                cached="$lane/$(printf '%.16s' "$digest")/PluginData/options.cfg"
                if [ -f "$cached" ]; then cfg=$cached; fi
            fi ;;
    esac
fi

flags=00
if [ -f "$cfg" ] && [ -r "$cfg" ]; then
    flags=$(LC_ALL=C awk -F= '
        NF == 2 {
            key=$1
            value=tolower($2)
            gsub(/^[[:space:]]+|[[:space:]]+$/, "", key)
            gsub(/^[[:space:]]+|[[:space:]]+$/, "", value)
            if (value != "true" && value != "false") next
            if (key == "linux-png-cache") png=(value == "true")
            if (key == "linux-zink") zink=(value == "true")
            if (key == "loading") disabled=(value == "false")
        }
        END { printf "%d%d", png && !disabled, zink }
    ' "$cfg") || flags=00
fi
export KOE_UNIX_PNG_CACHE=${flags%?} KOE_VK_ZINK=${flags#?}
if [ "$KOE_VK_ZINK" = 1 ]; then
    layer="$mod/PluginData/Native/Vulkan/Linux-x64"
    if [ -r "$mod/KoeLinuxVulkanLaunch.sh" ] && [ -r "$layer/libKoeVertexBindings.so" ] &&
       [ -r "$layer/VK_LAYER_KOE_vertex_bindings.json" ]; then
        export MESA_LOADER_DRIVER_OVERRIDE=zink GALLIUM_DRIVER=zink
        exec sh "$mod/KoeLinuxVulkanLaunch.sh" "$@"
    fi
    echo 'KOE: missing Vulkan helper or layer. Starting with the normal renderer.' >&2
    export KOE_VK_ZINK=0
fi
exec ./KSP.x86_64 "$@"
