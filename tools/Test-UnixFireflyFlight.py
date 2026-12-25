# SPDX-License-Identifier: MIT
"""Validate the offline Unity Firefly capture, including negative eligibility tests."""
import argparse
import json
import re
from pathlib import Path


def check(test, message):
    if not test:
        raise ValueError(message)


def inspect(folder, expected):
    events = (folder / "scenes.tsv").read_text(encoding="utf-8-sig").splitlines()
    game = (folder / "KSP.log").read_text(encoding="utf-8-sig", errors="replace")
    check(events[-1].endswith(" flight-captured"), "No completed flight")
    marker = game.index(" flight-captured")
    check("[EXC " not in game[:marker], "Managed exception before flight capture")
    check("has not met dependency" not in game, "Missing KSP dependency")
    check("Firefly/Plugins/Firefly.dll" in game and "FireflyAPI/Plugins/FireflyAPI.dll" in game,
          "Missing Firefly or its API")
    check("[Firefly] Found shader Firefly/Firefly" in game and "[Firefly] Found shader Firefly/Particles" in game,
          "Missing Firefly shaders")
    check((folder / "flight.png").stat().st_size > 0, "Missing flight image")
    check(any("parts=353" in row and "flight-ready" in row for row in events), "Wrong test ship")
    check(any("injected-vertical-speed=750" in row for row in events), "Wrong launch stimulus")
    check(any("firefly-loaded-vessels=1" in row for row in events), "Other vessels present")

    def fields(key):
        matches = [s for s in events if s.split(" ", 1)[-1].startswith((key + "=", key + " "))]
        check(matches, "Missing " + key)
        return dict(re.findall(r"([a-z][a-z-]*)=([^ ]*)", matches[-1]))

    flight = fields("met")
    check(4090 <= float(flight["altitude"]) <= 4100 and 685 <= float(flight["speed"]) <= 690,
          "Wrong flight state")
    check(6 < float(flight["met"]) < 6.1 and float(flight["mach"]) > 1, "Wrong test point")
    camera = fields("firefly-attached")
    check(camera["firefly-attached"] == "True" and camera["failed"] == "False" and camera["cameras"] == "1",
          "Expected one attached Firefly camera")
    check(camera["pixel-lights"] == "1", "Pixel light budget was not restored")
    check(any("firefly-depth=Forward mask=1 target=Depth" in s for s in events), "Wrong render target")
    replay = fields("firefly-replay")
    check(int(replay["renderers"]) > 0 and int(replay["paired"]) >= 20, "Insufficient replay coverage")
    check("firefly-replay-failed" not in game, "Camera replay failed")
    oracle = None
    if expected == "guard":
        check(any("firefly-guard=pass" in event for event in events), "Owner conditions failed")
    else:
        oracle = fields("firefly-depth-bytes")
        width, height = int(oracle["width"]), int(oracle["height"])
        check(width == 512 and height == 512, "Unexpected reference size")
        check(int(oracle["firefly-depth-bytes"]) == width * height * 4, "Unexpected depth length")
        check(int(oracle["nonuniform"]) > 0 and oracle["original-lights"] == "1" and int(oracle["forced"]) > 0,
              "Inconclusive light or depth coverage")
        check(oracle["reference-drift"] == "0" and oracle["changed"] == "0", "Depth changed")
    if expected in ("active", "guard"):
        inventory = fields("firefly-shaders")
        check(inventory["blocked"] == "" and inventory["firefly-shaders"], "Unknown optical material")
        check("Original path: another loaded vessel" in game[:marker], "Multiple-vessel guard was not exercised")
        check(replay["eligible"] == "True" and int(camera["applied"]) > 0, "No optimized renders")
    else:
        check(replay["eligible"] == "False" and int(camera["applied"]) == 0, "Expected a fallback")
        check("Original path for shader:" in game[:marker], "Unknown fallback reason")
    unit = 1000000 / (int(replay["frequency"]) * int(replay["paired"]))
    return dict(run=folder.name, mode=expected, applications=int(camera["applied"]),
                original_us=int(replay["original-ticks"]) * unit,
                current_us=int(replay["current-ticks"]) * unit,
                depth_pixels=width * height if oracle else None, post_capture_exceptions=game[marker:].count("[EXC "))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("folder", type=Path)
    parser.add_argument("mode", choices=("active", "fallback", "guard"))
    args = parser.parse_args()
    print(json.dumps(inspect(args.folder, args.mode), indent=2))
