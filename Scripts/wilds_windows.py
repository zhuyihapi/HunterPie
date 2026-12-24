"""Offline, local-only analysis for #5. Pass first summary segments, one per run."""
import argparse
import csv
import json
import math
import re
from bisect import bisect_left, bisect_right
from collections import Counter
from datetime import datetime, timezone
from pathlib import Path
from statistics import median

GAME = "MonsterHunterWilds"
TICKS_PER_SECOND = 10_000_000
STAMP = re.compile(r"([0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2})(?:[.]([0-9]{1,7}))?(Z|[+-][0-9]{2}:[0-9]{2})")


def timestamp(row):
    # Parse the fraction separately to preserve the seventh digit (100 ns).
    match = STAMP.fullmatch(row["utc"])
    if not match:
        raise ValueError("invalid recorder timestamp")
    seconds, fraction, offset = match.groups()
    value = datetime.fromisoformat(seconds + offset.replace("Z", "+00:00")).astimezone(timezone.utc)
    whole = (value.toordinal() - 1) * 86400 + value.hour * 3600 + value.minute * 60 + value.second
    return whole * TICKS_PER_SECOND + int((fraction or "").ljust(7, "0"))


def read(base, suffix=""):
    stem = base.stem + suffix
    files = [base.with_name(stem + ".csv")]
    files.extend(sorted(base.parent.glob(stem + ".part*.csv")))
    for part, path in enumerate(files, 1):
        if part > 1 and path.name != f"{stem}.part{part:06d}.csv":
            raise ValueError("missing segment")
        with path.open(encoding="utf-8-sig", newline="") as stream:
            reader = csv.DictReader(stream)
            if suffix != ".events":
                yield from reader
                continue
            header = reader.fieldnames
            if not header or header[0] not in ("utc", "utc_v2"):
                raise ValueError("unsupported events header")
            compact = header[0] == "utc_v2"
            for event in reader:
                if compact:
                    stamp = event.pop("utc_v2")
                    if stamp.startswith("@"):
                        continue  # Only Candidate rows can be compact.
                    event["utc"] = stamp
                yield event


def number(row, key):
    value = float(row[key])
    if not math.isfinite(value) or value < 0:
        raise ValueError("invalid counter")
    return value


