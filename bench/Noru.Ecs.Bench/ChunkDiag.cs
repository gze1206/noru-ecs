using BenchmarkDotNet.Attributes;

namespace Noru.Ecs.Bench;

// 진단(2단계): 이전 백엔드에서 공개 Chunks 구현과 같은 일을 하는 구간 프로토타입(내부 직접 접근)의 차이를 같은 프로세스에서 잰다.
// 보고서 2단계 "구간 루프 누적 변수" 항목의 근거다. 3단계에서 아키타입 백엔드의 Chunks를 같은 클래스에 더했다.
public class ChunkDiag
{
    [Params(10_000)] public int N;
    private BenchScenario pub = null!, runs = null!, each = null!, archetype = null!;

    [GlobalSetup]
    public void Setup()
    {
        pub = Make.L("move/chunks", N);
        runs = new Legacy.MoveProto(runs: true); runs.Setup(N);
        each = Make.L("move/each", N);
        archetype = Make.A("move/chunks", N);
    }

    [GlobalCleanup] public void Cleanup() { pub.Cleanup(); runs.Cleanup(); each.Cleanup(); archetype.Cleanup(); }

    [Benchmark(Baseline = true)] public double Legacy_Each() => each.Run();
    [Benchmark] public double Legacy_Public_Chunks() => pub.Run();
    [Benchmark] public double Legacy_Proto_Runs() => runs.Run();
    [Benchmark] public double Noru_Public_Chunks() => archetype.Run();
}
