using BenchmarkDotNet.Attributes;
using Noru.Ecs.Bench.Reference;
using RHealth = Noru.Ecs.Bench.Reference.Health;

namespace Noru.Ecs.Bench;

// 메서드 이름 접두사: Noru_*는 측정 대상, Arch_*/Friflo_*는 참고 값(수명 계약이 다름).

/// <summary>이동 시스템 1프레임: 위치·속도·진영 세 컴포넌트를 가진 엔티티 N개를 갱신한다.</summary>
public class Move
{
    [Params(1_000, 10_000, 100_000)] public int N;
    private MoveCopyQuery copy = null!;
    private MoveQuery query = null!;
    private MoveEach each = null!, chunks = null!;
    private ArchWorld arch = null!;
    private FrifloWorld friflo = null!;

    [GlobalSetup]
    public void Setup()
    {
        copy = new MoveCopyQuery(); copy.Setup(N);
        query = new MoveQuery(); query.Setup(N);
        each = new MoveEach(MoveForm.Each); each.Setup(N);
        chunks = new MoveEach(MoveForm.Chunks); chunks.Setup(N);
        arch = new ArchWorld(); arch.Populate(N, false);
        friflo = new FrifloWorld(); friflo.Populate(N, false);
    }

    [GlobalCleanup] public void Cleanup() { copy.Cleanup(); query.Cleanup(); each.Cleanup(); chunks.Cleanup(); arch.Dispose(); friflo.Dispose(); }

    [Benchmark(Baseline = true)] public double Noru_CopyQuery() => copy.Run();
    [Benchmark] public double Noru_Query() => query.Run();
    [Benchmark] public double Noru_Each() => each.Run();
    [Benchmark] public double Noru_Chunks() => chunks.Run();
    [Benchmark] public double Arch_InlineQuery_Ref() => arch.MoveStep();
    [Benchmark] public double Friflo_Chunks_Ref() => friflo.MoveStep();
}

/// <summary>용량 대비 생존 비율이 낮은 월드(용량 100,000, 생존 10,000)와 같은 수의 조밀한 월드 비교.</summary>
public class Sparse
{
    private MoveSparse sparse = null!, sparseEach = null!;
    private MoveCopyQuery dense = null!;
    private ArchWorld arch = null!;
    private FrifloWorld friflo = null!;

    [GlobalSetup]
    public void Setup()
    {
        sparse = new MoveSparse(100_000); sparse.Setup(10_000);
        sparseEach = new MoveSparse(100_000, each: true); sparseEach.Setup(10_000);
        dense = new MoveCopyQuery(); dense.Setup(10_000);
        // 참고 엔진도 100,000을 만들고 90,000을 지운 뒤 잰다.
        arch = new ArchWorld(); arch.Populate(100_000, false);
        friflo = new FrifloWorld(); friflo.Populate(100_000, false);
        var keep = new bool[100_000];
        var perm = new Rng(7).Permutation(100_000);
        for (int i = 0; i < 10_000; i++) keep[perm[i]] = true;
        for (int i = 0; i < 100_000; i++)
        {
            if (keep[i]) continue;
            arch.W.Destroy(arch.Live[i]);
            friflo.Live[i].DeleteEntity();
        }
    }

    [GlobalCleanup] public void Cleanup() { sparse.Cleanup(); sparseEach.Cleanup(); dense.Cleanup(); arch.Dispose(); friflo.Dispose(); }

    [Benchmark(Baseline = true)] public double Noru_Dense10k() => dense.Run();
    [Benchmark] public double Noru_Sparse10kOf100k() => sparse.Run();
    [Benchmark] public double Noru_Sparse10kOf100k_Each() => sparseEach.Run();
    [Benchmark] public double Arch_Sparse10kOf100k_Ref() => arch.MoveStep();
    [Benchmark] public double Friflo_Sparse10kOf100k_Ref() => friflo.MoveStep();
}

/// <summary>1회 = 생존 10% 파괴 + 같은 수 생성(초당 10% churn의 1초 분량).</summary>
public class Churn10
{
    [Params(1_000, 10_000, 100_000)] public int N;
    private Churn noru = null!;
    private ArchWorld arch = null!;
    private FrifloWorld friflo = null!;
    private int[] order = [];
    private int archCursor, frifloCursor;
    private Rng archRng, frifloRng;

    [GlobalSetup]
    public void Setup()
    {
        noru = new Churn(); noru.Setup(N);
        arch = new ArchWorld(); arch.Populate(N, false);
        friflo = new FrifloWorld(); friflo.Populate(N, false);
        order = new Rng(11).Permutation(N);
        archRng = new Rng(13); frifloRng = new Rng(13);
    }

    [GlobalCleanup] public void Cleanup() { noru.Cleanup(); arch.Dispose(); friflo.Dispose(); }

    [Benchmark(Baseline = true)] public double Noru() => noru.Run();

    [Benchmark]
    public double Arch_Ref()
    {
        int k = Math.Max(1, N / 10);
        for (int i = 0; i < k; i++)
        {
            int at = order[archCursor]; archCursor = (archCursor + 1) % order.Length;
            arch.W.Destroy(arch.Live[at]);
            arch.Live[at] = arch.Spawn(ref archRng);
        }
        return k;
    }

    [Benchmark]
    public double Friflo_Ref()
    {
        int k = Math.Max(1, N / 10);
        for (int i = 0; i < k; i++)
        {
            int at = order[frifloCursor]; frifloCursor = (frifloCursor + 1) % order.Length;
            friflo.Live[at].DeleteEntity();
            friflo.Live[at] = friflo.Spawn(ref frifloRng);
        }
        return k;
    }
}

