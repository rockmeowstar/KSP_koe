#!/bin/sh
# Usage: sh tools/fixtures/test-linux-launch.sh /path/to/extracted/GameData/KerbalOverEngineering
set -eu
root=$(mktemp -d)
trap 'rm -rf -- "$root"' EXIT
game="$root/KSP test"
mod="$game/GameData/KerbalOverEngineering"
lane="$game/KOE-cache/stock"
mkdir -p "$mod/PluginData" "$lane"
cp "$1/KoeLinuxLaunch.sh" "$1/KoeLinuxVulkanLaunch.sh" "$mod/"
cp -r "$1/PluginData/Native" "$mod/PluginData/"
cat >"$game/KSP.x86_64" <<'PLAYER'
#!/bin/sh
set -eu
[ "$PWD" = "$EXPECTED" ] && [ "$#" = 2 ] && [ "$1" = 'save with spaces' ] && [ "$2" = '-noaudio' ] || exit 21
if [ "$KOE_VK_ZINK" = 1 ]; then
    [ "$GALLIUM_DRIVER" = zink ] && [ "$MESA_LOADER_DRIVER_OVERRIDE" = zink ] &&
    [ -r "$KOE_VK_BINDINGS_LAYER" ] && [ "$VK_INSTANCE_LAYERS" = VK_LAYER_KOE_vertex_bindings:old ] || exit 22
else
    [ "$VK_INSTANCE_LAYERS" = old ] && [ -z "${KOE_VK_BINDINGS_LAYER:-}" ] || exit 23
fi
printf '%s%s\n' "$KOE_UNIX_PNG_CACHE" "$KOE_VK_ZINK"
PLAYER
chmod +x "$game/KSP.x86_64"
unset KOE_VK_BINDINGS_LAYER
export EXPECTED="$game" VK_INSTANCE_LAYERS=old KOE_UNIX_PNG_CACHE=1 KOE_VK_ZINK=1
check() {
    actual=$(sh "$mod/KoeLinuxLaunch.sh" 'save with spaces' -noaudio)
    [ "$actual" = "$1" ] || { echo "Expected $1, got $actual" >&2; exit 1; }
}
cfg="$mod/PluginData/options.cfg"
check 00
for png in false true; do
    for zink in false true; do
        printf ' linux-png-cache = %s\r\nlinux-zink=%s\r\n' "$png" "$zink" > "$cfg"
        p=0
        z=0
        if [ "$png" = true ]; then p=1; fi
        if [ "$zink" = true ]; then z=1; fi
        check "$p$z"
    done
done
printf 'loading = false\nlinux-png-cache = true\nlinux-zink = false\n' > "$cfg"
check 00
printf '%064d\n' 0 > "$lane/active.txt"
mkdir -p "$lane/0000000000000000/PluginData"
printf 'linux-png-cache = TRUE\nlinux-zink = true\n' > "$lane/0000000000000000/PluginData/options.cfg"
check 11
mv "$mod/KoeLinuxVulkanLaunch.sh" "$mod/missing"
check 10
echo 'PASS: defaults, four combinations, loading gate, active runtime and missing helper'
