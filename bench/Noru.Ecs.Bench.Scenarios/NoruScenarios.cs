// Noru.Ecs 벤치 시나리오. 3단계 비교 때는 이 파일을 이전 백엔드(커밋 29c200c의 타입별 저장소)로도 컴파일해 나란히 쟀고,
// 결과 수용 뒤 그 사본을 지웠다(보고서 docs/perf/step-3-archetype-2026-11-24.md).
using Noru.Ecs;
namespace Noru.Ecs.Bench;

/// <summary>Noru.Ecs 시나리오. 한 번의 Run이 측정 단위 하나다(이동 1프레임, churn 1초 분량 등).</summary>
public abstract class NoruScenario : BenchScenario
{
    public const float Dt = 1f / 60f;
    protected World World = null!;
    protected Entity[] Scratch = [];

    public override string Backend => "archetype";
    public override void Cleanup() => World?.Dispose();

    /// <summary>벤치 전용(청크 크기 측정 chunksweep): 0이면 라이브러리 기본값. FirstChunkRows가 음수면 기본값이다.</summary>
    public static int ChunkBytes;
    public static int FirstChunkRows = -1;

    protected static World NewWorld(int capacity, int maxCapacity) =>
        ChunkBytes > 0 || FirstChunkRows >= 0
            ? new World(capacity, uint.MaxValue, maxCapacity, ChunkBytes > 0 ? ChunkBytes : World.DefaultChunkBytes,
                FirstChunkRows >= 0 ? FirstChunkRows : World.DefaultFirstChunkRows)
            : new World(capacity, maxCapacity: maxCapacity);

