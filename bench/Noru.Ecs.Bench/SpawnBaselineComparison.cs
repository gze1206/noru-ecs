extern alias baseline;

using BenchmarkDotNet.Attributes;
using Baseline = baseline::Noru.Ecs;

namespace Noru.Ecs.Bench;

/// <summary>동일 입력의 기준 커밋과 현재 코드에서 생성과 파괴를 비교한다.</summary>
public sealed class SpawnBaselineComparison
{
    private Baseline.World baselineWorld = null!;
    private World currentWorld = null!;
    private Baseline.Entity[] baselineEntities = null!;
    private Entity[] currentEntities = null!;

    [Params(10000)] public int N { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        baselineWorld = new Baseline.World(N);
        currentWorld = new World(N);
        baselineEntities = new Baseline.Entity[N];
        currentEntities = new Entity[N];
        BaselineRun(); CurrentRun();
    }

    [Benchmark(Baseline = true)]
    public long BaselineRun()
    {
        var rng = new Rng(3);
        for (int i = 0; i < N; i++)
            baselineEntities[i] = baselineWorld.Spawn(new Position { X = rng.NextFloat(), Y = 1 }, new Velocity { X = 0.1f, Y = 0.2f }, new Faction { Id = i & 3 });
        long result = 0;
        foreach (var e in baselineEntities) { result += e.Generation; baselineWorld.Destroy(e); }
        return result;
    }

    [Benchmark]
    public long CurrentRun()
    {
        var rng = new Rng(3);
        for (int i = 0; i < N; i++)
            currentEntities[i] = currentWorld.Spawn(new Position { X = rng.NextFloat(), Y = 1 }, new Velocity { X = 0.1f, Y = 0.2f }, new Faction { Id = i & 3 });
        long result = 0;
        foreach (var e in currentEntities) { result += e.Generation; currentWorld.Destroy(e); }
        return result;
    }

    [GlobalCleanup]
    public void Cleanup() { baselineWorld.Dispose(); currentWorld.Dispose(); }

    public static void Verify()
    {
        using var oldWorld = new Baseline.World(64);
        using var newWorld = new World(64);
        for (int cycle = 0; cycle < 4; cycle++)
        {
            var oldEntities = new Baseline.Entity[64];
            var newEntities = new Entity[64];
            var oldRng = new Rng(3); var newRng = new Rng(3);
            for (int i = 0; i < 64; i++)
            {
                oldEntities[i] = oldWorld.Spawn(new Position { X = oldRng.NextFloat(), Y = 1 }, new Velocity { X = 0.1f, Y = 0.2f }, new Faction { Id = i & 3 });
                newEntities[i] = newWorld.Spawn(new Position { X = newRng.NextFloat(), Y = 1 }, new Velocity { X = 0.1f, Y = 0.2f }, new Faction { Id = i & 3 });
                var a = oldEntities[i]; var b = newEntities[i];
                if (a.Index != b.Index || a.Generation != b.Generation ||
                    oldWorld.Get<Position>(a).X != newWorld.Get<Position>(b).X || oldWorld.Get<Position>(a).Y != newWorld.Get<Position>(b).Y ||
                    oldWorld.Get<Velocity>(a).X != newWorld.Get<Velocity>(b).X || oldWorld.Get<Velocity>(a).Y != newWorld.Get<Velocity>(b).Y ||
                    oldWorld.Get<Faction>(a).Id != newWorld.Get<Faction>(b).Id) throw new InvalidOperationException("Spawn 결과 불일치");
            }
            for (int i = 0; i < 64; i++)
                if (!oldWorld.Destroy(oldEntities[i]) || !newWorld.Destroy(newEntities[i])) throw new InvalidOperationException("파괴 결과 불일치");
            if (oldWorld.Count != 0 || newWorld.Count != 0) throw new InvalidOperationException("파괴 뒤 엔티티가 남았다");
        }
    }
}
