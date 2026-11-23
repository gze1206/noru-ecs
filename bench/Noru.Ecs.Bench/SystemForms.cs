using BenchmarkDotNet.Attributes;

namespace Noru.Ecs.Bench;

/// <summary>
/// 소스 생성기 비교(GeneratedScenarios.cs). 같은 이동 시스템 본문을 손으로 쓴 A4 구간 루프(기준), 생성된 Run…,
/// 시스템 메서드에 AggressiveInlining을 붙인 생성 Run…, A1 열거자로 돈다. 아키타입 백엔드만 잰다.
/// </summary>
public class SystemForms
{
    [Params(10_000, 100_000)] public int N;
    [Params("dense", "frag50", "run4")] public string Shape = "dense";
    private BenchScenario hand = null!, gen = null!, genInlined = null!, each = null!;

    private BenchScenario Make(string form) =>
        Bench.Make.Scenario(Catalog.Archetype, Shape == "dense" ? $"move/{form}" : $"move-{Shape}/{form}", N);

    [GlobalSetup]
    public void Setup()
    {
        hand = Make("sys-hand");
        gen = Make("sys-gen");
        genInlined = Make("sys-gen-ai");
        each = Make("sys-each");
    }

    [GlobalCleanup] public void Cleanup() { hand.Cleanup(); gen.Cleanup(); genInlined.Cleanup(); each.Cleanup(); }

    [Benchmark(Baseline = true)] public double Hand_A4() => hand.Run();
    [Benchmark] public double Generated() => gen.Run();
    [Benchmark] public double Generated_AggressiveInlining() => genInlined.Run();
    [Benchmark] public double Each_A1() => each.Run();
}
