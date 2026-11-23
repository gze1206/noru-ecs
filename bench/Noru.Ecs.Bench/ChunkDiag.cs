using BenchmarkDotNet.Attributes;

namespace Noru.Ecs.Bench;

// 진단: 공개 Chunks 구현과 같은 일을 하는 구간 프로토타입(내부 직접 접근)의 차이를 같은 프로세스에서 잰다.
// 보고서 2단계 "구간 루프 누적 변수" 항목의 근거다(바깥 누적 변수가 MoveNext 호출을 건너 살아 있으면 느려진다).
public class ChunkDiag
{
    [Params(10_000)] public int N;
    private NoruScenario pub = null!, runs = null!, each = null!;

    [GlobalSetup]
    public void Setup()
    {
        pub = new MoveEach(MoveForm.Chunks); pub.Setup(N);
        runs = new MoveProto(runs: true); runs.Setup(N);
        each = new MoveEach(MoveForm.Each); each.Setup(N);
    }

    [GlobalCleanup] public void Cleanup() { pub.Cleanup(); runs.Cleanup(); each.Cleanup(); }

    [Benchmark(Baseline = true)] public double Each() => each.Run();
    [Benchmark] public double Public_Chunks() => pub.Run();
    [Benchmark] public double Proto_Runs() => runs.Run();
}
