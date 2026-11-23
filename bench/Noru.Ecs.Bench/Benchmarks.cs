using BenchmarkDotNet.Attributes;
using Noru.Ecs.Bench.Reference;
using RHealth = Noru.Ecs.Bench.Reference.Health;

namespace Noru.Ecs.Bench;

// 메서드 이름: Legacy_*는 이전 백엔드(타입별 저장소, 2단계 끝), Noru_*는 새 아키타입 백엔드, Arch_*/Friflo_*는 참고 값(수명 계약이 다름).
// 3단계부터 두 백엔드를 같은 프로세스·같은 클래스에서 나란히 잰다(Catalog의 같은 이름 시나리오).

internal static class Make
{
    public static BenchScenario Scenario(string backend, string name, int n)
    {
        var s = Catalog.Create(backend, name);
        s.Setup(n);
        return s;
    }
    public static BenchScenario L(string name, int n) => Scenario(Catalog.Legacy, name, n);
    public static BenchScenario A(string name, int n) => Scenario(Catalog.Archetype, name, n);
}

/// <summary>이동 시스템 1프레임: 위치·속도·진영 세 컴포넌트를 가진 엔티티 N개를 갱신한다.</summary>
public class Move
{
    [Params(1_000, 10_000, 100_000)] public int N;
    private BenchScenario lCopy = null!, lEach = null!, lChunks = null!, copy = null!, query = null!, each = null!, chunks = null!;
    private ArchWorld arch = null!;
    private FrifloWorld friflo = null!;

    [GlobalSetup]
    public void Setup()
    {
        lCopy = Make.L("move/copyquery", N); lEach = Make.L("move/each", N); lChunks = Make.L("move/chunks", N);
        copy = Make.A("move/copyquery", N); query = Make.A("move/query", N); each = Make.A("move/each", N); chunks = Make.A("move/chunks", N);
        arch = new ArchWorld(); arch.Populate(N, false);
        friflo = new FrifloWorld(); friflo.Populate(N, false);
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        foreach (var s in new[] { lCopy, lEach, lChunks, copy, query, each, chunks }) s.Cleanup();
        arch.Dispose(); friflo.Dispose();
    }

    [Benchmark(Baseline = true)] public double Legacy_CopyQuery() => lCopy.Run();
    [Benchmark] public double Noru_CopyQuery() => copy.Run();
    [Benchmark] public double Noru_Query() => query.Run();
    [Benchmark] public double Legacy_Each() => lEach.Run();
    [Benchmark] public double Noru_Each() => each.Run();
    [Benchmark] public double Legacy_Chunks() => lChunks.Run();
    [Benchmark] public double Noru_Chunks() => chunks.Run();
    [Benchmark] public double Arch_InlineQuery_Ref() => arch.MoveStep();
    [Benchmark] public double Friflo_Chunks_Ref() => friflo.MoveStep();
}

/// <summary>용량 대비 생존 비율이 낮은 월드(용량 100,000, 생존 10,000)와 같은 수의 조밀한 월드 비교.</summary>
public class Sparse
{
    private BenchScenario lSparse = null!, lSparseEach = null!, sparse = null!, sparseEach = null!, dense = null!;
    private ArchWorld arch = null!;
    private FrifloWorld friflo = null!;

