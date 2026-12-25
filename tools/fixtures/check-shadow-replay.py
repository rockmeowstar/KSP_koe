# SPDX-License-Identifier: MIT
"""Validate the stand's full mesh/depth coverage. Never ship the input trace."""
import argparse
from pathlib import Path
import re
import struct


def inventory(file):
    if not 4 <= file.stat().st_size <= 64 * 1024**2:
        raise ValueError("Fixture length")
    by_geometry = set()
    vertices = indices = 0
    with file.open("rb") as src:
        draws, = struct.unpack("<i", src.read(4))
        if draws not in range(2, 25):
            raise ValueError("Expected one reviewed packet")
        for _ in range(draws):
            n, m = struct.unpack("<ii", src.read(8))
            if not 6 <= n <= 131070 or n % 2 or not 3 <= m <= 1048576 or m % 3:
                raise ValueError("Invalid draw dimensions")
            struct.unpack("<16f", src.read(64))
            raw = src.read(n * 12)
            faces = src.read(m * 2)
            if len(raw) != n * 12 or len(faces) != m * 2 or any(v >= n // 2 for v, in struct.iter_unpack("<H", faces)):
                raise ValueError("Malformed geometry")
            by_geometry.add((raw, faces))
            vertices += n // 2
            indices += m
        if src.read(1):
            raise ValueError("Trailing geometry")
    return draws, vertices, indices, len(by_geometry), sum(len(v) + len(i) for v, i in by_geometry)


def verify(run, renderer, capture):
    log = (run / (renderer + ".log")).read_text(errors="replace")
    if "KOE_SHADOW PASS" not in log or "KOE_SHADOW transform change PASS" not in log:
        raise ValueError(f"{renderer}: missing player exit or transform replay")
    if re.search(r"Exception:|GL_INVALID|Validation Error|Shader error", log):
        raise ValueError(f"{renderer}: player errors")
    synthetic = re.findall(r"KOE_SHADOW originals=(\d+) overlap=(\w+) covered=(\d+) diff=(\d+)", log)
    expected = [("1","False"),("7","True"),("24","False"),("24","True")]
    if [(x,y) for x,y,_,_ in synthetic] != expected or any(int(p) < int(n)*400 or int(bad) for n,_,p,bad in synthetic):
        raise ValueError(f"{renderer}: missing or mismatched synthetic depth")
    packets = re.findall(r"KOE_SHADOW capture draws=(\d+) coverage=(\d+) diff=(\d+) vertex=(\d+) indices=(\d+)", log)
    groups = re.findall(r"KOE_SHADOW instances=(\d+) groups=(\d+) unique=(\d+) commands=(\d+) mismatch=(\d+)", log)
    if len(packets) != 1 or len(groups) != 1:
        raise ValueError(f"{renderer}: missing geometry result")
    n, covered, bad, vb, ib = map(int, packets[0])
    m, distinct, unique, cmd, mismatch = map(int, groups[0])
    if (n, vb, ib, distinct, unique) != (capture[0], capture[1]*28, capture[2]*4, capture[3], capture[4]):
        raise ValueError(f"{renderer}: packet accounting")
    if n != m or bad or mismatch or covered < 500 or not 0 < distinct < n or cmd <= 0:
        raise ValueError(f"{renderer}: depth or grouping mismatch")
    print(renderer, f"covered={covered} depth_diff={bad} instance_diff={mismatch} groups={distinct}")
    return covered


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("stand", type=Path)
    parser.add_argument("player", type=Path)
    args = parser.parse_args()
    trace = inventory(args.stand / "geometry.bin")
    scenes = (args.stand / "scenes.tsv").read_text()
    if "flight-captured" not in scenes or "flight-ready" not in scenes:
        raise ValueError("KSP flight not complete")
    if verify(args.player, "glcore", trace) != verify(args.player, "vulkan", trace):
        raise ValueError("Coverage changed between graphics APIs")
    print("draws,vertices,indices,unique_meshes,unique_bytes", *trace)
