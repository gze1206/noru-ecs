import hashlib
import json
from pathlib import Path
import unittest


class MeasurementContractTest(unittest.TestCase):
    def test_spawn_baseline_source_hashes(self):
        # GH-33: 기준 커밋에서 가져온 소스가 바뀌지 않았는지 확인한다.
        root = Path('bench/Noru.Ecs.Bench.Baseline')
        manifest = json.loads((root / 'source-sha256.json').read_text(encoding='utf-8'))
        self.assertEqual(set(manifest), {path.name for path in root.glob('*.cs')})
        self.assertEqual(len(manifest), 12)
        for name, expected in manifest.items():
            content = (root / name).read_bytes().replace(b'\r\n', b'\n')
            self.assertEqual(hashlib.sha256(content).hexdigest(), expected, name)

    def test_recorded_baseline_preserves_partial_status_and_rounds(self):
        # GH-23 AC-4
        # GH-23 AC-5
        # GH-23 AC-6
        path = Path('bench/baseline/2026-12-15-reference.json')
        self.assertTrue(path.is_file(), '기준선 기록이 없다')
        data = json.loads(path.read_text(encoding='utf-8'))
        self.assertEqual(data['status'], 'partial')
        self.assertEqual(data['environment']['hostname'], 'DESKTOP-GOSNBHS')
        self.assertTrue(data['commit'])
        self.assertTrue(data['unmeasured'])
        self.assertEqual(len(data['measurements']), 6)
        for metric in data['measurements']:
            self.assertEqual(len(metric['rounds_a_ms']), 5)
            self.assertEqual(len(metric['rounds_b_ms']), 5)
            self.assertGreater(metric['median_ms'], 0)
            self.assertGreaterEqual(metric['noise_boundary'], 0)
        array = data['array_comparison']
        self.assertEqual(array['environment']['ACLineStatus'], 1)
        self.assertEqual(len(array['ratio_rounds_a']), 5)
        self.assertEqual(len(array['ratio_rounds_b']), 5)
        self.assertLessEqual(array['noise_boundary'], 0.05)

    def test_contract_specifies_measurement_rules(self):
        # GH-23 AC-1
        path = Path('bench/measurement-contract.json')
        self.assertTrue(path.is_file(), '측정 계약 파일이 없다')
        contract = json.loads(path.read_text(encoding='utf-8'))
        self.assertEqual(contract['minimum_free_memory_gib'], 8)
        self.assertEqual(contract['minimum_rounds_per_group'], 5)
        self.assertTrue(contract['preregister_plan_sha256'])
        self.assertTrue(contract['aa_noise_boundary'])
        self.assertEqual(contract['relative_change_floor'], 0.05)
        self.assertEqual(contract['time_regression_warning'], 0.10)
        self.assertEqual(contract['raw_samples_directory'], 'artifacts/bench/')
        self.assertEqual(contract['baseline_directory'], 'bench/baseline/')
        self.assertEqual(contract['summary_directory'], 'docs/perf/')
        self.assertEqual(contract['minimum_goal_upper_ratio'], 1.05)
        self.assertTrue(contract['baseline_change_requires_operator_approval'])
        self.assertTrue(contract['preserve_failed_missing_and_outlier_results'])
        self.assertEqual(contract['known_allocation_excess_caps_bytes_per_1000']['set-resource-struct'], 24000)


if __name__ == '__main__':
    unittest.main()
