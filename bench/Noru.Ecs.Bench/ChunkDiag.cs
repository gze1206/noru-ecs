using BenchmarkDotNet.Attributes;

namespace Noru.Ecs.Bench;

// 임시 진단: 공개 Chunks 구현과 같은 일을 하는 구간 프로토타입(내부 직접 접근)의 차이를 같은 프로세스에서 잰다.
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
