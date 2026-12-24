using BenchmarkDotNet.Attributes;

namespace Noru.Ecs.Bench;

/// <summary>고정 구조에서 같은 정수 열을 1개 또는 4개 스레드로 갱신한다.</summary>
public class ParallelThroughput
{
    private const int N = 1_000_000;
    private World world = null!;
    private Entity[] entities = null!;
    private readonly Executor one = new(1);
    private readonly Executor four = new(4);

    private sealed class Executor(int threads) : IParallelExecutor
    {
        private readonly ParallelOptions options = new() { MaxDegreeOfParallelism = threads };
        public void Execute(int count, Action<int> work) => Parallel.For(0, count, options, work);
    }

    private static void Increment(ParallelChunk<int> chunk)
    {
        var items = chunk.Items;
        for (int i = 0; i < items.Length; i++) items[i]++;
    }

    [GlobalSetup]
    public void Setup()
    {
        world = new World(N);
        entities = new Entity[N];
        for (int i = 0; i < N; i++) entities[i] = world.Spawn(i);
        world.ParallelEach<int>(Increment, one);
        world.ParallelEach<int>(Increment, four);
    }

    [Benchmark(Baseline = true)] public void One() => world.ParallelEach<int>(Increment, one);
    [Benchmark] public void Four() => world.ParallelEach<int>(Increment, four);
    [GlobalCleanup] public void Cleanup() => world.Dispose();

    public static void Verify()
    {
        var bench = new ParallelThroughput();
        bench.Setup();
        try
        {
            bench.One();
            for (int i = 0; i < N; i++)
                if (bench.world.Get<int>(bench.entities[i]) != i + 3)
                    throw new InvalidOperationException("1스레드 순회의 엔티티 값이 일치하지 않는다.");
            bench.Four();
            for (int i = 0; i < N; i++)
                if (bench.world.Get<int>(bench.entities[i]) != i + 4)
                    throw new InvalidOperationException("병렬 순회의 엔티티 값이 일치하지 않는다.");
        }
        finally { bench.Cleanup(); }
    }
}
