using Noru.Ecs;

readonly record struct AA(int V);
readonly record struct AB(int V);
readonly record struct AC(int V);
readonly record struct AD(int V);
readonly record struct AE(int V);
readonly record struct AF(int V);
readonly record struct AG(int V);
readonly record struct AH(int V);
readonly record struct ATag;
struct ARef { public object? Payload; public int V; }

/// <summary>
/// 3단계 아키타입 저장의 계약 테스트. 아키타입 이동(추가·제거), 이동 중 순회, 이동 뒤 죽은 핸들과 세대, 선언형 생성(Spawn),
/// 구간이 아키타입 청크가 되는 것, 좁힌 ref 수명 계약을 확인한다. 청크 경계는 내부 생성자로 청크를 작게 만들어 자주 지나게 한다.
/// </summary>
static class ArchetypeTests
{
    public static (string, Action)[] All() => new (string, Action)[]
    {
        ("archetype-move-preserves-values", MovePreservesValues),
        ("archetype-move-during-iteration", MoveDuringIteration),
        ("archetype-dead-handle-and-generation", DeadHandleAndGeneration),
        ("archetype-chunks-are-iteration-runs", ChunksAreRuns),
        ("archetype-ref-contract", RefContract),
        ("archetype-references-released-on-move", ReferencesReleased),
        ("spawn-declarative", SpawnDeclarative),
        ("spawn-buffered-and-zero-alloc", SpawnBufferedAndZeroAlloc),
    };

    // 작은 청크(행 3개 안팎)에서 추가·제거를 반복해도 모든 엔티티 값이 모델과 같고, 저장 불변식이 유지된다.
    static void MovePreservesValues()
    {
        foreach (int firstRows in new[] { 0, 1, 2 })
        {
            using var w = new World(4, uint.MaxValue, 10_000, chunkBytes: 40, firstChunkRows: firstRows);
            var rng = new Random(5 + firstRows);
            var model = new Dictionary<Entity, int?[]>();
            for (int i = 0; i < 60; i++) { var e = w.Create(); model[e] = new int?[4]; }
            for (int step = 0; step < 3000; step++)
            {
                var e = model.Keys.ElementAt(rng.Next(model.Count));
                int type = rng.Next(4), value = rng.Next(1_000_000);
                bool add = rng.Next(3) != 0;
                var values = model[e];
                if (add)
                {
                    switch (type) { case 0: w.Set(e, new AA(value)); break; case 1: w.Set(e, new AB(value)); break; case 2: w.Set(e, new AC(value)); break; default: w.Set(e, new AD(value)); break; }
                    values[type] = value;
                }
                else
                {
                    bool removed = type switch { 0 => w.Remove<AA>(e), 1 => w.Remove<AB>(e), 2 => w.Remove<AC>(e), _ => w.Remove<AD>(e) };
                    Check(removed == (values[type] != null));
                    values[type] = null;
                }
                if (rng.Next(50) == 0)
                {
                    var victim = model.Keys.ElementAt(rng.Next(model.Count));
                    Check(w.Destroy(victim)); model.Remove(victim);
                    var fresh = w.Spawn(new AA(step), new AC(-step));
                    model[fresh] = new int?[] { step, null, -step, null };
                }
                Check(w.ValidateStorage() == null, w.ValidateStorage());
            }
            foreach (var (e, values) in model)
            {
                Check(w.IsAlive(e));
                Check(w.TryGet<AA>(e, out var a) == (values[0] != null) && (values[0] == null || a.V == values[0]));
                Check(w.TryGet<AB>(e, out var b) == (values[1] != null) && (values[1] == null || b.V == values[1]));
                Check(w.TryGet<AC>(e, out var c) == (values[2] != null) && (values[2] == null || c.V == values[2]));
                Check(w.TryGet<AD>(e, out var d) == (values[3] != null) && (values[3] == null || d.V == values[3]));
            }
            // 슬롯순 Query는 아키타입이 섞여도 슬롯 오름차순이다.
            var q = w.Query<AA>();
            Check(q.SequenceEqual(model.Where(p => p.Value[0] != null).Select(p => p.Key).OrderBy(e => e.Index)));
        }
    }