    [GlobalSetup]
    public void Setup()
    {
        lSparse = Make.L("move/sparse-cap100000", 10_000); lSparseEach = Make.L("move/sparse-cap100000/each", 10_000);
        sparse = Make.A("move/sparse-cap100000", 10_000); sparseEach = Make.A("move/sparse-cap100000/each", 10_000);
        dense = Make.A("move/copyquery", 10_000);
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

    [GlobalCleanup]
    public void Cleanup()
    {
        foreach (var s in new[] { lSparse, lSparseEach, sparse, sparseEach, dense }) s.Cleanup();
        arch.Dispose(); friflo.Dispose();
    }

    [Benchmark(Baseline = true)] public double Legacy_Sparse10kOf100k() => lSparse.Run();
    [Benchmark] public double Noru_Sparse10kOf100k() => sparse.Run();
    [Benchmark] public double Legacy_Sparse10kOf100k_Each() => lSparseEach.Run();
    [Benchmark] public double Noru_Sparse10kOf100k_Each() => sparseEach.Run();
    [Benchmark] public double Noru_Dense10k() => dense.Run();
    [Benchmark] public double Arch_Sparse10kOf100k_Ref() => arch.MoveStep();
    [Benchmark] public double Friflo_Sparse10kOf100k_Ref() => friflo.MoveStep();
}

/// <summary>1회 = 생존 10% 파괴 + 같은 수 생성(초당 10% churn의 1초 분량).</summary>
public class Churn10
{
    [Params(1_000, 10_000, 100_000)] public int N;
    private BenchScenario legacy = null!, noru = null!, noruSpawn = null!;
    private ArchWorld arch = null!;
    private FrifloWorld friflo = null!;
    private int[] order = [];
    private int archCursor, frifloCursor;
    private Rng archRng, frifloRng;

    [GlobalSetup]
    public void Setup()
    {
        legacy = Make.L("churn/10pct", N); noru = Make.A("churn/10pct", N); noruSpawn = Make.A("churn/10pct-spawn", N);
        arch = new ArchWorld(); arch.Populate(N, false);
        friflo = new FrifloWorld(); friflo.Populate(N, false);
        order = new Rng(11).Permutation(N);
        archRng = new Rng(13); frifloRng = new Rng(13);
    }

    [GlobalCleanup] public void Cleanup() { legacy.Cleanup(); noru.Cleanup(); noruSpawn.Cleanup(); arch.Dispose(); friflo.Dispose(); }

    [Benchmark(Baseline = true)] public double Legacy_CreateSet() => legacy.Run();
    [Benchmark] public double Noru_CreateSet() => noru.Run();
    [Benchmark] public double Noru_Spawn() => noruSpawn.Run();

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

/// <summary>1회 = 엔티티 N개 생성(위치·속도·진영) 후 모두 파괴. Create+Set 세 번, Spawn, Spawn(기본값)+Set 덮어쓰기 비교.</summary>
public class Lifecycle
{
    [Params(1_000, 10_000, 100_000)] public int N;
    private BenchScenario legacy = null!, createSet = null!, spawn = null!, spawnSet = null!;

    [GlobalSetup]
    public void Setup()
    {
        legacy = Make.L("lifecycle/createset", N); createSet = Make.A("lifecycle/createset", N);
        spawn = Make.A("lifecycle/spawn", N); spawnSet = Make.A("lifecycle/spawnset", N);
    }

    [GlobalCleanup] public void Cleanup() { legacy.Cleanup(); createSet.Cleanup(); spawn.Cleanup(); spawnSet.Cleanup(); }

    [Benchmark(Baseline = true)] public double Legacy_CreateSet() => legacy.Run();
    [Benchmark] public double Noru_CreateSet() => createSet.Run();
    [Benchmark] public double Noru_Spawn() => spawn.Run();
    [Benchmark] public double Noru_SpawnDefaultThenSet() => spawnSet.Run();
}

/// <summary>1회 = 생존 10%에 Health 추가 후 제거.</summary>
public class AddRemove10
{
    [Params(1_000, 10_000, 100_000)] public int N;
    private BenchScenario legacy = null!, noru = null!;
    private ArchWorld arch = null!;
    private FrifloWorld friflo = null!;
    private int[] order = [];
    private int archCursor, frifloCursor;

    [GlobalSetup]
    public void Setup()
    {
        legacy = Make.L("addremove/10pct", N); noru = Make.A("addremove/10pct", N);
        arch = new ArchWorld(); arch.Populate(N, false);
        friflo = new FrifloWorld(); friflo.Populate(N, false);
        order = new Rng(17).Permutation(N);
    }

    [GlobalCleanup] public void Cleanup() { legacy.Cleanup(); noru.Cleanup(); arch.Dispose(); friflo.Dispose(); }

    [Benchmark(Baseline = true)] public double Legacy() => legacy.Run();
    [Benchmark] public double Noru() => noru.Run();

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
    private BenchScenario lCopy = null!, lEach = null!, copy = null!, query = null!, each = null!;
    private ArchWorld arch = null!;
    private FrifloWorld friflo = null!;

