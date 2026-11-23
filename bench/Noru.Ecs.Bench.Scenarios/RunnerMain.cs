using System.Runtime.InteropServices;

namespace Noru.Ecs.Bench;

/// <summary>콘솔 진입점(JIT, NativeAOT 공용). 기본 매트릭스를 돌리고 JSON 줄로 출력한다.</summary>
public static class RunnerMain
{
    public static void Run(string? outPath, string mode)
    {
        Console.WriteLine($"# runner mode={mode} runtime={RuntimeInformation.FrameworkDescription} os={RuntimeInformation.OSDescription} arch={RuntimeInformation.ProcessArchitecture}");
        var lines = new List<string>();
        // 프로세스 첫 측정이 CPU 클럭 상승·JIT 초기화에 걸리지 않도록 한 번 돌리고 버린다.
        ScenarioRunner.Measure(NoruScenarios.Create("move/copyquery"), 10_000, minWarmupMs: 1000);
        // 환경 변수 BENCH_FILTER(시나리오 이름 정규식)로 일부만 돌릴 수 있다.
        var filter = Environment.GetEnvironmentVariable("BENCH_FILTER");
        foreach (var (name, n) in ScenarioRunner.DefaultMatrix())
        {
            if (!string.IsNullOrEmpty(filter) && !System.Text.RegularExpressions.Regex.IsMatch(name, filter)) continue;
            var r = ScenarioRunner.Measure(NoruScenarios.Create(name), n);
            string json = ScenarioRunner.ToJson(r);
            Console.WriteLine(json);
            lines.Add(json);
        }
        if (outPath != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
            File.WriteAllText(outPath, "{\"mode\":\"" + mode + "\",\"runtime\":\"" + RuntimeInformation.FrameworkDescription + "\",\"results\":[\n" + string.Join(",\n", lines) + "\n]}\n");
        }
    }
}
