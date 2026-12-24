#!/bin/sh
set -eu

if [ "$#" -ne 1 ]; then
    printf '%s\n' 'Usage: sh tools/Translate-DirectXShaders.sh OUTPUT_DIRECTORY' >&2
    exit 2
fi

root=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd -P)
output=$1
mkdir -p -- "$output"

translate() {
    file=$1
    name=$(basename -- "$file")
    name=${name%.*}
    shift
    spirv="$output/$name.spv"
    vkd3d-compiler -x dxbc-tpf -b spirv-binary -o "$spirv" "$file"
    case "$name" in
        light?-vs)
            # The original rasterizer passes the instance ID without interpolation.
            spirv-dis "$spirv" -o "$output/$name.spvasm"
            awk '$1 == "OpDecorate" && $2 == "%o3" && $3 == "Location" && $4 == 3 {
                print "OpDecorate %o3 Flat"; matched++
            } { print } END { if (matched != 1) exit 1 }' "$output/$name.spvasm" > "$output/$name.flat.spvasm"
            spirv-as --target-env vulkan1.0 "$output/$name.flat.spvasm" -o "$spirv"
            ;;
    esac
    spirv-val "$spirv"
    spirv-cross "$spirv" --version 410 --no-420pack-extension --separate-shader-objects \
        "$@" --output "$output/$name.glsl"
    spirv-cross "$spirv" --msl --msl-version 20200 --output "$output/$name.metal"
    spirv-cross "$spirv" --reflect --output "$output/$name.json"
}

lights="$root/src/legacy-components/stock/InstancedPointLights/native-assets"
original="$root/src/legacy-components/shader-sources"
for variant in light0 light1; do
    translate "$lights/$variant-vs.shdr" --fixup-clipspace
    translate "$lights/$variant-ps.shdr"
    translate "$original/$variant-vs.source.dxbc" --fixup-clipspace
    translate "$original/$variant-ps.source.dxbc"
    # The serial shaders bind independent vertex and fragment buffers even when their sizes match.
    for stage in vs ps; do
        glsl="$output/$variant-$stage.source.glsl"
        sed "s/uniform cb\([0-9][0-9]*\)_struct/uniform ${stage}_cb\1_struct/" "$glsl" > "$glsl.stage"
        mv -- "$glsl.stage" "$glsl"
    done
done
translate "$root/src/legacy-components/stock/ShadowDrawBatching/native-assets/banked-vs.dxbc" --fixup-clipspace
