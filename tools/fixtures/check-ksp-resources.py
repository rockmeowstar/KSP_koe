import argparse
import statistics
from pathlib import Path


def summarize(root):
    samples = []
    lines = (root / "player-resources.tsv").read_text().splitlines()
    if not lines or len(lines[0].split()) != 6:
        raise ValueError("No player counters")
    for line in lines[1:]:
        tick, resident, peak, anon, swap, cpu = map(float, line.split())
        samples.append((tick, resident, peak, anon, swap, cpu))
    if len(samples) < 3 or not all(
        0 < b[0] - a[0] < 3 and b[5] >= a[5] for a, b in zip(samples, samples[1:])
    ):
        raise ValueError(f"{root}: missing process samples")
    events = {}
    for row in (root / "scenes.tsv").read_text().splitlines():
        time, name = row.split(" ", 1)
        events[name.split(" ")[0].split("=")[0]] = int(time) / 1000
    start, finish = events["flight-ready"], events["flight-captured"]
    if finish <= start or "stage-activated" not in events:
        raise ValueError("Launch incomplete")
    # The fixture starts after engine initialization. Anchor the final event at
    # the scenes file's write time and cross-check with the database event.
    # Keep original evidence timestamps when archiving runs.
    samples_end = (root / "player-resources.tsv").stat().st_mtime
    origin = (root / "scenes.tsv").stat().st_mtime - finish
    db_time = int((root / "database.tsv").read_text().split()[0]) / 1000
    db_epoch = (root / "database.tsv").stat().st_mtime - db_time
    if abs(origin - db_epoch) > 1:
        raise ValueError(f"{root}: independent startup clocks differ")
    endpoint = samples[-1][0]
    flight = [row for row in samples if start+2 <= row[0]-endpoint+samples_end-origin <= finish-2]
    if len(flight) < 10 or not 0 <= samples_end - origin - finish <= 15:
        raise ValueError(f"{root}: flight coverage or end of run is invalid")
    seconds = flight[-1][0]-flight[0][0]
    cpu_pct = (flight[-1][5]-flight[0][5])/seconds  # 100 Hz USER_HZ in the isolated image
    return (max(row[2] for row in samples)/1024, statistics.median(row[1] for row in flight)/1024,
            statistics.median(row[3] for row in flight)/1024, max(row[4] for row in samples)/1024, cpu_pct)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Read per-player procfs samples from the isolated Linux stand.")
    parser.add_argument("folders", type=Path, nargs="+")
    args = parser.parse_args()
    print("run peak_RSS_MiB median_flight_RSS_MiB median_flight_RssAnon_MiB peak_swap_MiB process_CPU_percent")
    for folder in args.folders:
        print(folder.name, *(f"{v:.2f}" for v in summarize(folder)))
