"""Compare KSP database observations made by UnixPngAudit, one directory per launch."""
import argparse
import re
from pathlib import Path
from collections import Counter


def check(root):
    lines = (root / "png.tsv").read_text(encoding="utf-8-sig").splitlines()
    if not lines or any(len(line.split("\t")) != 16 for line in lines):
        raise ValueError(f"{root}: missing or malformed PNG inventory")
    if not any(line.split("\t")[4] == "True" and line.split("\t")[-1] != "0" * 32 for line in lines):
        raise ValueError(f"{root}: no readable texture data")
    if not re.search(r"^\d+ (?:menu|flight)-captured$", (root / "scenes.tsv").read_text(), re.M):
        raise ValueError(f"{root}: no menu capture")
    log = (root / "KSP.log").read_text(errors="replace")
    if "Unity 2019.4.18f1" not in log or "Selected 1.12.5" not in log:
        raise ValueError(f"{root}: unexpected runtime")
    stats = (root / "database.tsv").read_text().split()
    if len(stats) != 5:
        raise ValueError(f"{root}: missing database timing or resources")
    return Counter(lines), stats, log


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("control", type=Path)
    parser.add_argument("runs", nargs="+", type=Path)
    parser.add_argument("--mode", choices=["warm", "cold", "mixed", "damaged", "disabled", "fallback"], required=True)
    args = parser.parse_args()
    reference, _, baseline = check(args.control)
    if "[KOE PNG]" in baseline:
        raise ValueError("The control enabled a cache")
    for root in args.runs:
        rows, metrics, log = check(root)
        if rows != reference:
            changes = list((rows - reference) + (reference - rows))
            raise ValueError(f"{root}: {len(changes)} mismatches, first {changes[:2]}")
        reports = re.findall(r"\[KOE PNG\] hits=(\d+) misses=(\d+) rejected=(\d+) bytes=(\d+)", log)
        if args.mode in ("disabled", "fallback"):
            if reports or ("[KOE PNG]" in log) != (args.mode == "fallback"):
                raise ValueError(f"{root}: unexpected cache state")
        else:
            if len(reports) != 1:
                raise ValueError(f"{root}: missing cache report")
            hits, misses, rejected, size = map(int, reports[0])
            if (hits + misses != sum(c for row, c in rows.items() if row.startswith("Squad/Parts/@thumbs/"))
                    or size != hits * 65536 or not hits
                    or (args.mode == "warm") != (misses == 0)
                    or (args.mode == "damaged") != (rejected > 0)
                    or (args.mode == "cold" and hits > misses)
                    or (args.mode == "mixed" and not misses)):
                raise ValueError(f"{root}: unexpected replay counters {reports}")
        print(root.name, sum(rows.values()), "PNG records", *metrics, reports or "stock encoder")
