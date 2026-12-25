"""Check the standalone Unity readbacks, including actual renderer selection."""
import argparse
from pathlib import Path
import re


def check(folder, api, device):
    raw = (folder / (api + ".log")).read_text(encoding="utf-8", errors="replace")
    lines = [line.split("KOE_RING ", 1)[1] for line in raw.splitlines() if "KOE_RING " in line]
    if not lines or not lines[0].startswith("renderer=" + device + " ") or lines[-1] != "PASS":
        raise ValueError(f"{api}: unexpected backend or incomplete run")
    for body in ("Dres_Ring.mips.gz", "Jool_Ring.mips.gz"):
        rows = [line for line in lines if line.startswith(body + " ")]
        if len(rows) != 5 or "before-release=" not in rows[0] or "after-release=" not in rows[0]:
            raise ValueError(f"{api} {body}: missing release or readback")
        for row, scale in zip(rows[1:], ("0.027", "0.129", "0.88", "1.3")):
            stats = dict(re.findall(r"([a-z-]+)=([^ ]+)", row))
            if (stats["scale"] != scale or int(stats["nonuniform"]) <= 0
                    or int(stats["outside"]) != 0 or int(stats["max-delta"]) not in (0, 1)
                    or not 0 < int(stats["atlas"]) < int(stats["baseline"])):
                raise ValueError(f"{api}: unexpected result {row}")
        print(device, body, stats["baseline"], "->", stats["atlas"], "bytes, 4 scales passed")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("folder", type=Path)
    args = parser.parse_args()
    check(args.folder, "glcore", "OpenGLCore")
    check(args.folder, "vulkan", "Vulkan")
