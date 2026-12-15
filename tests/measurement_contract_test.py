import json
from pathlib import Path
import unittest


class MeasurementContractTest(unittest.TestCase):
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


if __name__ == '__main__':
    unittest.main()