    // 순회 중 아키타입 이동(새 타입 추가 Set, Remove)은 다음 MoveNext에서 InvalidOperationException이다. 덮어쓰기 Set은 허용된다.
    // 버퍼에 기록하고 순회 뒤 Flush하면 이동이 모두 적용되고 값이 보존된다.
    static void MoveDuringIteration()
    {
        using var w = new World(8, uint.MaxValue, 10_000, chunkBytes: 48, firstChunkRows: 1);
        var all = new List<Entity>();
        for (int i = 0; i < 50; i++) all.Add(w.Spawn(new AA(i), new AB(i * 10)));
        void Expect(Action<Entity> change, bool chunks)
        {
            int visits = 0;
            Throws<InvalidOperationException>(() =>
            {
                if (chunks) { foreach (var c in w.Each<AA, AB>().Chunks()) if (visits++ == 0) change(c.EntityAt(0)); }
                else { foreach (var r in w.Each<AA, AB>()) if (visits++ == 0) change(r.Entity); }
            });
            Check(visits == 1);
        }
        foreach (bool chunks in new[] { false, true })
        {
            Expect(e => w.Set(e, new AC(1)), chunks);       // 지금 도는 엔티티의 이동
            Expect(e => w.Remove<AC>(all[0]), chunks);       // 위에서 옮긴 엔티티를 되돌린다(첫 방문 엔티티는 0번)
            Expect(e => w.Remove<AB>(all[^1]), chunks);      // 다른 엔티티 이동(swap-remove로 행이 옮겨짐)
            Expect(e => w.Set(all[^1], new AB(-1)), chunks); // 다시 추가
            Expect(e => w.Spawn(new AA(0), new AB(0)), chunks);
        }
        Check(w.Destroy(all[^1]));
        all.RemoveAt(all.Count - 1);
        // 덮어쓰기는 구조 변경이 아니다.
        foreach (var r in w.Each<AA, AB>()) w.Set(r.Entity, new AB(r.Item2.V + 1));
        // 버퍼 기록 → 순회 뒤 Flush.
        using var q = w.CreateCommandBuffer();
        foreach (var r in w.Each<AA, AB>())
        {
            if (r.Item1.V % 2 == 0) q.Set(r.Entity, new AC(r.Item1.V));
            if (r.Item1.V % 3 == 0) q.Remove<AB>(r.Entity);
        }
        q.Flush();
        Check(w.ValidateStorage() == null);
        foreach (var e in all)
        {
            int i = w.Get<AA>(e).V;
            Check(w.Has<AC>(e) == (i % 2 == 0) && (i % 2 != 0 || w.Get<AC>(e).V == i));
            Check(w.Has<AB>(e) == (i % 3 != 0) && (i % 3 == 0 || w.Get<AB>(e).V == i * 10 + 1));
        }
        int rows = 0; foreach (var _ in w.Each<AA>()) rows++;
        Check(rows == w.Query<AA>().Length);
    }

    // 이동은 핸들(인덱스, 세대)을 바꾸지 않는다. 이동 뒤 파괴하면 핸들은 죽고, 재사용 슬롯은 컴포넌트 없이 새 세대로 나온다. 은퇴 규칙도 같다.
    static void DeadHandleAndGeneration()
    {
        using var w = new World(2, maxGeneration: 3, maxCapacity: 2, chunkBytes: 32, firstChunkRows: 1);
        var e = w.Spawn(new AA(1));
        var keep = w.Spawn(new AA(2), new AB(2));
        w.Set(e, new AB(5)); w.Set(e, new AC(6)); Check(w.Remove<AA>(e));
        Check(w.IsAlive(e) && e.Generation == 1 && w.Get<AB>(e).V == 5 && w.Get<AC>(e).V == 6 && !w.Has<AA>(e));
        var copy = w.Query<AB>();
        Check(copy.Contains(e) && copy.Contains(keep));
        Check(w.Destroy(e) && !w.IsAlive(e) && !w.Destroy(e) && !w.Has<AB>(e) && !w.Remove<AB>(e) && !w.TryGet<AC>(e, out _));
        Throws<ArgumentException>(() => w.Get<AB>(e));
        Throws<ArgumentException>(() => w.Set(e, new AA(0)));
        var reused = w.Create();
        Check(reused.Index == e.Index && reused.Generation == 2 && !w.Has<AB>(reused) && !w.Has<AC>(reused) && !w.Has<AA>(reused));
        // 낡은 핸들로 기록한 버퍼 명령은 건너뛴다(재사용 엔티티를 건드리지 않음).
        using var q = w.CreateCommandBuffer();
        q.Set(e, new AA(9)); q.Remove<AB>(e); q.Destroy(e);
        Check(q.Flush() == new FlushReport(0, 3) && !w.Has<AA>(reused));
        w.Set(reused, new AA(3));
        Check(w.Destroy(reused));
        var third = w.Spawn(new AB(7));
        Check(third.Index == e.Index && third.Generation == 3 && w.Get<AB>(third).V == 7 && !w.Has<AA>(third));
        Check(w.Destroy(third));
        // maxGeneration(3)에 도달한 슬롯은 은퇴한다. 남은 슬롯이 없으면 Spawn도 Create처럼 InvalidOperationException이고 상태는 그대로다.
        Throws<InvalidOperationException>(() => w.Spawn(new AA(0)));
        Check(w.Count == 1 && w.IsAlive(keep) && w.Get<AB>(keep).V == 2 && w.ValidateStorage() == null);
    }

