import csv
import unittest
from datetime import datetime, timedelta, timezone
from pathlib import Path
from tempfile import TemporaryDirectory

from Scripts.wilds_windows import report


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
