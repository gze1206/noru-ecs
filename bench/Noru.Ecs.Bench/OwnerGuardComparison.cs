extern alias noowner;
using BenchmarkDotNet.Attributes;
using NoOwner = noowner::Noru.Ecs;

namespace Noru.Ecs.Bench;

/// <summary>소유 스레드 검사만 다른 두 월드의 접근과 청크 이동을 비교한다.</summary>
public class OwnerGuardComparison
{
    private const int N = 100_000;
    private World current = null!;
    private NoOwner.World uncheckedWorld = null!;
    private Entity[] currentHandles = null!;
    private NoOwner.Entity[] uncheckedHandles = null!;
    private Entity[] currentByIndex = null!;
    private NoOwner.Entity[] uncheckedByIndex = null!;

    [GlobalSetup]
    public void Setup()
    {
        current = new World(N);
        uncheckedWorld = new NoOwner.World(N);
        currentByIndex = new Entity[N];
        uncheckedByIndex = new NoOwner.Entity[N];
        var rng = new Rng(42);
        for (int i = 0; i < N; i++)
        {
            var p = new Position { X = rng.NextFloat() * 2 - 1, Y = rng.NextFloat() * 2 - 1 };
            var v = new Velocity { X = rng.NextFloat() * .4f - .2f, Y = rng.NextFloat() * .4f - .2f };
            var f = new Faction { Id = rng.Next(4) };
            currentByIndex[i] = current.Spawn(p, v, f);
            uncheckedByIndex[i] = uncheckedWorld.Spawn(p, v, f);
        }
        var permutation = new Rng(5).Permutation(N);
        currentHandles = permutation.Select(i => currentByIndex[i]).ToArray();
        uncheckedHandles = permutation.Select(i => uncheckedByIndex[i]).ToArray();
    }

    [Benchmark] public double GetChecked()
    {
        double sum = 0;
        foreach (var e in currentHandles) sum += current.Get<Position>(e).X + current.Get<Velocity>(e).X + current.Get<Faction>(e).Id;
        return sum;
    }
    [Benchmark] public double GetUnchecked()
    {
        double sum = 0;
        foreach (var e in uncheckedHandles) sum += uncheckedWorld.Get<Position>(e).X + uncheckedWorld.Get<Velocity>(e).X + uncheckedWorld.Get<Faction>(e).Id;
        return sum;
    }
    [Benchmark] public double ChunksChecked()
    {
        double sum = 0;
        foreach (var chunk in current.Each<Position, Velocity, Faction>().Chunks())
        {
            var ps = chunk.Item1; ReadOnlySpan<Velocity> vs = chunk.Item2; ReadOnlySpan<Faction> fs = chunk.Item3;
            double local = 0;
            for (int i = 0; i < ps.Length; i++) { ref var p = ref ps[i]; float scale = fs[i].Id == 0 ? 0.5f : 1f; p.X += vs[i].X * NoruScenario.Dt * scale; p.Y += vs[i].Y * NoruScenario.Dt * scale; local += p.X; }
            sum += local;
        }
        return sum;
    }
    [Benchmark] public double ChunksUnchecked()
    {
        double sum = 0;
        foreach (var chunk in uncheckedWorld.Each<Position, Velocity, Faction>().Chunks())
        {
            var ps = chunk.Item1; ReadOnlySpan<Velocity> vs = chunk.Item2; ReadOnlySpan<Faction> fs = chunk.Item3;
            double local = 0;
            for (int i = 0; i < ps.Length; i++) { ref var p = ref ps[i]; float scale = fs[i].Id == 0 ? 0.5f : 1f; p.X += vs[i].X * NoruScenario.Dt * scale; p.Y += vs[i].Y * NoruScenario.Dt * scale; local += p.X; }
            sum += local;
        }
        return sum;
    }
    [GlobalCleanup] public void Cleanup() { current.Dispose(); uncheckedWorld.Dispose(); }

    public static void Verify()
    {
        var bench = new OwnerGuardComparison();
        bench.Setup();
        try
        {
            if (bench.GetChecked() != bench.GetUnchecked()) throw new InvalidOperationException("접근 합계 불일치");
            if (bench.ChunksChecked() != bench.ChunksUnchecked()) throw new InvalidOperationException("이동 합계 불일치");
            for (int i = 0; i < N; i++)
            {
                var p = bench.current.Get<Position>(bench.currentByIndex[i]);
                var q = bench.uncheckedWorld.Get<Position>(bench.uncheckedByIndex[i]);
                if (p.X != q.X || p.Y != q.Y) throw new InvalidOperationException("이동 값 불일치");
            }
        }
        finally { bench.Cleanup(); }
    }
}