    // 구간(Chunks)은 아키타입 청크 하나다. 같은 집합의 엔티티는 슬롯 공간에서 섞여 있어도 긴 구간으로 모인다(2단계 파편화 약점의 해소).
    static void ChunksAreRuns()
    {
        using var w = new World(10_000);
        var rng = new Random(3);
        var all = new List<Entity>();
        for (int i = 0; i < 10_000; i++) all.Add(w.Spawn(new AA(i), new AB(i), new AC(i)));
        foreach (var e in all) if (rng.Next(2) == 0) w.Remove<AC>(e);   // 2단계 frag50과 같은 모양
        var lengths = new List<int>();
        int seen = 0;
        foreach (var c in w.Each<AA, AB, AC>().Chunks())
        {
            lengths.Add(c.Length);
            for (int i = 0; i < c.Length; i++) { Check(c.Item1[i].V == c.EntityAt(i).Index && c.Item3[i].V == c.Item1[i].V); seen++; }
        }
        Check(seen == w.Query<AA, AB, AC>().Length);
        // 행 크기 20B(4+4+4+핸들 8) → 16KiB 청크는 819행. 첫 청크 8행부터 두 배씩이라 8, 16, 32, 64, 128, 256, 512, 819...
        Check(lengths.Take(7).SequenceEqual(new[] { 8, 16, 32, 64, 128, 256, 512 }) && lengths.Skip(7).Take(lengths.Count - 8).All(l => l == 819));
        Check((double)seen / lengths.Count > 400, $"average chunk {(double)seen / lengths.Count}");
        // 제외 조건은 아키타입 단위다: AC가 없는 쪽만 돈다.
        int without = 0; foreach (var c in w.EachWithout<AA, AB, AC>().Chunks()) without += c.Length;
        Check(without == 10_000 - seen);
    }

    // 좁힌 ref 계약: Create·Spawn·용량 성장·덮어쓰기 Set은 ref를 끊지 않는다. 그 밖의 구조 변경 뒤에는 다시 Get하면 값이 보존돼 있다.
    static void RefContract()
    {
        using var w = new World(2, uint.MaxValue, 10_000, chunkBytes: 64, firstChunkRows: 1);
        var a = w.Spawn(new AA(1), new AB(1));
        var b = w.Spawn(new AA(2), new AB(2));
        ref var ra = ref w.Get<AA>(a);
        for (int i = 0; i < 100; i++) { w.Create(); w.Spawn(new AA(100 + i), new AB(0)); }   // 성장 + 같은 아키타입 추가
        w.Set(a, new AB(11));   // 덮어쓰기
        ra = new AA(42);
        Check(w.Get<AA>(a).V == 42 && w.Capacity >= 200);
        // 같은 아키타입의 다른 엔티티가 빠지면 마지막 행이 옮겨 온다. 옮겨진 엔티티도 다시 Get하면 값이 그대로다.
        var last = w.Query<AA, AB>().Last();
        int lastValue = w.Get<AA>(last).V;
        Check(w.Destroy(b));
        Check(w.Get<AA>(last).V == lastValue && w.Get<AA>(a).V == 42);
        Check(w.Remove<AB>(a) && w.Get<AA>(a).V == 42 && w.Get<AA>(last).V == lastValue);
        w.Set(a, new AC(3));
        Check(w.Get<AA>(a).V == 42 && w.Get<AC>(a).V == 3 && w.ValidateStorage() == null);
    }

