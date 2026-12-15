import pathlib
import unittest


class WorkflowContract(unittest.TestCase):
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
        self.assertIn('-p:IsTrimmable=true', content)
        self.assertIn('-p:IsAotCompatible=true', content)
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
