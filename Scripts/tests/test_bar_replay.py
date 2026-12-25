import unittest

from Scripts.bar_replay import summarize


class BarReplayTest(unittest.TestCase):
    def setUp(self):
        self.lines = ["BUILD,200", "BAR,cold,0,400,0,1,2,0", "FILL,cold,1"]
        for phase in ("steady", "warm"):
            self.lines.extend(f"BAR,{phase},{i},{i + 1},1048576,1,2,0" for i in range(60))
            self.lines.extend(f"WINDOW,{phase},{i},{gap}" for i, gap in enumerate((100, 250, 251)))
        self.lines.extend(["FILL,warm,0", "PASS correct part and status contexts"])

    def test_counts_and_percentiles(self):
        result = summarize(self.lines)
        self.assertEqual(result["cold"]["worst_ms"], 400)
        warm = result["warm"]
        self.assertEqual((warm["p95_ms"], warm["ui_mib"]), (57, 1))
        self.assertEqual((warm["windows"], warm["above_100"], warm["above_250"]), (3, 2, 1))
        self.assertEqual((warm["compact_p95_ms"], warm["despawn_p95_ms"]), (55, 59))

    def test_rejects_incomplete_and_invalid_runs(self):
        for lines in (self.lines[:-1], self.lines[:4] + self.lines[5:], self.lines + ["BAR,warm,60,nan,0,0,0,0"]):
            with self.assertRaises(ValueError):
                summarize(lines)
