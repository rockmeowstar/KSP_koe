#!/bin/sh
# SPDX-License-Identifier: MIT
# Supply directories containing the layer manifest and its library.
set -eu
test "$#" = 3 || { echo "Usage: $0 baseline candidate fixture-dir" >&2; exit 2; }
baseline=$(realpath "$1")
candidate=$(realpath "$2")
fixtures=$(realpath "$3")
src=$(CDPATH= cd -- "$(dirname -- "$0")" && pwd)
tmp=$(mktemp -d)
trap 'rm -rf "$tmp"' EXIT
g++ -std=c++17 -O3 "$src/Test-VulkanVertexBindings.cpp" -lvulkan -ldl -o "$tmp/test"
export KOE_VERTEX_SPV="$fixtures/fixture.vert.spv" KOE_FRAGMENT_SPV="$fixtures/fixture.frag.spv"
export KOE_VK_PUSH_CONSTANTS=1
unset KOE_VK_BINDINGS_COUNTERS KOE_VK_BINDINGS_AUDIT VK_INSTANCE_LAYERS
for pair in 0 1 2 3 4 5 6 7 8 9 10; do
    for workload in same alternating changing; do
        if test $((pair % 2)) = 0; then set -- baseline candidate; else set -- candidate baseline; fi
        for mode in "$@"; do
            if test "$mode" = baseline; then dir=$baseline; else dir=$candidate; fi
            VK_ADD_LAYER_PATH="$dir" KOE_TEST_PUSH_WORKLOAD="$workload" "$tmp/test" "$dir/libKoeVertexBindings.so" repeated > "$tmp/result"
            grep -q "PASS: 64 rendered" "$tmp/result"
            printf '%s %s ' "$pair" "$mode"
            grep '^PushBench ' "$tmp/result"
        done
    done
done
