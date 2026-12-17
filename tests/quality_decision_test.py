import importlib.util
import json
import math
import pathlib
import subprocess
import sys
import tempfile
import unittest

PATH = pathlib.Path(__file__).resolve().parents[1] / "bench/scripts/quality_decision.py"
SPEC = importlib.util.spec_from_file_location("quality_decision", PATH)
quality = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(quality)


def pairs(n=5, reference=100.0, candidate=105.0):
    return [{"order": "AB", "reference": reference,
             "candidate": candidate} for i in range(n)]


def sample(n=5):
    return {"target": 1.10, "initial_rounds": 5, "aa": pairs(n, 100, 101), "ab": pairs(n, 100, 105)}


class QualityDecisionTests(unittest.TestCase):
    def test_target_and_noise(self):
        result = quality.evaluate(sample())
        self.assertEqual("below_target", result["status"])
        self.assertAlmostEqual(1.05, result["ratio"])
        self.assertAlmostEqual(.01, result["noise"])
        self.assertAlmostEqual(.05, result["claim_threshold"])

    def test_failed_target(self):
        data = sample()
        data["ab"] = pairs(candidate=115)
        self.assertEqual("above_target", quality.evaluate(data)["status"])

    def test_noise_requires_more_and_then_inconclusive(self):
        data = sample()
        data["aa"] = pairs(candidate=115)
        self.assertEqual("more_rounds", quality.evaluate(data)["status"])
        data["aa"] = pairs(10, candidate=115)
        data["ab"] = pairs(10)
        self.assertEqual("inconclusive", quality.evaluate(data)["status"])
        data.update(initial_rounds=7, aa=pairs(7, candidate=115), ab=pairs(7))
        self.assertEqual("more_rounds", quality.evaluate(data)["status"])
        data.update(aa=pairs(14, candidate=115), ab=pairs(14))
        self.assertEqual("inconclusive", quality.evaluate(data)["status"])

    def test_reject_incomplete_invalid_or_reordered_samples(self):
        for value in (0, -1, math.inf, math.nan, None, True):
            data = sample()
            data["ab"][0]["reference"] = value
            with self.subTest(value=value), self.assertRaises(ValueError):
                quality.evaluate(data)
        for data in (dict(sample(), aa=pairs(4)), dict(sample(), ab=pairs(6)), dict(sample(), target=1.0), dict(sample(), initial_rounds=7), dict(sample(), aa=pairs(6), ab=pairs(6)), dict(sample(), aa=pairs(11), ab=pairs(11))):
            with self.subTest(data=data), self.assertRaises(ValueError):
                quality.evaluate(data)
        data = sample()
        data["ab"][1]["order"] = "BA"
        with self.assertRaises(ValueError):
            quality.evaluate(data)

    def test_ratio_of_round_medians_and_all_rounds_preserved(self):
        data = sample()
        data["ab"] = [{"order": "AB", "reference": a, "candidate": b}
                      for i, (a, b) in enumerate([(10, 11), (100, 101), (1000, 1020), (10000, 10300), (100000, 104000)])]
        result = quality.evaluate(data)
        self.assertAlmostEqual(1.02, result["ratio"])
        self.assertEqual(5, result["rounds"])

    def test_cli_accepts_json_and_rejects_invalid_input(self):
        with tempfile.TemporaryDirectory() as folder:
            path = pathlib.Path(folder) / "rounds.json"
            path.write_text(json.dumps(sample()), encoding="utf-8")
            result = subprocess.run([sys.executable, str(PATH), str(path)], capture_output=True, text=True)
            self.assertEqual(0, result.returncode, result.stderr)
            self.assertEqual("below_target", json.loads(result.stdout)["status"])
            path.write_text("{}", encoding="utf-8")
            invalid = subprocess.run([sys.executable, str(PATH), str(path)], capture_output=True, text=True)
            self.assertEqual(2, invalid.returncode)
            self.assertFalse(invalid.stdout)


if __name__ == "__main__":
    unittest.main()
