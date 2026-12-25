#!/bin/sh
# SPDX-License-Identifier: MIT
# Check the exact staged ELF files, including builds that skip CMake.
set -eu
export LC_ALL=C
native=${1:?Pass the staged PluginData/Native directory}
repo=$(CDPATH= cd -- "$(dirname -- "$0")/.." && pwd -P)
scratch=$(mktemp -d)
trap 'rm -f "$scratch/expected" "$scratch/symbols" "$scratch/actual"; rmdir "$scratch"' EXIT

check() {
    path="$native/$1/Linux-x64/lib$2.so"
    map="$repo/src/rendering/$3/$2.map"
    # Only accept the explicit names from the global block. A C++ weak symbol
    # in a preload can change symbol resolution for the entire player.
    awk '/global:/ { active=1; next } /local:/ { active=0 }
         active && $1 ~ /^[A-Za-z_][A-Za-z_0-9]*;$/ { sub(/;$/, "", $1); print $1 }' "$map" |
        sort > "$scratch/expected"
    test -s "$scratch/expected"
    nm -D --defined-only --format=posix "$path" > "$scratch/symbols"
    cut -d ' ' -f 1 "$scratch/symbols" | sort > "$scratch/actual"
    diff -u "$scratch/expected" "$scratch/actual"
    printf '%s: verified %s public symbols\n' "$2" "$(wc -l < "$scratch/actual")"
}

check OpenGL KoeOpenGl opengl
check OpenGL KoeGlAudit opengl
check Vulkan KoeVertexBindings vulkan
