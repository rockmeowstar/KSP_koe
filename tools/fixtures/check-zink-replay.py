"""Validate an audit and a filtered flight on the stock Linux Zink stand."""
from pathlib import Path
import argparse
import math
import re


def verify(path, filtering, managed=False):
    scenes = (path / "scenes.tsv").read_text()
    if ("flight-captured" not in scenes or "renderer=zink (" not in scenes.lower()
            or "backend=OpenGLCore" not in scenes):
        raise ValueError(f"{path}: expected complete Unity GL-to-Vulkan run")
    log = (path / "KSP.log").read_text(errors="replace")
    if f"[KOE Zink stand] active={filtering}" not in log:
        raise ValueError(f"{path}: no layer confirmation")
    if managed and "[KOE Zink stand] managed=OpenGL via Zink:" not in log:
        raise ValueError(f"{path}: candidate managed route was not observed")
    if re.search(r"GL_INVALID|Validation Error|VK_ERROR_|\[KOE Zink stand\] (?!active=(?:True|False)\b|managed=OpenGL via Zink: Vulkan vertex bindings scoped to recording\b)", log):
        raise ValueError(f"{path}: graphics error")
    rows = [row.split("\t") for row in (path / "zink.tsv").read_text().splitlines()[1:]]
    if not rows or not {"MAINMENU", "FLIGHT"}.issubset({row[1] for row in rows}):
        raise ValueError(f"{path}: no menu or flight counters")
    previous = [0] * 5
    for entry in rows:
        counts = [int(i) for i in entry[3:]]
        if len(counts) != 5 or int(entry[2]) != 1 or any(x < y for x, y in zip(counts, previous)):
            raise ValueError(f"{path}: invalid device or counters {entry}")
        previous = counts
    seen, repeated, sent, constants, omitted = previous
    if not 0 < repeated <= seen or omitted > constants or not filtering and omitted:
        raise ValueError(f"{path}: invalid totals")
    # Vertex reads are independent atomic loads. Require a quiescent observation
    # before presenting a count of commands actually suppressed.
    stable = [r for r in rows if int(r[3]) == int(r[5]) + (int(r[4]) if filtering else 0)]
    if not stable or stable[-1][1]!="FLIGHT":
        raise ValueError(f"{path}: missing consistent counter boundary")
    seen, repeated, sent, constants, omitted = map(int, stable[-1][3:])
    print(path.name, "frame",stable[-1][0], "inspected",seen, "candidates",repeated,
          "forwarded",sent,"saved",seen-sent,"push",constants,"push_saved",omitted)


def flight_signature(path):
    """Require the controlled launch, independent of wall-clock timing."""
    rows = (path / "scenes.tsv").read_text().splitlines()
    events = [line.split(" ", 1)[1] for line in rows]
    selected = []
    for key in ("flight-ready ", "stage-activated", "injected-vertical-speed=", "flight-frames=",
                "met=", "projection-checks=", "flight-captured"):
        matches = [i for i, event in enumerate(events) if event.startswith(key)]
        if len(matches) != 1 or (selected and matches[0] <= selected[-1]):
            raise ValueError(f"{path}: missing, duplicated or unordered {key}")
        selected.append(matches[0])
    ready, _, impulse, frames, flight, projection, _ = [events[i] for i in selected]
    checks = re.fullmatch(r"projection-checks=(\d+) hits=(\d+) bytes=(\d+)", projection)
    if not checks or int(checks[1]) == 0 or checks[1] != checks[2] or int(checks[3]) == 0:
        raise ValueError(f"{path}: failed projection checks")
    quantities = dict(item.split("=", 1) for item in flight.split())
    physics = tuple(float(quantities[k]) for k in ("met", "altitude", "speed", "mach"))
    if not all(math.isfinite(v) for v in physics) or physics[0] <= 0 or physics[3] <= 1:
        raise ValueError(f"{path}: missing supersonic capture")
    settings = (path / "boot-settings.cfg").read_bytes()
    if not settings or frames != "flight-frames=60":
        raise ValueError(f"{path}: expected full diagnostic window and boot settings")
    return (settings, events[0], ready, impulse, frames, projection), physics


def compare_flights(audit, filtered):
    left, control = flight_signature(audit)
    right, candidate = flight_signature(filtered)
    if left != right or any(abs(a - b) > eps for a, b, eps in
                            zip(control, candidate, (0.001, 0.1, 0.1, 0.001))):
        raise ValueError("Different player, settings, launch, projection or physics endpoint")
    print("Matched launch and settings, 60 frames, controlled supersonic endpoint")


if __name__ == "__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("--managed",action="store_true", help="Require the packaged Zink backend")
    parser.add_argument("audit",type=Path)
    parser.add_argument("filtered",type=Path)
    parser.add_argument("--paired", action="store_true", help="Require the same staged launch and physics endpoint")
    args=parser.parse_args()
    verify(args.audit,False)
    verify(args.filtered,True,args.managed)
    if args.paired:
        compare_flights(args.audit, args.filtered)
