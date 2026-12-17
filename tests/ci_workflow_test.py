import pathlib
import unittest
import yaml


class WorkflowContract(unittest.TestCase):
    def test_pull_request_executes_required_steps_on_each_os(self):
        # GH-22 AC-1
        # GH-22 AC-2
        # GH-22 AC-3
        # GH-22 AC-4
        # GH-22 AC-5
        workflow = yaml.load(pathlib.Path('.github/workflows/ci.yml').read_text(encoding='utf-8'), Loader=yaml.BaseLoader)
        self.assertIn('pull_request', workflow['on'])
        job = workflow['jobs']['contract']
        self.assertEqual(set(job['strategy']['matrix']['os']), {'ubuntu-latest', 'windows-latest'})
        self.assertEqual(job['runs-on'], '${{ matrix.os }}')
        runs = [step['run'] for step in job['steps'] if 'run' in step and 'if' not in step and step.get('continue-on-error', 'false') != 'true']
        self.assertIn('dotnet run --project tests/ContractTests -c Release', runs)
        self.assertIn('dotnet run --project tests/ContractTests -c Release -p:TestTfm=net8.0 -p:NoruEcsTfm=netstandard2.1', runs)
        self.assertIn('dotnet run --project tests/GeneratorTests -c Release', runs)
        self.assertIn('dotnet build src/Noru.Ecs/Noru.Ecs.csproj -c Release -f net11.0 -p:NoruEcsAnalyze=true -warnaserror', runs)
        self.assertTrue(any('PyYAML==6.0.3' in run for run in runs))

    def test_measurement_contract_runs_in_ci(self):
        # GH-23 AC-1
        workflow = yaml.load(pathlib.Path('.github/workflows/ci.yml').read_text(encoding='utf-8'), Loader=yaml.BaseLoader)
        steps = workflow['jobs']['contract']['steps']
        self.assertTrue(any(step.get('run') == 'python -m unittest tests/measurement_contract_test.py' and 'if' not in step for step in steps))

    def test_ci_contract(self):
        workflow = pathlib.Path('.github/workflows/ci.yml')
        self.assertTrue(workflow.exists(), 'PR CI workflow must exist')
        content = workflow.read_text(encoding='utf-8')
        # GH-22 AC-1
        self.assertIn('windows-latest', content)
        self.assertIn('ubuntu-latest', content)
        self.assertIn('dotnet run --project tests/ContractTests -c Release', content)
        # GH-22 AC-2
        self.assertIn('-p:TestTfm=net8.0 -p:NoruEcsTfm=netstandard2.1', content)
        # GH-22 AC-3
        self.assertIn('dotnet run --project tests/GeneratorTests -c Release', content)
        # GH-22 AC-4
        self.assertIn('ApiSurface.Verify()', pathlib.Path('tests/ContractTests/Program.cs').read_text(encoding='utf-8'))
        # GH-22 AC-5
        self.assertIn('-warnaserror', content)

    def test_analyzers_are_limited_to_library_target(self):
        # GH-22 AC-5
        content = pathlib.Path('.github/workflows/ci.yml').read_text(encoding='utf-8')
        project = pathlib.Path('src/Noru.Ecs/Noru.Ecs.csproj').read_text(encoding='utf-8')
        self.assertIn('-p:NoruEcsAnalyze=true', content)
        self.assertNotIn('-p:IsAotCompatible=true', content)
        self.assertIn("'$(NoruEcsAnalyze)' == 'true' and '$(TargetFramework)' == 'net11.0'", project)
        self.assertIn('<IsAotCompatible>true</IsAotCompatible>', project)
        self.assertIn('<IsTrimmable>true</IsTrimmable>', project)


if __name__ == '__main__':
    unittest.main()
