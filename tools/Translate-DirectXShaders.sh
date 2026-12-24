#!/bin/sh
set -eu

if [ "$#" -ne 1 ]; then
    printf '%s\n' 'Usage: sh tools/Translate-DirectXShaders.sh OUTPUT_DIRECTORY' >&2
    exit 2
fi

root=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd -P)
output=$1
mkdir -p -- "$output"

emit() (
    name=$1
    shift
    spirv="$output/$name.spv"
    spirv-val "$spirv"
    spirv-cross "$spirv" --version 410 --no-420pack-extension --separate-shader-objects \
        "$@" --output "$output/$name.glsl"
    spirv-cross "$spirv" --msl --msl-version 20200 --output "$output/$name.metal"
    spirv-cross "$spirv" --reflect --output "$output/$name.json"
)

compact_bank() (
    name=$1
    full=$2
    small=$3
    shift 3
    spirv-dis "$output/$name.spv" -o "$output/$name.full.spvasm"
    awk -v full="$full" -v small="$small" '
        BEGIN { id = "%uint_" full }
        { for (i = 1; i <= NF; i++) if ($i == id) uses++ }
        $1 == id && $3 == "OpConstant" && $4 == "%uint" && $5 == full {
            print id " = OpConstant %uint " small; declarations++; next
        }
        $3 == "OpTypeArray" && $4 == "%v4float" && $5 == id { arrays++ }
        { print }
        END { if (uses != 2 || declarations != 1 || arrays != 1) exit 1 }' \
        "$output/$name.full.spvasm" > "$output/$name.small.spvasm"
    spirv-as --target-env vulkan1.0 "$output/$name.small.spvasm" -o "$output/$name.small.spv"
    emit "$name.small" "$@"
    case "$name" in
        light?-vs|light?-ps)
            unity="$output/$name.small.unity.hlsl"
            spirv-cross "$output/$name.small.spv" --hlsl --shader-model 50 --output "$unity"
            if [ "${name##*-}" = ps ]; then
                # Unity HLSLcc associates these samplers with the corresponding textures by name.
                # Leave the explicit s-register numbers unchanged.
                sed -e 's/SamplerState s\([0-4]\) :/SamplerState sampler_t\1 :/g' \
                    -e 's/\.Sample\([A-Za-z]*\)(s\([0-4]\),/.Sample\1(sampler_t\2,/g' "$unity" > "$unity.samplers"
                mv -- "$unity.samplers" "$unity"
            fi
            ;;
    esac
)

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
        light?-ps.source)
            # Serial vertex and pixel shaders have independent constant tables.
            spirv-dis "$spirv" -o "$output/$name.spvasm"
            awk '$1 == "OpDecorate" && $3 == "DescriptorSet" && $4 == 0 {
                $4 = 1; shifted++
            } { print } END { if (shifted != 13) exit 1 }' "$output/$name.spvasm" > "$output/$name.fragment.spvasm"
            spirv-as --target-env vulkan1.0 "$output/$name.fragment.spvasm" -o "$spirv"
            ;;
    esac
    emit "$name" "$@"
    case "$name" in
        light?-vs|light?-ps) compact_bank "$name" 4096 1024 "$@" ;;  # 8 lights at 128 vectors each.
        banked-vs) compact_bank "$name" 4095 1022 "$@" ;;            # 146 objects at 7 vectors each.
    esac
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
