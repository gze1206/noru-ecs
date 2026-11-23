using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Noru.Ecs.Bench;

/// <summary>
/// 시나리오 목록. 백엔드 이름은 결과 JSON 형식을 유지하려고 남겼다(지금은 archetype 하나).
/// 3단계에서는 legacy(커밋 29c200c의 타입별 저장소)를 나란히 쟀고, 결과 수용 뒤 그 사본을 지웠다.
/// </summary>
public static class Catalog
{
    public const string Archetype = "archetype";

    public static IEnumerable<BenchScenario> All(string backend) => backend switch
    {
        Archetype => NoruScenarios.All(),
        _ => throw new ArgumentException("unknown backend " + backend),
    };

    public static BenchScenario Create(string backend, string name) =>
        All(backend).FirstOrDefault(s => s.Name == name) ?? throw new ArgumentException($"unknown scenario {backend}/{name}");

    public static bool Exists(string backend, string name) => All(backend).Any(s => s.Name == name);

    /// <summary>러너 기본 매트릭스: sparse는 N=10k(용량 100k)만, 모양 월드(move-*)·임의 접근은 10k/100k, 그 밖은 1k/10k/100k.</summary>
    public static IEnumerable<(string Backend, string Scenario, int N)> DefaultMatrix()
    {
        foreach (var s in All(Archetype))
        {
            int[] sizes = s.Name.StartsWith("move/sparse", StringComparison.Ordinal) ? new[] { 10_000 }
                : s.Name.StartsWith("move-", StringComparison.Ordinal) || s.Name.StartsWith("access", StringComparison.Ordinal) ? new[] { 10_000, 100_000 }
                : new[] { 1_000, 10_000, 100_000 };
            foreach (int n in sizes)
            {
                yield return (Archetype, s.Name, n);
            }
        }
    }

    /// <summary>
    /// 환경 변수로 매트릭스를 줄인다. BENCH_FILTER(시나리오 이름 정규식), BENCH_BACKEND(archetype), BENCH_N(쉼표로 나눈 N 목록).
    /// </summary>
    public static IEnumerable<(string Backend, string Scenario, int N)> FilteredMatrix(string? filter, string? backend, string? sizes)
    {
        HashSet<int>? ns = string.IsNullOrEmpty(sizes) ? null
            : new HashSet<int>(sizes!.Split(',').Select(x => int.Parse(x.Trim(), System.Globalization.CultureInfo.InvariantCulture)));
        foreach (var m in DefaultMatrix())
        {
            if (!string.IsNullOrEmpty(filter) && !Regex.IsMatch(m.Scenario, filter!)) continue;
            if (!string.IsNullOrEmpty(backend) && m.Backend != backend) continue;
            if (ns != null && !ns.Contains(m.N)) continue;
            yield return m;
        }
    }
}

/// <summary>콘솔 진입점(JIT, NativeAOT 공용). 기본 매트릭스를 돌리고 JSON 줄로 출력한다.</summary>
public static class RunnerMain
{
    public static void Run(string? outPath, string mode)
    {
        Console.WriteLine($"# runner mode={mode} runtime={RuntimeInformation.FrameworkDescription} os={RuntimeInformation.OSDescription} arch={RuntimeInformation.ProcessArchitecture}");
        var lines = new List<string>();
        // 프로세스 첫 측정이 CPU 클럭 상승·JIT 초기화에 걸리지 않도록 한 번 돌리고 버린다.
        ScenarioRunner.Measure(Catalog.Create(Catalog.Archetype, "move/copyquery"), 10_000, minWarmupMs: 1000);
        var matrix = Catalog.FilteredMatrix(Environment.GetEnvironmentVariable("BENCH_FILTER"),
            Environment.GetEnvironmentVariable("BENCH_BACKEND"), Environment.GetEnvironmentVariable("BENCH_N"));
        foreach (var (backend, name, n) in matrix)
        {
            var r = ScenarioRunner.Measure(Catalog.Create(backend, name), n);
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