def select(base, route, profile):
    # Disallow mixed-mode sessions for ordinary comparisons. Profile runs
    # require explicit boundaries and are only used for allocation attribution.
    if re.search(r"\.part\d+$", base.stem):
        raise ValueError("expected first segment")
    if not profile and any(base.parent.glob(base.stem + ".allocations-*.csv")):
        raise ValueError("profiled session")
    monsters, party = {"five": (5, 1), "four": (2, 4), "eight": (1, 8)}[route]
    longest, current = [], []
    longest_ms = current_ms = 0
    previous_end = None
    for row in read(base):
        row["end"] = timestamp(row)
        row["ms"] = number(row, "interval_ms")
        # Durations are rounded to 0.1 ms. Bind adjacent rows before filtering
        # so every event belongs to exactly one (start, end] interval.
        estimate = row["end"] - round(row["ms"] * 10_000)
        continuous = (previous_end is not None and previous_end <= row["end"]
                      and abs(estimate - previous_end) <= TICKS_PER_SECOND // 10)
        row["start"] = previous_end if continuous else estimate
        previous_end = row["end"]
        matches = (row["game"] == GAME and int(row["monster_count"]) == monsters
                   and int(row["party_size"]) == party and row["ms"] > 0)
        if profile and not (profile[0] <= row["start"] and row["end"] <= profile[1]):
            matches = False
        if not matches or not continuous:
            if current_ms > longest_ms:
                longest, longest_ms = current, current_ms
            current, current_ms = [], 0
        if matches:
            current.append(row)
            current_ms += row["ms"]
    rows = current if current_ms > longest_ms else longest
    if not rows:
        raise ValueError("no matching intervals")
    return rows


def metrics(rows, transitions):
    def total(key):
        return sum(number(row, key) for row in rows)

    ms = sum(row["ms"] for row in rows)
    scans = total("scan_count")
    if not rows or not scans:
        raise ValueError("no scans")
    maxima = sorted(number(row, "scan_max_ms") for row in rows if int(row["scan_count"]))
    eligible = [row for row in rows if 900 <= row["ms"] <= 1100 and
                int(row["overlay_intervals"]) > 0 and not int(row.get("coalesced_ticks", 0))]
    gaps = [row for row in eligible if number(row, "overlay_max_ms") > 100]
    ordered = sorted(number(row, "overlay_max_ms") for row in eligible)
    result = {
        "seconds": ms / 1000,
        "cpu_pct": sum(number(r, "cpu_pct") * r["ms"] for r in rows) / ms,
        "mib_s": total("allocated_mib") * 1000 / ms,
        "scan_ms": sum(number(r, "scan_avg_ms") * number(r, "scan_count") for r in rows) / scans,
        "p95_interval_scan_max_ms": maxima[math.ceil(len(maxima) * .95) - 1],
        "pause_ms_s": total("gc_pause_ms") * 1000 / ms,
        "gen2": int(total("gc2")),
        "config_writes": int(total("config_writes")),
        "hud_windows": len(eligible),
        "excluded_hud_windows": len(rows) - len(eligible),
        "gap_pct": len(gaps) * 100 / len(eligible) if eligible else None,
    }
    for percentile in (50, 90, 95, 99, 100):
        index = (len(ordered) * percentile + 99) // 100
        result[f"p{percentile}_overlay_max_ms"] = ordered[index - 1] if ordered else None
    result["gap_windows"] = len(gaps)
    result["gaps_without_pause"] = sum(number(row, "gc_pause_ms") == 0 for row in gaps)
    result["overlay_max_ms_counts"] = sorted(Counter(ordered).items())
    if transitions is not None:
        def changed(row):
            index = bisect_right(transitions, row["start"])
            return index < len(transitions) and transitions[index] <= row["end"]
        result["bar_change_windows"] = sum(map(changed, eligible))
        result["bar_changes_with_gap"] = sum(map(changed, gaps))
    return result


def bars(base):
    if not base.with_name(base.stem + ".events.csv").exists():
        return None
    state, transitions = {}, []
    for event in read(base, ".events"):
        if event["step"] == "Loss":
            return None
        if event["step"] != "Bar":
            continue
        key = event["stage_epoch"], event["entity"]
        visible = event["reason"] == "BarVisible"
        if key in state and visible != state[key]:
            transitions.append(timestamp(event))
        state[key] = visible
    return sorted(transitions)


def report(base, route, capture=0):
    if capture < 0:
        raise ValueError("invalid capture")
    if capture:
        suffix = f".allocations-{capture:03d}"
        limits = [r for r in read(base, suffix) if r["event"] in ("start", "disable", "expired", "stop")]
        if len(limits) != 2 or limits[0]["event"] != "start" or limits[1]["event"] == "start":
            raise ValueError("incomplete profile")
        rows = select(base, route, (timestamp(limits[0]), timestamp(limits[1])))
        counts = Counter()
        merged = 0
        for row in read(base, suffix):
            if row["game"] != GAME or not (rows[0]["start"] < timestamp(row) <= rows[-1]["end"]):
                continue
            if row["event"] == "sample":
                counts[row["type"]] += int(row["samples"])
            elif row["event"] == "sample_merge":
                merged += int(row["samples"])
        return {"profile_seconds": sum(r["ms"] for r in rows) / 1000, "merged": merged,
                "ticks": counts.total(), "top_types": counts.most_common(15)}

    rows = select(base, route, None)
    transitions = bars(base)
    if route in ("five", "four"):
        return metrics(rows, transitions)

    # Assign whole intervals by midpoint. Never prorate discrete collections.
    ends, elapsed = [], 0
    for row in rows:
        elapsed += row["ms"]
        ends.append(elapsed)
    if elapsed < 900000:
        raise ValueError("short hunt")
    cuts = [0] + [bisect_left(ends, boundary) for boundary in range(180000, 900001, 180000)]
    for i in range(1, len(cuts)):
        k = cuts[i]
        if ends[k] - 180000*i <= rows[k]["ms"] / 2:
            cuts[i] += 1
        if cuts[i] == 0 or abs(ends[cuts[i]-1] - 180000*i) > 1100:
            raise ValueError("coalesced boundary")
    blocks = [metrics(rows[a:b], transitions) for a, b in zip(cuts, cuts[1:])]
    result = metrics(rows[:cuts[-1]], transitions)
    first, last = blocks[0]["mib_s"], blocks[-1]["mib_s"]
    result.update(late_mib_s=last, growth_pct=100*(last/first-1) if first else None, blocks=blocks)
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("route", choices=("five", "four", "eight"))
    parser.add_argument("summaries", nargs="+", type=Path)
    parser.add_argument("--profile", type=int, default=0, help="allocation capture number for attribution only")
    args = parser.parse_args()
    try:
        runs = [report(path, args.route, args.profile) for path in args.summaries]
    except (OSError, ValueError, KeyError, IndexError, TypeError, csv.Error):
        parser.error("Check input segments, mode, workload and duration. See Docs/WildsWindows.md.")
    spread = {}
    if len(runs) > 1 and not args.profile:
        for key in runs[0]:
            values = [row.get(key) for row in runs]
            if all(isinstance(v, (int, float)) for v in values):
                spread[key] = [min(values), median(values), max(values)]
    print(json.dumps({"runs": runs, "min_median_max": spread}, indent=2, allow_nan=False))


if __name__ == "__main__":
    main()
