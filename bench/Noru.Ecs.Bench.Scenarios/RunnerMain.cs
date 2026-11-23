using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Noru.Ecs.Bench;

/// <summary>
/// 두 백엔드(legacy = 이전 타입별 저장소, archetype = 3단계 아키타입 청크)의 시나리오 목록. 이름이 같은 시나리오는 같은 일을 한다.
/// 매트릭스는 같은 (시나리오, N)을 legacy, archetype 순서로 붙여 두어 같은 프로세스에서 시간상 가깝게 잰다(잡음 줄이기).
/// </summary>
public static class Catalog
{
    public const string Legacy = "legacy";
    public const string Archetype = "archetype";

    public static IEnumerable<BenchScenario> All(string backend) => backend switch
    {
        Legacy => Noru.Ecs.Bench.Legacy.NoruScenarios.All(),
        Archetype => NoruScenarios.All(),
        _ => throw new ArgumentException("unknown backend " + backend),
    };

    public static BenchScenario Create(string backend, string name) =>
        All(backend).FirstOrDefault(s => s.Name == name) ?? throw new ArgumentException($"unknown scenario {backend}/{name}");

    public static bool Exists(string backend, string name) => All(backend).Any(s => s.Name == name);

    /// <summary>러너 기본 매트릭스: sparse는 N=10k(용량 100k)만, 모양 월드(move-*)·임의 접근은 10k/100k, 그 밖은 1k/10k/100k.</summary>
    public static IEnumerable<(string Backend, string Scenario, int N)> DefaultMatrix()
    {
        var legacyNames = new HashSet<string>(All(Legacy).Select(s => s.Name));
        foreach (var s in All(Archetype))
        {
            int[] sizes = s.Name.StartsWith("move/sparse", StringComparison.Ordinal) ? new[] { 10_000 }
                : s.Name.StartsWith("move-", StringComparison.Ordinal) || s.Name.StartsWith("access", StringComparison.Ordinal) ? new[] { 10_000, 100_000 }
                : new[] { 1_000, 10_000, 100_000 };
            foreach (int n in sizes)
            {
                if (legacyNames.Contains(s.Name)) yield return (Legacy, s.Name, n);
                yield return (Archetype, s.Name, n);
            }
        }
    }

    /// <summary>
    /// 환경 변수로 매트릭스를 줄인다. BENCH_FILTER(시나리오 이름 정규식), BENCH_BACKEND(legacy|archetype), BENCH_N(쉼표로 나눈 N 목록).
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
        // 프로세스 첫 측정이 CPU 클럭 상승·JIT 초기화에 걸리지 않도록 두 백엔드를 한 번씩 돌리고 버린다.
        ScenarioRunner.Measure(Catalog.Create(Catalog.Legacy, "move/copyquery"), 10_000, minWarmupMs: 1000);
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