/// <summary>1회 = 생존 10%에 Health 추가 후 제거.</summary>
public class AddRemove10
{
    [Params(1_000, 10_000, 100_000)] public int N;
    private AddRemove noru = null!;
    private ArchWorld arch = null!;
    private FrifloWorld friflo = null!;
    private int[] order = [];
    private int archCursor, frifloCursor;

    [GlobalSetup]
    public void Setup()
    {
        noru = new AddRemove(); noru.Setup(N);
        arch = new ArchWorld(); arch.Populate(N, false);
        friflo = new FrifloWorld(); friflo.Populate(N, false);
        order = new Rng(17).Permutation(N);
    }

    [GlobalCleanup] public void Cleanup() { noru.Cleanup(); arch.Dispose(); friflo.Dispose(); }

    [Benchmark(Baseline = true)] public double Noru() => noru.Run();

    [Benchmark]
    public double Arch_Ref()
    {
        int k = Math.Max(1, N / 10), start = archCursor;
        for (int i = 0; i < k; i++) arch.W.Add(arch.Live[order[(start + i) % N]], new RHealth { Value = i });
        for (int i = 0; i < k; i++) arch.W.Remove<RHealth>(arch.Live[order[(start + i) % N]]);
        archCursor = (start + k) % N;
        return k;
    }

    [Benchmark]
    public double Friflo_Ref()
    {
        int k = Math.Max(1, N / 10), start = frifloCursor;
        for (int i = 0; i < k; i++) friflo.Live[order[(start + i) % N]].AddComponent(new RHealth { Value = i });
        for (int i = 0; i < k; i++) friflo.Live[order[(start + i) % N]].RemoveComponent<RHealth>();
        frifloCursor = (start + k) % N;
        return k;
    }
}

/// <summary>컴포넌트 1/2/4개 query 후 각 결과의 Position.X를 읽는다. 모든 엔티티가 네 컴포넌트를 가진다.</summary>
public class QueryIter
{
    [Params(1_000, 10_000, 100_000)] public int N;
    [Params(1, 2, 4)] public int Arity;
    private QueryIterate query = null!, copy = null!;
    private QueryEach each = null!;
    private ArchWorld arch = null!;
    private FrifloWorld friflo = null!;

    [GlobalSetup]
    public void Setup()
    {
        query = new QueryIterate(Arity, copy: false); query.Setup(N);
        copy = new QueryIterate(Arity, copy: true); copy.Setup(N);
        each = new QueryEach(Arity); each.Setup(N);
        arch = new ArchWorld(); arch.Populate(N, true);
        friflo = new FrifloWorld(); friflo.Populate(N, true);
    }

    [GlobalCleanup] public void Cleanup() { query.Cleanup(); copy.Cleanup(); each.Cleanup(); arch.Dispose(); friflo.Dispose(); }

    [Benchmark(Baseline = true)] public double Noru_CopyQuery() => copy.Run();
    [Benchmark] public double Noru_Query() => query.Run();
    [Benchmark] public double Noru_Each() => each.Run();
    [Benchmark] public double Arch_InlineQuery_Ref() => arch.QuerySum(Arity);
    [Benchmark] public double Friflo_Chunks_Ref() => friflo.QuerySum(Arity);
}

/// <summary>
/// 이동 1프레임 비용 분해. 같은 월드(위치·속도·진영 N개)에서 query 스캔만, Get 세 번만, IsAlive만, Has만 따로 잰다.
/// 핸들 배열은 Setup에서 한 번 모아 두므로 Get/IsAlive/Has 쪽에는 스캔 비용이 없다.
/// </summary>
public class Breakdown
{
    [Params(10_000, 100_000)] public int N;
    private World world = null!;
    private Entity[] scratch = [];
    private Entity[] handles = [];

    [GlobalSetup]
    public void Setup()
    {
        world = new World(N);
        var rng = new Rng(42);
        for (int i = 0; i < N; i++)
        {
            var e = world.Create();
            world.Set(e, new Position { X = rng.NextFloat() });
            world.Set(e, new Velocity { X = rng.NextFloat() });
            world.Set(e, new Faction { Id = rng.Next(4) });
        }
        scratch = new Entity[world.Capacity];
        handles = world.Query<Position, Velocity, Faction>();
    }

    [GlobalCleanup] public void Cleanup() => world.Dispose();

    [Benchmark(Baseline = true)] public int CopyQuery3_ScanOnly() => world.CopyQuery<Position, Velocity, Faction>(scratch);
    [Benchmark] public int CopyQuery1_ScanOnly() => world.CopyQuery<Position>(scratch);
    [Benchmark] public int CopyEntities_ScanOnly() => world.CopyEntities(scratch);

    [Benchmark]
    public double Get3_PerEntity()
    {
        double sum = 0;
        foreach (var e in handles)
        {
            ref var p = ref world.Get<Position>(e);
            var v = world.Get<Velocity>(e);
            sum += p.X + v.X + world.Get<Faction>(e).Id;
        }
        return sum;
    }

    [Benchmark]
    public double TryGet3_PerEntity()
    {
        double sum = 0;
        foreach (var e in handles)
        {
            world.TryGet<Position>(e, out var p); world.TryGet<Velocity>(e, out var v); world.TryGet<Faction>(e, out var f);
            sum += p.X + v.X + f.Id;
        }
        return sum;
    }

    [Benchmark]
    public int IsAlive_PerEntity()
    {
        int alive = 0;
        foreach (var e in handles) if (world.IsAlive(e)) alive++;
        return alive;
    }

    [Benchmark]
    public int Has1_PerEntity()
    {
        int has = 0;
        foreach (var e in handles) if (world.Has<Position>(e)) has++;
        return has;
    }
}
