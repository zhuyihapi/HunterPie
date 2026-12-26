import csv
import unittest
from datetime import datetime, timedelta, timezone
from pathlib import Path
from tempfile import TemporaryDirectory

from Scripts.wilds_windows import report, timestamp


def utc(seconds):
    return (datetime.fromtimestamp(0, timezone.utc) + timedelta(seconds=seconds)).isoformat()


def sample(i, **changes):
    return dict(dict(utc=utc(i), game="MonsterHunterWilds", monster_count=5, party_size=1,
                     interval_ms=1000, cpu_pct=2, allocated_mib=10, scan_count=20,
                     scan_avg_ms=2, scan_max_ms=7, gc_pause_ms=3, gc2=0,
                     overlay_intervals=60, overlay_max_ms=25, config_writes=0), **changes)


class WildsWindowsTest(unittest.TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.path = Path(folder.name) / "test.csv"

    def write(self, rows, suffix=""):
        with self.path.with_suffix(suffix + ".csv").open("w", newline="") as stream:
            writer = csv.DictWriter(stream, fieldnames=rows[0])
            writer.writeheader()
            writer.writerows(rows)

    def test_four_member_distribution(self):
        rows = [sample(i, party_size=4, monster_count=2, overlay_max_ms=i) for i in range(1, 103)]
        rows[100]["gc_pause_ms"] = 0
        rows[101]["overlay_intervals"] = 0
        self.write(rows)
        result = report(self.path, "four")
        self.assertEqual(result["p99_overlay_max_ms"], 100)
        self.assertEqual(result["overlay_max_ms_counts"][-1], (101, 1))
        self.assertEqual(result["gap_windows"], 1)
        self.assertEqual(result["gaps_without_pause"], 1)

    def test_optional_trace_columns_leave_ordinary_metrics_unchanged(self):
        prefix = ("utc game render_mode wpf_tier interval_ms cpu_pct working_set_mib private_mib allocated_mib "
                  "gc_pause_ms ui_delay_max_ms scan_count scan_avg_ms scan_max_ms settings_hits settings_misses "
                  "settings_max_ms monster_count party_size gc0 gc1 gc2 config_writes dispatcher_ms "
                  "overlay_intervals overlay_avg_ms overlay_max_ms").split()
        trace = ("callback_max_ms callback_end_ms last_scan_ms probe_enqueue_ms probe_start_ms "
                 "last_layout_ms last_series_ms").split()
        results = []
        for markers in ([], trace):
            header = prefix + markers + ["method_name_losses", "coalesced_ticks"]
            rows = [dict.fromkeys(header, 0) | sample(i, overlay_max_ms=gap)
                    for i, gap in [(1, 101), (2, 25)]]
            if markers:
                rows[1]["callback_max_ms"] = 149
            self.write(rows[:1])
            self.write(rows[1:], ".part000002")
            results.append(report(self.path, "five"))
        self.assertEqual(results[0]["gap_windows"], 1)
        self.assertEqual(*results)

    def test_weights_and_rotated_summary(self):
        self.write([sample(1), sample(2, monster_count=4), sample(3)])
        self.write([sample(5, interval_ms=2000, cpu_pct=5, scan_count=10, scan_avg_ms=5,
                           allocated_mib=26)], ".part000002")
        result = report(self.path, "five")
        self.assertEqual((result["seconds"], result["cpu_pct"], result["mib_s"], result["scan_ms"]),
                         (3, 4, 12, 3))
        self.assertEqual(result["excluded_hud_windows"], 1)

    def test_complete_blocks_and_hud_alignment(self):
        rows = [sample(i, monster_count=1, party_size=8, allocated_mib=12 if i > 720 else 10)
                for i in range(1, 901)]
        rows[179].update(gc2=2, overlay_max_ms=101)
        rows[180].update(gc2=3)
        self.write(rows)
        self.write([dict(utc=utc(i), step="Bar", entity=1, stage_epoch=1, reason=reason)
                    for i, reason in [(1, "BarVisible"), (180, "BarDisabled")]], ".events")
        result = report(self.path, "eight")
        self.assertAlmostEqual(result["growth_pct"], 20)
        self.assertEqual(result["gen2"], 5)
        self.assertEqual(result["blocks"][0]["gen2"], 2)
        self.assertEqual(result["bar_changes_with_gap"], 1)
        self.assertEqual(result["bar_change_windows"], 1)
        self.write(rows[:400] + rows[401:])
        with self.assertRaises(ValueError):
            report(self.path, "eight")

    def test_attribution_is_separate(self):
        self.write([sample(1), sample(2)])
        self.write([dict(utc=utc(i), game="MonsterHunterWilds", event=event, type="Sample", samples=4)
                    for i, event in [(0, "start"), (1, "sample"), (2, "expired")]], ".allocations-001")
        with self.assertRaises(ValueError):
            report(self.path, "five")
        profile = report(self.path, "five", 1)
        self.assertEqual(profile["top_types"], [("Sample", 4)])
        self.assertNotIn("cpu_pct", profile)

    def test_missing_segment_and_empty_overlay(self):
        self.write([sample(1, overlay_intervals=0)])
        self.assertIsNone(report(self.path, "five")["gap_pct"])
        self.write([sample(2)], ".part000003")
        with self.assertRaises(ValueError):
            report(self.path, "five")

    def test_rotated_event_formats_and_tick_boundaries(self):
        def stamp(second, ticks=0):
            return f"1970-01-01T00:00:{second:02d}.{ticks:07d}Z"

        def event(header, when, reason, step="Bar"):
            return {header: when, "last_utc": when, "stage": 7, "stage_epoch": 1,
                    "entity": 1, "monster_id": 42, "step": step, "reason": reason, "count": 1}

        self.assertEqual(timestamp({"utc": stamp(1, 1)}) - timestamp({"utc": stamp(1)}), 1)
        self.write([sample(1, utc=stamp(1), overlay_max_ms=101), sample(2, utc=stamp(2))])
        for header in ("utc", "utc_v2"):
            for tick in (0, 1):
                with self.subTest(header=header, tick=tick):
                    self.write([event(header, stamp(0), "BarVisible")], ".events")
                    rows = [event("utc_v2", stamp(1, tick), "BarDisabled")]
                    candidate = dict(zip(rows[0], "@1,0,7,1,1,,,M,1".split(",")))
                    self.write([candidate, *rows, candidate], ".events.part000002")
                    result = report(self.path, "five")
                    self.assertEqual(result["bar_change_windows"], 1)
                    self.assertEqual(result["bar_changes_with_gap"], 1 - tick)
        self.write([candidate, *rows, event("utc_v2", stamp(2), "Dropped", "Loss")],
                   ".events.part000002")
        self.assertNotIn("bar_change_windows", report(self.path, "five"))

    def test_rounded_durations_share_one_boundary_across_blocks(self):
        for boundary in (1, 180):
            route = "five" if boundary == 1 else "eight"
            counts = {} if boundary == 1 else {"monster_count": 1, "party_size": 8}
            for offset, tick, with_gap in ((.00004, 1, 1), (-.00004, 0, 0)):
                with self.subTest(boundary=boundary, offset=offset):
                    rows = [sample(i, **counts) for i in range(1, 3 if boundary == 1 else 901)]
                    rows[boundary].update(utc=utc(boundary + 1 + offset)[:26] + "0Z", overlay_max_ms=101)
                    self.write(rows[:boundary])
                    self.write(rows[boundary:], ".part000002")
                    when = utc(boundary)[:19] + f".{tick:07d}Z"
                    self.write([dict(utc_v2=time, step="Bar", entity=1, stage_epoch=1, reason=reason)
                                for time, reason in [(utc(0), "BarVisible"), (when, "BarDisabled")]], ".events")
                    result = report(self.path, route)
                    self.assertEqual(result["bar_change_windows"], 1)
                    self.assertEqual(result["bar_changes_with_gap"], with_gap)
                    self.assertEqual(result["seconds"], len(rows))
                    if boundary == 180:
                        self.assertEqual([b["bar_change_windows"] for b in result["blocks"]],
                                         [1 - with_gap, with_gap, 0, 0, 0])

    def test_excluded_rows_still_bound_the_next_window_until_a_discontinuity(self):
        for excluded in ({"overlay_intervals": 0}, {"monster_count": 4}):
            self.write([sample(1, **excluded), sample(1.99996, overlay_max_ms=101)])
            self.write([dict(utc=utc(i), step="Bar", entity=1, stage_epoch=1, reason=reason)
                        for i, reason in [(0, "BarVisible"), (1, "BarDisabled")]], ".events")
            self.assertEqual(report(self.path, "five")["bar_change_windows"], 0)
        self.write([sample(1, monster_count=4), sample(4)])
        self.write([dict(utc=utc(i), step="Bar", entity=1, stage_epoch=1, reason=reason)
                    for i, reason in [(0, "BarVisible"), (2, "BarDisabled")]], ".events")
        self.assertEqual(report(self.path, "five")["bar_change_windows"], 0)
