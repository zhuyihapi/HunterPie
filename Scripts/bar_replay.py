"""Summarize local HUNTERPIE_BAR_REPLAY output without logging paths or identifiers."""
import argparse
import csv
import json
from math import ceil, isfinite
from pathlib import Path
from statistics import mean, median


def summarize(lines):
    rows = {"cold": [], "steady": [], "warm": []}
    windows = {phase: [] for phase in rows}
    build = None
    stale = {}
    completed = False
    for row in csv.reader(lines):
        if row == ["PASS correct part and status contexts"]:
            completed = True
            continue
        if row and row[0] == "FILL":
            stale[row[1]] = int(row[2])
            continue
        if not row or row[0] not in ("BUILD", "BAR", "WINDOW"):
            continue
        values = [float(n) for n in row[1 if row[0] == "BUILD" else 3:]]
        if any(not isfinite(n) or n < 0 for n in values):
            raise ValueError("Invalid measurement")
        if row[0] == "BUILD":
            build, = values
            continue
        target = (rows if row[0] == "BAR" else windows)[row[1]]
        if int(row[2]) != len(target):
            raise ValueError("Missing or duplicate sample")
        target.append(values)
    if not completed or build is None or [len(samples) for samples in rows.values()] != [1, 60, 60]:
        raise ValueError("Incomplete replay")

    result = {"construction_ms": build}
    for phase, samples in rows.items():
        latency, allocated, binding, layout, pause = zip(*samples, strict=True)
        gaps = [gap for gap, in windows[phase]]
        if phase != "cold" and not gaps:
            raise ValueError("No complete callback windows")
        if phase != "steady" and not 0 <= stale.get(phase, -1) <= len(samples):
            raise ValueError("Invalid fill count")
        result[phase] = dict(
            stale_fill=stale.get(phase), samples=len(samples), p95_ms=sorted(latency)[ceil(.95 * len(samples)) - 1],
            worst_ms=max(latency), ui_mib=round(mean(allocated) / 1048576, 3),
            bind_ms=round(median(binding), 3), layout_ms=round(median(layout), 3),
            gc_ms=round(mean(pause), 3), windows=len(gaps),
            above_100=sum(gap > 100 for gap in gaps), above_250=sum(gap > 250 for gap in gaps),
            max_gap_ms=max(gaps, default=None))
        if phase == "warm":
            # Six decisions per cycle. Each complete window contributes once
            # above, even when several transitions land in the same second.
            for label, steps in (("compact", (0,)), ("switch", (1, 2, 3, 5)), ("despawn", (4,))):
                group = sorted(t for i, t in enumerate(latency) if i % 6 in steps)
                result[phase][label + "_p95_ms"] = group[ceil(.95 * len(group)) - 1]
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("logs", nargs="+", type=Path)
    args = parser.parse_args()
    print(json.dumps([summarize(log.read_text(encoding="utf-8-sig").splitlines()) for log in args.logs], indent=2))