    /// <summary>모든 엔티티에 위치·속도·진영(+선택적으로 Health)을 준 월드를 만든다.</summary>
    protected Entity[] Populate(int capacity, int n, bool withHealth, uint seed = 42)
    {
        World = NewWorld(capacity, Math.Max(capacity, 1_000_000));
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

    /// <summary>직접 순회(Each 열거자): 핸들 버퍼와 Get 없이 저장 슬롯 ref를 바로 받는다.</summary>
    protected double MoveWithEach()
    {
        double sum = 0;
        foreach (var row in World.Each<Position, Velocity, Faction>())
        {
            ref var p = ref row.Item1;
            ref readonly var v = ref row.Item2;
            float s = row.Item3.Id == 0 ? 0.5f : 1f;
            p.X += v.X * Dt * s; p.Y += v.Y * Dt * s;
            sum += p.X;
        }
        return sum;
    }

    /// <summary>직접 순회(Each().Chunks() 구간): 구간마다 정렬된 Span을 돈다.</summary>
    protected double MoveWithChunks()
    {
        double sum = 0;
        foreach (var chunk in World.Each<Position, Velocity, Faction>().Chunks())
        {
            var ps = chunk.Item1; ReadOnlySpan<Velocity> vs = chunk.Item2; ReadOnlySpan<Faction> fs = chunk.Item3;
            // 구간 안 누적은 구간마다 지역 변수에 한다. 바깥 sum은 MoveNext 호출을 건너 살아 있어 JIT가 메모리에 두기 쉽다(측정: 34µs → 아래).
            double local = 0;
            for (int i = 0; i < ps.Length; i++)
            {
                ref var p = ref ps[i];
                float s = fs[i].Id == 0 ? 0.5f : 1f;
                p.X += vs[i].X * Dt * s; p.Y += vs[i].Y * Dt * s;
                local += p.X;
            }
            sum += local;
        }
        return sum;
    }

    /// <summary>struct 방문자(벤치 전용 프로토타입, 공개 API 아님).</summary>
    protected double MoveWithVisitor()
    {
        var visitor = new MoveVisitor();
        VisitorProto.ForEach<Position, Velocity, Faction, MoveVisitor>(World, ref visitor);
        return visitor.Sum;
    }

    protected double Move(MoveForm form) => form switch
    {
        MoveForm.CopyQuery => MoveWithCopyQuery(),
        MoveForm.Each => MoveWithEach(),
        MoveForm.Chunks => MoveWithChunks(),
        _ => MoveWithVisitor(),
    };

    private struct MoveVisitor : IProtoVisitor<Position, Velocity, Faction>
    {
        public double Sum;
        public void Visit(Entity entity, ref Position p, ref Velocity v, ref Faction f)
        {
            float s = f.Id == 0 ? 0.5f : 1f;
            p.X += v.X * Dt * s; p.Y += v.Y * Dt * s;
            Sum += p.X;
        }
    }
}

public enum MoveForm { CopyQuery, Each, Chunks, Visitor }

/// <summary>청크 이동과 같은 초기 값과 연산을 가진 구조체 배열 기준 루프다.</summary>
public sealed class MoveArray : NoruScenario
{
    Position[] positions = [];
    Velocity[] velocities = [];
    Faction[] factions = [];
    public override string Name => "move/array";
    protected override void SetupCore(int n)
    {
        positions = new Position[n]; velocities = new Velocity[n]; factions = new Faction[n];
        var rng = new Rng(42);
        for (int i = 0; i < n; i++)
        {
            positions[i] = new Position { X = rng.NextFloat() * 2 - 1, Y = rng.NextFloat() * 2 - 1 };
            velocities[i] = new Velocity { X = rng.NextFloat() * .4f - .2f, Y = rng.NextFloat() * .4f - .2f };
            factions[i] = new Faction { Id = rng.Next(4) };
        }
    }
    public override double Run()
    {
        double sum = 0;
        for (int i = 0; i < positions.Length; i++)
        {
            float s = factions[i].Id == 0 ? 0.5f : 1f;
            positions[i].X += velocities[i].X * NoruScenario.Dt * s;
            positions[i].Y += velocities[i].Y * NoruScenario.Dt * s;
            sum += positions[i].X;
        }
        return sum;
    }
    public override void Cleanup() { positions = []; velocities = []; factions = []; }
}

internal static class MoveFormNames
{
    public static string Of(MoveForm f) => f switch
    {
        MoveForm.CopyQuery => "copyquery", MoveForm.Each => "each", MoveForm.Chunks => "chunks", _ => "proto-visitor",
    };
}

/// <summary>이동 1프레임을 직접 순회 API로. each = foreach 열거자, chunks = 구간 Span, proto-visitor = 방문자 프로토타입.</summary>
public sealed class MoveEach(MoveForm form) : NoruScenario
{
    public override string Name => "move/" + MoveFormNames.Of(form);
    protected override void SetupCore(int n) => Populate(n, n, false);
    public override double Run() => Move(form);
}

/// <summary>
/// 구간(chunk)이 짧게 쪼개지는 월드에서 같은 이동을 돈다(코디네이터 요청: A4 약점 확인).
/// frag10/frag50/frag90 = 모든 엔티티가 위치·속도를 갖고 진영만 무작위 10%/50%/90% 빠짐(세 컴포넌트를 모두 가진 비율 90%/50%/10%).
/// runL(L=1,2,4,...) = 슬롯 L개마다 하나씩 진영을 뺀다(구간 길이를 정확히 L로 고정해 손익분기를 찾는다). holes10 = 무작위 10% 파괴 뒤 채우지 않음.
/// churned = 1단계 churn(10% 파괴+생성)을 10회 돈 직후. 새 엔티티는 세 컴포넌트를 모두 받는다.
/// </summary>
public sealed class MoveShaped(string shape, MoveForm form) : NoruScenario
{
    public override string Name => $"move-{shape}/{MoveFormNames.Of(form)}";
    protected override void SetupCore(int n)
    {
        var all = Populate(n, n, false);
        var rng = new Rng(99);
        switch (shape)
        {
            case "frag10": foreach (var e in all) if (rng.Next(100) < 10) World.Remove<Faction>(e); break;
            case "frag50": foreach (var e in all) if (rng.Next(100) < 50) World.Remove<Faction>(e); break;
            case "frag90": foreach (var e in all) if (rng.Next(100) < 90) World.Remove<Faction>(e); break;
            case var r when r.StartsWith("run", StringComparison.Ordinal):
                int runLength = int.Parse(r.Substring(3), System.Globalization.CultureInfo.InvariantCulture);
                // 슬롯 순서대로 L개 유지, 1개 제외를 반복한다(Populate는 슬롯 0부터 차례로 배정한다).
                for (int i = 0; i < all.Length; i++) if (i % (runLength + 1) == runLength) World.Remove<Faction>(all[i]);
                break;
            case "holes10": foreach (var e in all) if (rng.Next(100) < 10) World.Destroy(e); break;
            case "mixed8":
                // 모든 엔티티가 이동 query와 일치하고, 무관한 컴포넌트 셋(Health, Extra1, Extra2)을 무작위로 가진다(조합 8가지).
                // 일치 아키타입이 8개로 나뉜다(아키타입 저장에 불리한 모양. 이전 타입별 저장소에서는 구간이 길게 유지됐다).
                foreach (var e in all)
                {
                    int bits = rng.Next(8);
                    if ((bits & 1) != 0) World.Set(e, new Health { Value = 1 });
                    if ((bits & 2) != 0) World.Set(e, new Extra1 { V = 1 });
                    if ((bits & 4) != 0) World.Set(e, new Extra2 { V = 1 });
                }
                break;
            case "churned":
                var order = new Rng(11).Permutation(n);
                var spawn = new Rng(13);
                int cursor = 0, k = Math.Max(1, n / 10);
                for (int round = 0; round < 10; round++)
                    for (int i = 0; i < k; i++)
                    {
                        int at = order[cursor]; cursor = (cursor + 1) % n;
                        World.Destroy(all[at]);
                        all[at] = Spawn(ref spawn);
                    }
                break;
            default: throw new ArgumentException(shape);
        }
    }
    public override double Run() => Move(form);