    // 이동·swap-remove 뒤 옛 행에 참조 값이 남지 않는다(GC가 회수할 수 있다).
    static void ReferencesReleased()
    {
        using var w = new World(4, uint.MaxValue, 10_000, chunkBytes: 64, firstChunkRows: 1);
        var others = new List<Entity>();
        for (int i = 0; i < 10; i++) others.Add(w.Spawn(new ARef { V = i }));
        var e = w.Create();
        var moved = PlantRef(w, e);
        w.Set(e, new AA(1));      // ARef 아키타입 → ARef+AA 아키타입으로 이동(옛 행은 swap-remove)
        w.Set(e, new AB(1));
        Check(w.Remove<ARef>(e) && Collected(moved));
        var swapped = PlantRef(w, others[3]);
        Check(w.Destroy(others[0]));   // 마지막 행이 0번 자리로 온다
        Check(w.Destroy(others[3]) && Collected(swapped));
        foreach (var o in others.Where(x => w.IsAlive(x))) Check(w.Get<ARef>(o).Payload == null);
    }

    // 선언형 생성: Create 뒤 Set을 차례로 한 것과 같다(중복 타입은 뒤 값). 1~8개 모두.
    static void SpawnDeclarative()
    {
        using var w = new World(2);
        var s1 = w.Spawn(new AA(1));
        var s2 = w.Spawn(new AA(1), new AB(2));
        var s3 = w.Spawn(new AA(1), new AB(2), new AC(3));
        var s4 = w.Spawn(new AA(1), new AB(2), new AC(3), new AD(4));
        var s5 = w.Spawn(new AA(1), new AB(2), new AC(3), new AD(4), new AE(5));
        var s6 = w.Spawn(new AA(1), new AB(2), new AC(3), new AD(4), new AE(5), new AF(6));
        var s7 = w.Spawn(new AA(1), new AB(2), new AC(3), new AD(4), new AE(5), new AF(6), new AG(7));
        var s8 = w.Spawn(new AA(1), new AB(2), new AC(3), new AD(4), new AE(5), new AF(6), new AG(7), new AH(8));
        var spawned = new[] { s1, s2, s3, s4, s5, s6, s7, s8 };
        for (int n = 1; n <= 8; n++)
        {
            var e = spawned[n - 1];
            Check(w.IsAlive(e) && e.Generation == 1);
            Check(w.Has<AA>(e) == (n >= 1) && w.Has<AB>(e) == (n >= 2) && w.Has<AC>(e) == (n >= 3) && w.Has<AD>(e) == (n >= 4));
            Check(w.Has<AE>(e) == (n >= 5) && w.Has<AF>(e) == (n >= 6) && w.Has<AG>(e) == (n >= 7) && w.Has<AH>(e) == (n >= 8));
            if (n >= 8) Check(w.Get<AH>(e).V == 8 && w.Get<AA>(e).V == 1 && w.Get<AE>(e).V == 5);
        }
        Check(w.Capacity == 8 && w.Count == 8);
        // 타입 인자 순서가 달라도 같은 아키타입이다(같은 구간에 모인다).
        var swappedOrder = w.Spawn(new AB(20), new AA(10));
        int chunks = 0, rows = 0;
        foreach (var c in w.EachWithout<AA, AB, AC>().Chunks()) { chunks++; rows += c.Length; }
        Check(chunks == 1 && rows == 2 && w.Get<AA>(swappedOrder).V == 10);
        // 중복 타입은 뒤 값이 이기고 열은 하나다.
        var dup = w.Spawn(new AA(1), new AA(2), new AB(3), new AA(4));
        Check(w.Get<AA>(dup).V == 4 && w.Get<AB>(dup).V == 3);
        // 태그(데이터 없는 struct)도 일반 컴포넌트처럼 아키타입에 들어가 제외 조건으로 거를 수 있다.
        var tagged = w.Spawn(new AA(5), new ATag());
        Check(w.Has<ATag>(tagged) && w.QueryWithout<AA, ATag>().Length == w.Query<AA>().Length - 1);
        int taggedRows = 0; foreach (var r in w.Each<AA, ATag>()) { taggedRows++; Check(r.Entity == tagged); }
        Check(taggedRows == 1);
        // Spawn은 구조 변경이다(순회 중이면 다음 MoveNext에서 예외).
        Throws<InvalidOperationException>(() => { foreach (var r in w.Each<AA>()) w.Spawn(new AA(0)); });
        // 용량이 다 찼으면 Create와 같이 InvalidOperationException, 상태는 그대로다.
        using var full = new World(1, maxCapacity: 1);
        full.Spawn(new AA(1));
        Throws<InvalidOperationException>(() => full.Spawn(new AA(2), new AB(2)));
        Check(full.Count == 1 && full.Query<AB>().Length == 0 && full.ValidateStorage() == null);
        // Spawn 결과는 Create+Set과 관측상 같다.
        var made = w.Create(); w.Set(made, new AA(7)); w.Set(made, new AC(8));
        var direct = w.Spawn(new AA(7), new AC(8));
        Check(w.Query<AA, AC>().Contains(made) && w.Query<AA, AC>().Contains(direct) && w.Get<AC>(made) == w.Get<AC>(direct));
        w.Dispose();
        Throws<ObjectDisposedException>(() => w.Spawn(new AA(1)));
        Throws<ObjectDisposedException>(() => w.Spawn(new AA(1), new AB(1), new AC(1), new AD(1), new AE(1), new AF(1), new AG(1), new AH(1)));
    }