    [GlobalSetup]
    public void Setup()
    {
        lCopy = Make.L($"query{Arity}/copyquery", N); lEach = Make.L($"query{Arity}/each", N);
        copy = Make.A($"query{Arity}/copyquery", N); query = Make.A($"query{Arity}/query", N); each = Make.A($"query{Arity}/each", N);
        arch = new ArchWorld(); arch.Populate(N, true);
        friflo = new FrifloWorld(); friflo.Populate(N, true);
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        foreach (var s in new[] { lCopy, lEach, copy, query, each }) s.Cleanup();
        arch.Dispose(); friflo.Dispose();
    }

    [Benchmark(Baseline = true)] public double Legacy_CopyQuery() => lCopy.Run();
    [Benchmark] public double Noru_CopyQuery() => copy.Run();
    [Benchmark] public double Noru_Query() => query.Run();
    [Benchmark] public double Legacy_Each() => lEach.Run();
    [Benchmark] public double Noru_Each() => each.Run();
    [Benchmark] public double Arch_InlineQuery_Ref() => arch.QuerySum(Arity);
    [Benchmark] public double Friflo_Chunks_Ref() => friflo.QuerySum(Arity);
}

/// <summary>
/// 임의 접근 비용(아키타입 백엔드의 간접 참조 추가 비용). 핸들 배열은 Setup에서 한 번 모은다(스캔 없음).
/// Op: get3(Get 세 번), tryget3, set1(덮어쓰기), has1, isalive. Order: slot(슬롯 오름차순) 또는 shuffled(무작위).
/// </summary>
public class AccessCost
{
    [Params(10_000, 100_000)] public int N;
    [Params("get3", "tryget3", "set1", "has1", "isalive")] public string Op = "get3";
    [Params("slot", "shuffled")] public string Order = "slot";
    private BenchScenario legacy = null!, noru = null!;

    [GlobalSetup]
    public void Setup()
    {
        legacy = Make.L($"access/{Op}-{Order}", N);
        noru = Make.A($"access/{Op}-{Order}", N);
    }

    [GlobalCleanup] public void Cleanup() { legacy.Cleanup(); noru.Cleanup(); }

    [Benchmark(Baseline = true)] public double Legacy() => legacy.Run();
    [Benchmark] public double Noru() => noru.Run();
}

/// <summary>query 스캔만(핸들 복사). 이전 선형 스캔과 새 비트 집합 슬롯순 수집 비교.</summary>
public class ScanOnly
{
    [Params(10_000, 100_000)] public int N;
    private Noru.Ecs.Legacy.World legacy = null!;
    private World noru = null!;
    private Entity[] scratch = [];
    private Noru.Ecs.Legacy.Entity[] legacyScratch = [];

    [GlobalSetup]
    public void Setup()
    {
        legacy = new Noru.Ecs.Legacy.World(N);
        noru = new World(N);
        var rng = new Rng(42);
        for (int i = 0; i < N; i++)
        {
            var p = new Position { X = rng.NextFloat() }; var v = new Velocity { X = rng.NextFloat() }; var f = new Faction { Id = rng.Next(4) };
            var l = legacy.Create(); legacy.Set(l, p); legacy.Set(l, v); legacy.Set(l, f);
            noru.Spawn(p, v, f);
        }
        scratch = new Entity[N];
        legacyScratch = new Noru.Ecs.Legacy.Entity[N];
    }

    [GlobalCleanup] public void Cleanup() { legacy.Dispose(); noru.Dispose(); }

    [Benchmark(Baseline = true)] public int Legacy_CopyQuery3() => legacy.CopyQuery<Position, Velocity, Faction>(legacyScratch);
    [Benchmark] public int Noru_CopyQuery3() => noru.CopyQuery<Position, Velocity, Faction>(scratch);
    [Benchmark] public int Legacy_CopyEntities() => legacy.CopyEntities(legacyScratch);
    [Benchmark] public int Noru_CopyEntities() => noru.CopyEntities(scratch);
}