    /// <summary>현재 월드의 구간 길이 목록(보고용: 평균·중앙값).</summary>
    public List<int> ChunkLengths()
    {
        var lengths = new List<int>();
        foreach (var c in World.Each<Position, Velocity, Faction>().Chunks()) lengths.Add(c.Length);
        return lengths;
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
public sealed class MoveSparse(int capacity = 100_000, bool each = false) : NoruScenario
{
    public override string Name => $"move/sparse-cap{capacity}{(each ? "/each" : "")}";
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
    public override double Run() => each ? MoveWithEach() : MoveWithCopyQuery();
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

/// <summary>컴포넌트 1/2/4개 직접 순회(Each 열거자)로 Position.X를 읽는다. QueryIterate와 같은 월드다.</summary>
public sealed class QueryEach(int arity) : NoruScenario
{
    public override string Name => $"query{arity}/each";
    protected override void SetupCore(int n) => Populate(n, n, true);
    public override double Run()
    {
        double sum = 0;
        switch (arity)
        {
            case 1: foreach (var r in World.Each<Position>()) sum += r.Item1.X; break;
            case 2: foreach (var r in World.Each<Position, Velocity>()) sum += r.Item1.X; break;
            default: foreach (var r in World.Each<Position, Velocity, Faction, Health>()) sum += r.Item1.X; break;
        }
        return sum;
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

/// <summary>
/// 임의 접근 비용(3단계: 아키타입 백엔드의 간접 참조 추가 비용). 핸들 배열은 Setup에서 한 번 모으므로 Run에는 스캔이 없다.
/// get3 = Get 세 번, tryget3 = TryGet 세 번, set1 = 이미 있는 컴포넌트 덮어쓰기, has1 = Has, isalive = IsAlive.
/// slot = 슬롯 오름차순, shuffled = 무작위 순서. access-frag50은 진영을 절반 뺀 월드에서 위치·속도만 읽는다.
/// </summary>
public sealed class Access(string op, bool shuffled, bool mixed = false) : NoruScenario
{
    private Entity[] handles = [];
    public override string Name => $"access{(mixed ? "-frag50" : "")}/{op}-{(shuffled ? "shuffled" : "slot")}";
    protected override void SetupCore(int n)
    {
        var all = Populate(n, n, false);
        if (mixed) { var rng = new Rng(99); foreach (var e in all) if (rng.Next(100) < 50) World.Remove<Faction>(e); }
        handles = World.QueryEntities();
        if (shuffled) { var perm = new Rng(5).Permutation(handles.Length); var src = handles; handles = perm.Select(i => src[i]).ToArray(); }
    }
    public override double Run()
    {
        var w = World;
        double sum = 0;
        switch (op)
        {
            case "get3" when mixed:
                foreach (var e in handles) { ref var p = ref w.Get<Position>(e); sum += p.X + w.Get<Velocity>(e).X; }
                break;
            case "get3":
                foreach (var e in handles) { ref var p = ref w.Get<Position>(e); sum += p.X + w.Get<Velocity>(e).X + w.Get<Faction>(e).Id; }
                break;
            case "tryget3":
                foreach (var e in handles)
                {
                    w.TryGet<Position>(e, out var p); w.TryGet<Velocity>(e, out var v); w.TryGet<Faction>(e, out var f);
                    sum += p.X + v.X + f.Id;
                }
                break;
            case "set1":
                foreach (var e in handles) w.Set(e, new Velocity { X = 0.1f, Y = 0.2f });
                sum = handles.Length;
                break;
            case "has1":
                foreach (var e in handles) if (w.Has<Faction>(e)) sum++;
                break;
            default:
                foreach (var e in handles) if (w.IsAlive(e)) sum++;
                break;
        }
        return sum;
    }
}

/// <summary>
/// 생성과 파괴. 한 번의 Run이 엔티티 N개를 만들고(위치·속도·진영) 모두 파괴한다. 월드·슬롯·청크는 Run 사이에 다시 쓴다.
/// createset = Create 뒤 Set 세 번(이전 방식. 아키타입 백엔드에서는 Set마다 아키타입 이동), spawn = 선언형 생성 Spawn(아키타입 백엔드만),
/// spawnset = Spawn(기본값 셋) 뒤 Set 세 번 덮어쓰기(아키타입 핸들로 만든 뒤 값을 채우는 방식과 같은 비용 모양, 아키타입 백엔드만).
/// </summary>
public sealed class CreateDestroy(string mode) : NoruScenario
{
    private Entity[] live = [];
    public override string Name => $"lifecycle/{mode}";
    protected override void SetupCore(int n)
    {
        World = NewWorld(n, Math.Max(n, 1_000_000));
        live = new Entity[n];
        Run();   // 슬롯·청크를 한 번 만들어 둔다(정상 상태를 잰다)
    }
    public override double Run()
    {
        var w = World;
        var rng = new Rng(3);
        var spawned = live;
        for (int i = 0; i < spawned.Length; i++)
        {
            var p = new Position { X = rng.NextFloat(), Y = 1 };
            var v = new Velocity { X = 0.1f, Y = 0.2f };
            var f = new Faction { Id = i & 3 };
            switch (mode)
            {
                case "spawn": spawned[i] = w.Spawn(p, v, f); break;
                case "spawnset":
                    var made = w.Spawn(default(Position), default(Velocity), default(Faction));
                    w.Set(made, p); w.Set(made, v); w.Set(made, f);
                    spawned[i] = made;
                    break;
                default:
                    var e = w.Create();
                    w.Set(e, p); w.Set(e, v); w.Set(e, f);
                    spawned[i] = e;
                    break;
            }
        }
        double sum = 0;
        foreach (var e in spawned) { sum += e.Generation; w.Destroy(e); }
        return sum;
    }
}

/// <summary>churn/10pct와 같되 새 엔티티를 Spawn으로 만든다(아키타입 백엔드만).</summary>
public sealed class ChurnSpawn : NoruScenario
{
    private Entity[] live = [];
    private int[] order = [];
    private int cursor;
    private Rng rng;
    public override string Name => "churn/10pct-spawn";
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
            var e = World.Spawn(
                new Position { X = rng.NextFloat() * 2 - 1, Y = rng.NextFloat() * 2 - 1 },
                new Velocity { X = rng.NextFloat() * .4f - .2f, Y = rng.NextFloat() * .4f - .2f },
                new Faction { Id = rng.Next(4) });
            live[at] = e;
            sum += e.Generation;
        }
        return sum;
    }
}

public static class NoruScenarios
{
    /// <summary>구간이 쪼개진 월드 모양(MoveShaped). 러너 매트릭스와 BenchmarkDotNet AccessForms가 같은 목록을 쓴다.</summary>
    public static readonly string[] Shapes = { "frag10", "frag50", "frag90", "holes10", "churned", "mixed8", "run1", "run2", "run4", "run8", "run16", "run32", "run64" };

    /// <summary>시나리오 목록.</summary>
    public static IEnumerable<NoruScenario> All()
    {
        yield return new MoveCopyQuery();
        yield return new MoveQuery();
        yield return new MoveArray();
        foreach (var form in new[] { MoveForm.Each, MoveForm.Chunks, MoveForm.Visitor }) yield return new MoveEach(form);
        foreach (var shape in Shapes)
            foreach (var form in new[] { MoveForm.CopyQuery, MoveForm.Each, MoveForm.Chunks, MoveForm.Visitor }) yield return new MoveShaped(shape, form);
        yield return new MoveSparse();
        yield return new MoveSparse(each: true);
        yield return new Churn();
        yield return new ChurnSpawn();
        foreach (var s in MoveSystemScenario.All()) yield return s;   // 소스 생성기 비교(GeneratedScenarios.cs)
        yield return new AddRemove();
        yield return new CreateDestroy("createset");
        yield return new CreateDestroy("spawn");
        yield return new CreateDestroy("spawnset");
        foreach (var op in new[] { "get3", "tryget3", "set1", "has1", "isalive" })
            foreach (bool shuffled in new[] { false, true }) yield return new Access(op, shuffled);
        yield return new Access("get3", shuffled: false, mixed: true);
        yield return new Access("get3", shuffled: true, mixed: true);
        foreach (int arity in new[] { 1, 2, 4 })
        {
            yield return new QueryIterate(arity, copy: false);
            yield return new QueryIterate(arity, copy: true);
            yield return new QueryEach(arity);
        }
    }

    public static NoruScenario Create(string name) =>
        All().FirstOrDefault(s => s.Name == name) ?? throw new ArgumentException("unknown scenario " + name);
}