    // CommandBuffer.Spawn은 Flush 때 World.Spawn을 FIFO 위치에서 부른다. 파괴·생성 반복(churn)은 워밍업 뒤 할당이 없다.
    static void SpawnBufferedAndZeroAlloc()
    {
        using var w = new World(4, maxCapacity: 6);
        using var q = w.CreateCommandBuffer();
        var p1 = q.Spawn(new AA(1), new AB(2));
        q.Set(p1, new AC(3));
        q.Remove<AB>(p1);
        var p8 = q.Spawn(new AA(1), new AB(2), new AC(3), new AD(4), new AE(5), new AF(6), new AG(7), new AH(8));
        q.Destroy(p8);
        Check(q.Count == 5 && w.Count == 0);
        Check(q.Flush() == new FlushReport(5, 0));
        var e1 = q.Resolve(p1)!.Value; var e8 = q.Resolve(p8)!.Value;
        Check(w.Get<AA>(e1).V == 1 && w.Get<AC>(e1).V == 3 && !w.Has<AB>(e1) && !w.IsAlive(e8));
        Throws<ArgumentException>(() => q.Set(p1, new AA(0)));
        for (int i = 0; i < 6; i++) q.Spawn(new AA(i));   // 남은 슬롯은 5개
        Throws<InvalidOperationException>(() => q.Flush());   // 6번째에서 용량 소진
        Check(q.Count == 0 && w.Count == 6);
        // churn: 파괴 + Spawn 반복은 슬롯·청크를 다시 써서 할당하지 않는다.
        using var c = new World(1000);
        var live = new Entity[500];
        for (int i = 0; i < live.Length; i++) live[i] = c.Spawn(new AA(i), new AB(i), new AC(i));
        void Churn() { for (int i = 0; i < live.Length; i += 3) { c.Destroy(live[i]); live[i] = c.Spawn(new AA(i), new AB(i), new AC(i)); } }
        for (int i = 0; i < 20; i++) Churn();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) Churn();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(allocated == 0, $"churn allocated {allocated}");
        // 추가·제거 반복(아키타입 왕복)도 워밍업 뒤 할당이 없다.
        void AddRemove() { for (int i = 0; i < live.Length; i += 5) { c.Set(live[i], new AD(i)); c.Remove<AD>(live[i]); } }
        for (int i = 0; i < 20; i++) AddRemove();
        before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++) AddRemove();
        allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(allocated == 0, $"add/remove allocated {allocated}");
        Check(c.ValidateStorage() == null);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static WeakReference PlantRef(World w, Entity e) { var payload = new object(); w.Set(e, new ARef { Payload = payload }); return new WeakReference(payload); }
    static bool Collected(WeakReference weak) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); return !weak.IsAlive; }

    static void Check(bool condition, string? what = null, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        if (!condition) throw new Exception($"Assertion failed (ArchetypeTests.cs:{line}){(what == null ? "" : ": " + what)}");
    }
    static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}");
    }
}
