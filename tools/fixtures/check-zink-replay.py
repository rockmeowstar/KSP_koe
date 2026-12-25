"""Validate an audit and a filtered flight on the stock Linux Zink stand."""
from pathlib import Path
import argparse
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


if __name__ == "__main__":
    parser=argparse.ArgumentParser()
    parser.add_argument("--managed",action="store_true", help="Require the packaged Zink backend")
    parser.add_argument("audit",type=Path)
    parser.add_argument("filtered",type=Path)
    args=parser.parse_args()
    verify(args.audit,False)
    verify(args.filtered,True,args.managed)
