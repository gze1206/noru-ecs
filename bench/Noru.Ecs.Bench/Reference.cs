using Arch.Core;
using Friflo.Engine.ECS;
using AWorld = Arch.Core.World;
using AEntity = Arch.Core.Entity;
using FEntity = Friflo.Engine.ECS.Entity;

// Arch 2.1.0과 Friflo 3.6.0 시나리오. 참고 값이다: 두 엔진은 수명 계약(세대 핸들, 월드 귀속 검증, 스냅샷 query)이
// Noru.Ecs와 달라 같은 일을 하는 것이 아니다. 각 엔진의 할당 없는 관용 순회(Arch InlineQuery, Friflo Chunks)를 쓴다.
namespace Noru.Ecs.Bench.Reference;

public struct Position : IComponent { public float X, Y; }
public struct Velocity : IComponent { public float X, Y; }
public struct Faction : IComponent { public int Id; }
public struct Health : IComponent { public float Value; }

internal static class Seed
{
    public static (Position, Velocity, Faction) Next(ref Rng rng) => (
        new Position { X = rng.NextFloat() * 2 - 1, Y = rng.NextFloat() * 2 - 1 },
        new Velocity { X = rng.NextFloat() * .4f - .2f, Y = rng.NextFloat() * .4f - .2f },
        new Faction { Id = rng.Next(4) });
}

public sealed class ArchWorld : IDisposable
{
    private const float Dt = 1f / 60f;
    public readonly AWorld W = AWorld.Create();
    public AEntity[] Live = [];
    private static readonly QueryDescription Move = new QueryDescription().WithAll<Position, Velocity, Faction>();
    private static readonly QueryDescription Q1 = new QueryDescription().WithAll<Position>();
    private static readonly QueryDescription Q2 = new QueryDescription().WithAll<Position, Velocity>();
    private static readonly QueryDescription Q4 = new QueryDescription().WithAll<Position, Velocity, Faction, Health>();

    public void Populate(int n, bool withHealth, uint seed = 42)
    {
        var rng = new Rng(seed);
        Live = new AEntity[n];
        for (int i = 0; i < n; i++) Live[i] = Spawn(ref rng, withHealth);
    }

    public AEntity Spawn(ref Rng rng, bool withHealth = false)
    {
        var (p, v, f) = Seed.Next(ref rng);
        return withHealth ? W.Create(p, v, f, new Health { Value = 100 }) : W.Create(p, v, f);
    }

    private struct MoveOp : IForEach<Position, Velocity, Faction>
    {
        public double Sum;
        public void Update(ref Position p, ref Velocity v, ref Faction f)
        {
            float s = f.Id == 0 ? 0.5f : 1f;
            p.X += v.X * Dt * s; p.Y += v.Y * Dt * s;
            Sum += p.X;
        }
    }

    private struct SumOp : IForEach<Position>
    {
        public double Sum;
        public void Update(ref Position p) => Sum += p.X;
    }

    public double MoveStep()
    {
        var op = new MoveOp();
        W.InlineQuery<MoveOp, Position, Velocity, Faction>(in Move, ref op);
        return op.Sum;
    }

    public double QuerySum(int arity)
    {
        var op = new SumOp();
        W.InlineQuery<SumOp, Position>(in arity == 1 ? ref Unsafe(Q1) : ref arity == 2 ? ref Unsafe(Q2) : ref Unsafe(Q4), ref op);
        return op.Sum;
    }

    // static readonly 필드를 in 인자로 넘기기 위한 도우미(복사 방지는 의미 없지만 가독성 유지).
    private static ref readonly QueryDescription Unsafe(in QueryDescription q) => ref q;

    public void Dispose() => AWorld.Destroy(W);
}

public sealed class FrifloWorld : IDisposable
{
    private const float Dt = 1f / 60f;
    public readonly EntityStore Store = new();
    public FEntity[] Live = [];
    private ArchetypeQuery<Position, Velocity, Faction> move = null!;
    private ArchetypeQuery<Position> q1 = null!;
    private ArchetypeQuery<Position, Velocity> q2 = null!;
    private ArchetypeQuery<Position, Velocity, Faction, Health> q4 = null!;

    public void Populate(int n, bool withHealth, uint seed = 42)
    {
        var rng = new Rng(seed);
        Live = new FEntity[n];
        for (int i = 0; i < n; i++) Live[i] = Spawn(ref rng, withHealth);
        move = Store.Query<Position, Velocity, Faction>();
        q1 = Store.Query<Position>();
        q2 = Store.Query<Position, Velocity>();
        q4 = Store.Query<Position, Velocity, Faction, Health>();
    }

    public FEntity Spawn(ref Rng rng, bool withHealth = false)
    {
        var (p, v, f) = Seed.Next(ref rng);
        return withHealth ? Store.CreateEntity(p, v, f, new Health { Value = 100 }) : Store.CreateEntity(p, v, f);
    }

    public double MoveStep()
    {
        double sum = 0;
        foreach (var (pos, vel, fac, _) in move.Chunks)
        {
            var ps = pos.Span; var vs = vel.Span; var fs = fac.Span;
            for (int i = 0; i < ps.Length; i++)
            {
                float s = fs[i].Id == 0 ? 0.5f : 1f;
                ref var p = ref ps[i];
                p.X += vs[i].X * Dt * s; p.Y += vs[i].Y * Dt * s;
                sum += p.X;
            }
        }
        return sum;
    }

    public double QuerySum(int arity)
    {
        double sum = 0;
        if (arity == 1) { foreach (var (pos, _) in q1.Chunks) foreach (ref var p in pos.Span) sum += p.X; }
        else if (arity == 2) { foreach (var (pos, _, _) in q2.Chunks) foreach (ref var p in pos.Span) sum += p.X; }
        else { foreach (var (pos, _, _, _, _) in q4.Chunks) foreach (ref var p in pos.Span) sum += p.X; }
        return sum;
    }

    public void Dispose() { }
}
