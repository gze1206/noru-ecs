namespace Noru.Ecs.Bench;

/// <summary>
/// Noru.Ecs 시나리오. 한 번의 <see cref="Run"/>이 측정 단위 하나다(이동 1프레임, churn 1초 분량 등).
/// Setup과 Cleanup은 측정 밖이다. Run은 결과가 버려지지 않도록 체크섬을 돌려준다.
/// </summary>
public abstract class NoruScenario
{
    public const float Dt = 1f / 60f;
    protected World World = null!;
    protected Entity[] Scratch = [];

    public abstract string Name { get; }
    public int N { get; private set; }

    public void Setup(int n) { N = n; SetupCore(n); }
    public abstract double Run();
    public virtual void Cleanup() => World?.Dispose();
    protected abstract void SetupCore(int n);

    /// <summary>모든 엔티티에 위치·속도·진영(+선택적으로 Health)을 준 월드를 만든다.</summary>
    protected Entity[] Populate(int capacity, int n, bool withHealth, uint seed = 42)
    {
        World = new World(capacity, maxCapacity: Math.Max(capacity, 1_000_000));
        var rng = new Rng(seed);
        var list = new Entity[n];
        for (int i = 0; i < n; i++) list[i] = Spawn(ref rng, withHealth);
        Scratch = new Entity[World.Capacity];
        return list;
    }

    protected Entity Spawn(ref Rng rng, bool withHealth = false)
    {
        var e = World.Create();
        World.Set(e, new Position { X = rng.NextFloat() * 2 - 1, Y = rng.NextFloat() * 2 - 1 });
        World.Set(e, new Velocity { X = rng.NextFloat() * .4f - .2f, Y = rng.NextFloat() * .4f - .2f });
        World.Set(e, new Faction { Id = rng.Next(4) });
        if (withHealth) World.Set(e, new Health { Value = 100 });
        return e;
    }

    /// <summary>README 권장 패턴: CopyQuery로 핸들을 모으고 Get으로 ref를 받아 고친다.</summary>
    protected double MoveWithCopyQuery()
    {
        var w = World;
        int n = w.CopyQuery<Position, Velocity, Faction>(Scratch);
        if (n > Scratch.Length) { Scratch = new Entity[w.Capacity]; n = w.CopyQuery<Position, Velocity, Faction>(Scratch); }
        double sum = 0;
        foreach (var e in Scratch.AsSpan(0, n))
        {
            ref var p = ref w.Get<Position>(e);
            var v = w.Get<Velocity>(e);
            float s = w.Get<Faction>(e).Id == 0 ? 0.5f : 1f;
            p.X += v.X * Dt * s; p.Y += v.Y * Dt * s;
            sum += p.X;
        }
        return sum;
    }
}

public sealed class MoveCopyQuery : NoruScenario
{
    public override string Name => "move/copyquery";
    protected override void SetupCore(int n) => Populate(n, n, false);
    public override double Run() => MoveWithCopyQuery();
}

public sealed class MoveQuery : NoruScenario
{
    public override string Name => "move/query";
    protected override void SetupCore(int n) => Populate(n, n, false);
    public override double Run()
    {
        var w = World;
        double sum = 0;
        foreach (var e in w.Query<Position, Velocity, Faction>())
        {
            ref var p = ref w.Get<Position>(e);
            var v = w.Get<Velocity>(e);
            float s = w.Get<Faction>(e).Id == 0 ? 0.5f : 1f;
            p.X += v.X * Dt * s; p.Y += v.Y * Dt * s;
            sum += p.X;
        }
        return sum;
    }
}

/// <summary>용량 100,000(기본)에 생존 N개만 남긴 월드에서 같은 이동을 돈다. 선형 스캔 비용을 드러낸다.</summary>
public sealed class MoveSparse(int capacity = 100_000) : NoruScenario
{
    public override string Name => $"move/sparse-cap{capacity}";
    protected override void SetupCore(int n)
    {
        var all = Populate(capacity, capacity, false);
        // 생존 n개를 용량 전체에 고르게 흩어 남긴다(앞쪽에 몰리면 스캔 비용이 가려지지 않지만 캐시 패턴이 달라진다).
        var keep = new bool[capacity];
        var perm = new Rng(7).Permutation(capacity);
        for (int i = 0; i < n; i++) keep[perm[i]] = true;
        for (int i = 0; i < capacity; i++) if (!keep[i]) World.Destroy(all[i]);
        if (World.Count != n) throw new InvalidOperationException("sparse setup mismatch");
    }
    public override double Run() => MoveWithCopyQuery();
}

