using BenchmarkDotNet.Attributes;
using System.Collections.Concurrent;

namespace Noru.Ecs.Bench;

/// <summary>고정 구조에서 같은 정수 열을 1개 또는 4개 스레드로 갱신한다.</summary>
public class ParallelThroughput
{
    private const int N = 1_000_000;
    private World world = null!;
    private Entity[] entities = null!;
    private readonly Executor one = new(1);
    private readonly Executor four = new(4);

    private sealed class Executor : IParallelExecutor, IDisposable
    {
        private readonly BlockingCollection<Action> queue = new();
        private readonly Thread[] workers;
        private readonly Barrier start;

        public Executor(int threads)
        {
            start = new Barrier(threads);
            workers = new Thread[threads];
            for (int i = 0; i < workers.Length; i++)
            {
                workers[i] = new Thread(() => { foreach (var action in queue.GetConsumingEnumerable()) action(); }) { IsBackground = true };
                workers[i].Start();
            }
        }

        public void Execute(int count, Action<int> work)
        {
            using var done = new CountdownEvent(workers.Length);
            var errors = new ConcurrentQueue<Exception>();
            for (int i = 0; i < workers.Length; i++)
            {
                int worker = i;
                queue.Add(() =>
                {
                    try
                    {
                        start.SignalAndWait();
                        for (int index = worker; index < count; index += workers.Length) work(index);
                    }
                    catch (Exception ex) { errors.Enqueue(ex); }
                    finally { done.Signal(); }
                });
            }
            done.Wait();
            if (!errors.IsEmpty) throw new AggregateException(errors);
        }

        public void Dispose()
        {
            queue.CompleteAdding();
            foreach (var worker in workers) worker.Join();
            start.Dispose();
            queue.Dispose();
        }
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
    [GlobalCleanup] public void Cleanup() { world.Dispose(); one.Dispose(); four.Dispose(); }

    public static void Verify()
    {
        var bench = new ParallelThroughput();
        bench.Setup();
        try
        {
            var observedThreads = new ConcurrentDictionary<int, byte>();
            bench.four.Execute(4, _ => observedThreads.TryAdd(Environment.CurrentManagedThreadId, 0));
            if (observedThreads.Count != 4) throw new InvalidOperationException("4개의 작업 스레드가 관찰되지 않았다.");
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
