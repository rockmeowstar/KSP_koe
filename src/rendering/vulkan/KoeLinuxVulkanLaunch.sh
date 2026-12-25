#!/bin/sh
set -eu

mod=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd -P)
game=$(CDPATH= cd -- "$mod/../.." && pwd -P)
layer="$mod/PluginData/Native/Vulkan/Linux-x64"
library="$layer/libKoeVertexBindings.so"
name=VK_LAYER_KOE_vertex_bindings

if [ "$(uname -s)" != Linux ] || [ "$(uname -m)" != x86_64 ] ||
   [ ! -x "$game/KSP.x86_64" ] || [ ! -r "$library" ] ||
   [ ! -r "$layer/$name.json" ]; then
    printf '%s\n' 'KOE Vulkan requires a Linux x64 KSP installation and the bundled layer.' >&2
    exit 1
fi

case ":${VK_INSTANCE_LAYERS:-}:" in
    *":$name:"*) ;;
    *) VK_INSTANCE_LAYERS="$name${VK_INSTANCE_LAYERS:+:$VK_INSTANCE_LAYERS}" ;;
esac
if [ -n "${VK_LAYER_PATH:-}" ]; then
    VK_LAYER_PATH="$layer:$VK_LAYER_PATH"
    export VK_LAYER_PATH
else
    VK_ADD_LAYER_PATH="$layer${VK_ADD_LAYER_PATH:+:$VK_ADD_LAYER_PATH}"
    export VK_ADD_LAYER_PATH
fi

KOE_VK_BINDINGS_LAYER="$library"
export VK_INSTANCE_LAYERS KOE_VK_BINDINGS_LAYER
cd -- "$game"
# A working Vulkan loader does not imply the player shipped Vulkan shaders.
# Let Unity select its built-in renderer. An explicitly verified build can
# still request -force-vulkan as a normal command-line argument.
exec "$game/KSP.x86_64" "$@"