/// <summary>한 번의 Run이 1초 분량: 생존 엔티티 10%를 파괴하고 같은 수를 새로 만든다(슬롯 재사용, 세대 증가).</summary>
public sealed class Churn : NoruScenario
{
    private Entity[] live = [];
    private int[] order = [];
    private int cursor;
    private Rng rng;
    public override string Name => "churn/10pct";
    protected override void SetupCore(int n)
    {
        live = Populate(n, n, false);
        order = new Rng(11).Permutation(n);
        rng = new Rng(13);
        cursor = 0;
    }
    public override double Run()
    {
        int k = Math.Max(1, N / 10);
        double sum = 0;
        for (int i = 0; i < k; i++)
        {
            int at = order[cursor];
            cursor = cursor + 1 == order.Length ? 0 : cursor + 1;
            if (!World.Destroy(live[at])) throw new InvalidOperationException("stale handle in churn");
            var e = Spawn(ref rng);
            live[at] = e;
            sum += e.Generation;
        }
        return sum;
    }
}

/// <summary>한 번의 Run이 생존 엔티티 10%에 Health를 추가하고 다시 제거한다.</summary>
public sealed class AddRemove : NoruScenario
{
    private Entity[] live = [];
    private int[] order = [];
    private int cursor;
    public override string Name => "addremove/10pct";
    protected override void SetupCore(int n)
    {
        live = Populate(n, n, false);
        order = new Rng(17).Permutation(n);
        cursor = 0;
    }
    public override double Run()
    {
        int k = Math.Max(1, N / 10);
        int start = cursor;
        for (int i = 0; i < k; i++) World.Set(live[order[(start + i) % N]], new Health { Value = i });
        int removed = 0;
        for (int i = 0; i < k; i++) if (World.Remove<Health>(live[order[(start + i) % N]])) removed++;
        cursor = (start + k) % N;
        return removed;
    }
}

/// <summary>컴포넌트 1/2/4개 query 후 각 핸들로 Position.X를 읽는다. 모든 엔티티가 네 컴포넌트를 가진다.</summary>
public sealed class QueryIterate(int arity, bool copy) : NoruScenario
{
    public override string Name => $"query{arity}/{(copy ? "copyquery" : "query")}";
    protected override void SetupCore(int n) => Populate(n, n, true);
    public override double Run()
    {
        var w = World;
        ReadOnlySpan<Entity> span;
        if (copy)
        {
            int n = arity switch
            {
                1 => w.CopyQuery<Position>(Scratch),
                2 => w.CopyQuery<Position, Velocity>(Scratch),
                _ => w.CopyQuery<Position, Velocity, Faction, Health>(Scratch),
            };
            span = Scratch.AsSpan(0, Math.Min(n, Scratch.Length));
        }
        else
        {
            span = arity switch
            {
                1 => w.Query<Position>(),
                2 => w.Query<Position, Velocity>(),
                _ => w.Query<Position, Velocity, Faction, Health>(),
            };
        }
        double sum = 0;
        foreach (var e in span) sum += w.Get<Position>(e).X;
        return sum;
    }
}

public static class NoruScenarios
{
    /// <summary>WASM/AOT 러너가 도는 시나리오 목록. BenchmarkDotNet 쪽은 같은 클래스를 직접 쓴다.</summary>
    public static IEnumerable<NoruScenario> All()
    {
        yield return new MoveCopyQuery();
        yield return new MoveQuery();
        yield return new MoveSparse();
        yield return new Churn();
        yield return new AddRemove();
        foreach (int arity in new[] { 1, 2, 4 })
        {
            yield return new QueryIterate(arity, copy: false);
            yield return new QueryIterate(arity, copy: true);
        }
    }

    public static NoruScenario Create(string name) =>
        All().FirstOrDefault(s => s.Name == name) ?? throw new ArgumentException("unknown scenario " + name);
}
