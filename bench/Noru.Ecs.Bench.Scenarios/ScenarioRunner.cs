using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Noru.Ecs.Bench;

/// <summary>한 시나리오의 측정 결과. 시간은 연산 1회(Run 1회) 기준 밀리초다.</summary>
public sealed record ScenarioResult(
    string Scenario, int N, int OpsPerSample, int Samples,
    double MeanMs, double P50Ms, double P95Ms, double MinMs, double MaxMs, double StdDevMs,
    double AllocBytesPerOp, double Checksum);

/// <summary>
/// BenchmarkDotNet을 쓸 수 없는 환경(브라우저 WASM, NativeAOT)용 단순 러너.
/// 타이머 해상도가 거친 브라우저(performance.now)에서도 쓰도록 샘플 하나가 최소 <c>minSampleMs</c>가 되게
/// Run을 묶어 돌리고 1회 평균으로 나눈다. 워밍업은 최소 묶음 수와 최소 시간을 함께 채운다. 백분위는 샘플(묶음) 단위 nearest-rank다.
/// </summary>
public static class ScenarioRunner
{
    public static ScenarioResult Measure(NoruScenario scenario, int n, int warmupSamples = 5, int samples = 30, double minSampleMs = 10, double minWarmupMs = 300)
    {
        scenario.Setup(n);
        try
        {
            double checksum = 0;
            // 묶음 크기 결정: 첫 호출(콜드)을 빼고 한 번 재 본다.
            checksum += scenario.Run();
            var sw = Stopwatch.StartNew();
            int probe = 0;
            while (sw.Elapsed.TotalMilliseconds < minSampleMs && probe < 1_000_000) { checksum += scenario.Run(); probe++; }
            double perOp = sw.Elapsed.TotalMilliseconds / Math.Max(1, probe);
            int ops = Math.Max(1, (int)Math.Ceiling(minSampleMs / Math.Max(perOp, 1e-6)));

            // 워밍업: 최소 warmupSamples 묶음, 그리고 최소 minWarmupMs(티어드 JIT·jiterpreter가 최적화 코드로 넘어갈 시간).
            sw.Restart();
            for (int w = 0; w < warmupSamples || sw.Elapsed.TotalMilliseconds < minWarmupMs; w++)
                for (int i = 0; i < ops; i++) checksum += scenario.Run();

            var times = new double[samples];
            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int s = 0; s < samples; s++)
            {
                long t0 = Stopwatch.GetTimestamp();
                for (int i = 0; i < ops; i++) checksum += scenario.Run();
                times[s] = Stopwatch.GetElapsedTime(t0).TotalMilliseconds / ops;
            }
            long alloc = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
            return Summarize(scenario.Name, n, ops, times, alloc / (double)(ops * samples), checksum);
        }
        finally { scenario.Cleanup(); }
    }

    public static ScenarioResult Summarize(string name, int n, int ops, double[] times, double allocPerOp, double checksum)
    {
        var sorted = (double[])times.Clone();
        Array.Sort(sorted);
        double mean = times.Average();
        double var = times.Sum(t => (t - mean) * (t - mean)) / Math.Max(1, times.Length - 1);
        return new ScenarioResult(name, n, ops, times.Length, mean, Rank(sorted, .5), Rank(sorted, .95),
            sorted[0], sorted[^1], Math.Sqrt(var), allocPerOp, checksum);
    }

    /// <summary>nearest-rank: 정렬 후 ceil(n*p)번째.</summary>
    public static double Rank(double[] sorted, double p) => sorted[Math.Max(0, (int)Math.Ceiling(sorted.Length * p) - 1)];

    /// <summary>러너 기본 매트릭스: 일반 시나리오는 N=1k/10k/100k, sparse는 N=10k(용량 100k)만, 구간이 쪼개진 월드(move-*)는 10k/100k.</summary>
    public static IEnumerable<(string Scenario, int N)> DefaultMatrix()
    {
        foreach (var s in NoruScenarios.All())
        {
            if (s.Name.StartsWith("move/sparse", StringComparison.Ordinal)) { yield return (s.Name, 10_000); continue; }
            if (s.Name.StartsWith("move-", StringComparison.Ordinal)) { yield return (s.Name, 10_000); yield return (s.Name, 100_000); continue; }
            foreach (int n in new[] { 1_000, 10_000, 100_000 }) yield return (s.Name, n);
        }
    }

    public static string ToJson(ScenarioResult r)
    {
        static string F(double v) => double.IsFinite(v) ? v.ToString("R", CultureInfo.InvariantCulture) : "null";
        var sb = new StringBuilder();
        sb.Append("{\"scenario\":\"").Append(r.Scenario).Append("\",\"n\":").Append(r.N)
          .Append(",\"opsPerSample\":").Append(r.OpsPerSample).Append(",\"samples\":").Append(r.Samples)
          .Append(",\"meanMs\":").Append(F(r.MeanMs)).Append(",\"p50Ms\":").Append(F(r.P50Ms))
          .Append(",\"p95Ms\":").Append(F(r.P95Ms)).Append(",\"minMs\":").Append(F(r.MinMs))
          .Append(",\"maxMs\":").Append(F(r.MaxMs)).Append(",\"stdDevMs\":").Append(F(r.StdDevMs))
          .Append(",\"allocBytesPerOp\":").Append(F(r.AllocBytesPerOp)).Append(",\"checksum\":").Append(F(r.Checksum)).Append('}');
        return sb.ToString();
    }
}
