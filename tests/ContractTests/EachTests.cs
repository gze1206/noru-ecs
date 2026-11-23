using Noru.Ecs;

readonly record struct EA(int V);
readonly record struct EB(int V);
readonly record struct EC(int V);
readonly record struct ED(int V);
readonly record struct EX(int V);
struct EMut { public int V; public string? Name; }

/// <summary>직접 순회(Each/EachWithout의 엔티티 열거자와 Chunks 구간)와 정적 제네릭 저장소 인덱스의 계약 테스트.</summary>
static class EachTests
{
    public static (string, Action)[] All() => new (string, Action)[]
    {
        ("each-basic-and-ref", Basic),
        ("each-same-set-as-query", SameSetAsQuery),
        ("each-structural-change-throws", StructuralChangeThrows),
        ("each-dead-handle-and-world-isolation", DeadHandleAndWorldIsolation),
        ("each-page-boundaries", PageBoundaries),
        ("each-zero-alloc", ZeroAlloc),
        ("component-index-many-types-and-threads", ManyTypesAndThreads),
    };

    static void Basic()
    {
        using var w = new World(4);
        var a = w.Create(); var b = w.Create(); var c = w.Create();
        w.Set(a, new EA(1)); w.Set(b, new EA(2)); w.Set(c, new EA(3));
        w.Set(b, new EB(20)); w.Set(c, new EB(30));
        // ref로 고친 값이 저장소에 바로 남는다(복사 없음).
        foreach (var row in w.Each<EA, EB>()) row.Item1 = new EA(row.Item1.V + row.Item2.V);
        Check(w.Get<EA>(a).V == 1 && w.Get<EA>(b).V == 22 && w.Get<EA>(c).V == 33);
        // Entity는 현재 핸들과 같다.
        var seen = new List<Entity>();
        foreach (var row in w.Each<EA>()) seen.Add(row.Entity);
        Check(SameSet(seen, w.Query<EA>()));
        // 같은 타입을 반복하면 같은 슬롯 ref이고 결과는 단일 타입과 같다.
        foreach (var row in w.Each<EA, EA>()) { row.Item1 = new EA(row.Item1.V + 1); Check(row.Item2.V == row.Item1.V); }
        Check(w.Get<EA>(a).V == 2);
        // 한 번도 저장하지 않은 타입을 포함하면 비어 있고, 제외하면 아무것도 거르지 않는다.
        Check(Count(w.Each<EA, ED>()) == 0);
        Check(Count(w.EachWithout<EA, ED>()) == 3 && Count(w.EachWithout<EA, EB, ED>()) == 2);
        // 제외가 포함과 같으면 항상 비어 있다.
        Check(Count(w.EachWithout<EA, EA>()) == 0 && Count(w.EachWithout<EA, EB, EB>()) == 0 && Count(w.EachWithout<EA, EB, EA>()) == 0);
        var without = new List<Entity>();
        foreach (var row in w.EachWithout<EA, EB>()) without.Add(row.Entity);
        Check(SameSet(without, new[] { a }));
        // 구간: 모든 Span 길이가 같고 i번째가 EntityAt(i)의 슬롯이다. Span 쓰기가 저장소에 반영된다.
        int chunkEntities = 0;
        foreach (var chunk in w.Each<EA, EB>().Chunks())
        {
            Check(chunk.Length > 0 && chunk.Item1.Length == chunk.Length && chunk.Item2.Length == chunk.Length);
            for (int i = 0; i < chunk.Length; i++)
            {
                var e = chunk.EntityAt(i);
                Check(w.Get<EA>(e) == chunk.Item1[i] && w.Get<EB>(e) == chunk.Item2[i]);
                chunk.Item2[i] = new EB(chunk.Item2[i].V + 1);
                chunkEntities++;
            }
        }
        Check(chunkEntities == 2 && w.Get<EB>(b).V == 21 && w.Get<EB>(c).V == 31);
        Throws<ArgumentOutOfRangeException>(() => { foreach (var ch in w.Each<EA, EB>().Chunks()) ch.EntityAt(-1); });
        Throws<ArgumentOutOfRangeException>(() => { foreach (var ch in w.Each<EA, EB>().Chunks()) ch.EntityAt(ch.Length); });
        // 같은 타입 반복이면 두 Span이 같은 메모리다.
        foreach (var chunk in w.Each<EA, EA>().Chunks()) Check(chunk.Item1 == chunk.Item2);
        // 기본값 query와 빈 월드는 아무것도 돌지 않는다.
        Check(Count(default(EachQuery<EA>)) == 0);
        { int k = 0; foreach (var _ in default(EachQuery<EA>).Chunks()) k++; Check(k == 0); }
        using var empty = new World(1);
        Check(Count(empty.Each<EA>()) == 0);
        // Current는 MoveNext가 true일 때만 쓴다. 다 돈 뒤 MoveNext는 계속 false다.
        var en = w.Each<EA>().GetEnumerator();
        while (en.MoveNext()) { }
        Check(!en.MoveNext());
        // query 값은 저장해 두고 다시 써도 된다(해석은 열거 시작 때 한다).
        var cached = w.Each<EA>();
        var d = w.Create(); w.Set(d, new EA(4));
        Check(Count(cached) == 4);
        w.Dispose();
        Throws<ObjectDisposedException>(() => w.Each<EA>());
        Throws<ObjectDisposedException>(() => w.EachWithout<EA, EB>());
        Throws<ObjectDisposedException>(() => cached.GetEnumerator());
        Throws<ObjectDisposedException>(() => cached.Chunks());
    }

    // 무작위 월드에서 Each(열거자·구간)와 Query가 같은 엔티티 집합과 값을 내는지 대조한다. 퍼즈의 각 query 단계도 같은 대조를 한다.
    static void SameSetAsQuery()
    {
        var rng = new Random(1234);
        for (int round = 0; round < 300; round++)
        {
            using var w = new World(rng.Next(1, 600), maxCapacity: 4000);
            var live = new List<Entity>();
            int ops = rng.Next(0, 1500);
            for (int i = 0; i < ops; i++)
            {
                int op = rng.Next(10);
                if (op < 4 || live.Count == 0) { live.Add(w.Create()); continue; }
                var e = live[rng.Next(live.Count)];
                switch (op)
                {
                    case 4: w.Destroy(e); live.Remove(e); break;
                    case 5: w.Set(e, new EA(rng.Next(100))); break;
                    case 6: w.Set(e, new EB(rng.Next(100))); break;
                    case 7: w.Set(e, new EC(rng.Next(100))); break;
                    case 8: w.Set(e, new ED(rng.Next(100))); break;
                    default:
                        switch (rng.Next(4)) { case 0: w.Remove<EA>(e); break; case 1: w.Remove<EB>(e); break; case 2: w.Remove<EC>(e); break; default: w.Remove<ED>(e); break; }
                        break;
                }
            }
            Same(w.Query<EA>(), Rows1(w.Each<EA>()), Chunks1(w.Each<EA>()));
            Same(w.Query<EA, EB>(), Rows2(w.Each<EA, EB>()), Chunks2(w.Each<EA, EB>()));
            Same(w.Query<EA, EB, EC>(), Rows3(w.Each<EA, EB, EC>()), Chunks3(w.Each<EA, EB, EC>()));
            Same(w.Query<EA, EB, EC, ED>(), Rows4(w.Each<EA, EB, EC, ED>()), Chunks4(w.Each<EA, EB, EC, ED>()));
            Same(w.QueryWithout<EA, EB>(), Rows1(w.EachWithout<EA, EB>()), Chunks1(w.EachWithout<EA, EB>()));
            Same(w.QueryWithout<EA, EB, EC>(), Rows2(w.EachWithout<EA, EB, EC>()), Chunks2(w.EachWithout<EA, EB, EC>()));
            Same(w.Query<EB, ED>(), Rows2(w.Each<EB, ED>()), Chunks2(w.Each<EB, ED>()));
            // 값도 TryGet과 같다.
            foreach (var row in w.Each<EA, EB, EC, ED>())
            {
                var e = row.Entity;
                Check(w.Get<EA>(e) == row.Item1 && w.Get<EB>(e) == row.Item2 && w.Get<EC>(e) == row.Item3 && w.Get<ED>(e) == row.Item4);
            }
        }
    }

    static void StructuralChangeThrows()
    {
        using var w = new World(8);
        var es = new List<Entity>();
        for (int i = 0; i < 5; i++) { var e = w.Create(); w.Set(e, new EA(i)); es.Add(e); }
        w.Set(es[0], new EB(0));
        var outside = w.Create();

        // 구조 변경: 다음 MoveNext가 InvalidOperationException. 변경 자체는 적용돼 있다.
        ExpectChange(() => w.Create());
        ExpectChange(() => w.Destroy(outside));
        ExpectChange(() => w.Set(es[1], new EB(1)));      // 새 컴포넌트 추가
        ExpectChange(() => w.Set(es[2], new EC(1)));      // 순회 대상이 아닌 타입이어도 구조 변경이다
        ExpectChange(() => w.Remove<EB>(es[0]));
        using (var q = w.CreateCommandBuffer())
        {
            // 버퍼 기록은 괜찮고, 그 Flush가 구조 변경이다.
            ExpectChange(() => { q.Destroy(es[4]); q.Flush(); });
        }
        Check(!w.IsAlive(es[4]));

        // 구조 변경이 아닌 것: 값 덮어쓰기, ref 쓰기, 실패한 Remove/Destroy, 버퍼 기록, 이벤트·리소스.
        using (var q = w.CreateCommandBuffer())
        {
            int n = 0;
            foreach (var row in w.Each<EA>())
            {
                row.Item1 = new EA(row.Item1.V + 100);
                w.Set(row.Entity, new EA(row.Item1.V));
                Check(!w.Remove<ED>(row.Entity) && !w.Destroy(default));
                q.Set(row.Entity, new ED(7));
                q.Destroy(row.Entity);
                w.SendEvent(new EA(1)); w.SetResource(n);
                n++;
            }
            Check(n == w.Query<EA>().Length && q.Count == 2 * n);
            // 순회가 끝난 뒤 Flush하면 정상이다(권장 방식).
            Check(q.Flush().Applied == 2 * n && w.Query<EA>().Length == 0);
        }

        // 순회를 중간에 끝낸 뒤의 구조 변경은 상관없고, 새 순회는 새 상태를 본다.
        var f = w.Create(); w.Set(f, new EA(1)); var g = w.Create(); w.Set(g, new EA(2));
        foreach (var row in w.Each<EA>()) break;
        w.Destroy(g);
        Check(Count(w.Each<EA>()) == 1);

        // 구간 열거: 구간 안에서 한 구조 변경은 다음 MoveNext에서 잡힌다.
        var h = w.Create(); w.Set(h, new EA(3));
        int chunkVisits = 0;
        Throws<InvalidOperationException>(() => { foreach (var chunk in w.Each<EA>().Chunks()) { chunkVisits++; w.Destroy(chunk.EntityAt(0)); } });
        Check(chunkVisits == 1);
        // 구간 안의 값 쓰기와 버퍼 기록은 구조 변경이 아니다.
        using (var q = w.CreateCommandBuffer())
        {
            foreach (var chunk in w.Each<EA>().Chunks())
                for (int i = 0; i < chunk.Length; i++) { chunk.Item1[i] = new EA(-1); q.Destroy(chunk.EntityAt(i)); }
            q.Flush();
            Check(w.Query<EA>().Length == 0);
        }

        // 폐기: ObjectDisposedException.
        var dw = new World(4);
        var x = dw.Create(); dw.Set(x, new EA(1)); var y = dw.Create(); dw.Set(y, new EA(2));
        Throws<ObjectDisposedException>(() => { foreach (var row in dw.Each<EA>()) dw.Dispose(); });
        var dw2 = new World(4);
        dw2.Set(dw2.Create(), new EA(1));
        Throws<ObjectDisposedException>(() => { foreach (var chunk in dw2.Each<EA>().Chunks()) dw2.Dispose(); });

        void ExpectChange(Action change)
        {
            int visits = 0;
            Throws<InvalidOperationException>(() =>
            {
                foreach (var row in w.Each<EA>())
                {
                    if (visits++ == 0) change();
                }
            });
            Check(visits == 1);
        }
    }

    static void DeadHandleAndWorldIsolation()
    {
        using var a = new World(4);
        using var b = new World(4);
        var ea = a.Create(); a.Set(ea, new EA(1));
        var eb = b.Create(); b.Set(eb, new EA(2)); b.Set(eb, new EB(3));
        var eb2 = b.Create(); b.Set(eb2, new EA(4));
        // 같은 컴포넌트 번호를 공유해도 각 월드는 자기 저장소만 돈다.
        var fromA = new List<Entity>(); foreach (var r in a.Each<EA>()) fromA.Add(r.Entity);
        var fromB = new List<Entity>(); foreach (var r in b.Each<EA>()) fromB.Add(r.Entity);
        Check(SameSet(fromA, new[] { ea }) && SameSet(fromB, new[] { eb, eb2 }));   // 순서는 계약이 아니다
        Check(fromA.All(e => e.WorldId == ea.WorldId) && fromB.All(e => e.WorldId == eb.WorldId) && ea.WorldId != eb.WorldId);
        Check(Count(a.Each<EA, EB>()) == 0 && Count(b.Each<EA, EB>()) == 1);
        // 순회가 낸 핸들도 다른 월드에서는 거부된다.
        Check(!a.IsAlive(fromB[0]) && !a.Has<EA>(fromB[0]));
        Throws<ArgumentException>(() => a.Get<EA>(fromB[0]));
        // 파괴된 엔티티는 나오지 않고, 그 핸들은 죽은 핸들로 거부된다. 재사용 슬롯은 새 세대로 나온다.
        var old = fromB[0];
        Check(b.Destroy(old));
        var reused = b.Create(); b.Set(reused, new EA(9));
        var after = new List<Entity>(); foreach (var r in b.Each<EA>()) after.Add(r.Entity);
        Check(!after.Contains(old) && after.Contains(reused) && reused.Index == old.Index && reused.Generation == old.Generation + 1);
        Check(!b.IsAlive(old) && !b.TryGet<EA>(old, out _));
        Throws<ArgumentException>(() => b.Get<EA>(old));
        Throws<ArgumentException>(() => b.Set(old, new EA(0)));
        // 구간이 낸 핸들도 같은 규칙이다.
        Check(SameSet(Chunks1(b.Each<EA>()), after));
    }

    // 예전 값 페이지(256슬롯) 경계였던 슬롯, 용량 성장, 컴포넌트 집합이 섞인 월드를 TryGet과 대조한다(이름은 2단계 그대로 둔다).
    // 아키타입 저장에서는 구간이 아키타입 청크 하나이므로 같은 컴포넌트 집합끼리만 한 구간에 모인다.
    static void PageBoundaries()
    {
        using var w = new World(300, maxCapacity: 5000);
        var all = new List<Entity>();
        for (int i = 0; i < 1100; i++) all.Add(w.Create());   // 300 → 600 → 1200으로 성장
        Check(w.Capacity == 1200);
        for (int i = 0; i < all.Count; i++)
        {
            if (i % 3 != 1) w.Set(all[i], new EMut { V = i, Name = "n" + i });
            if (i < 256 || i >= 768) w.Set(all[i], new EB(i));     // 페이지 1·2(슬롯 256~767)에는 EB 페이지가 없다
            if (i == 255 || i == 256 || i == 1023 || i == 1024 || i == 1099) w.Set(all[i], new EC(i));
        }
        var expected = w.Query<EMut, EB>();
        var got = new List<Entity>();
        foreach (var r in w.Each<EMut, EB>())
        {
            got.Add(r.Entity);
            Check(r.Item1.V == r.Entity.Index && r.Item2.V == r.Entity.Index && r.Item1.Name == "n" + r.Entity.Index);
            r.Item1.V = -r.Item1.V;
        }
        Check(SameSet(got, expected));
        foreach (var e in expected) Check(w.Get<EMut>(e).V == -e.Index);
        var ec = new List<int>(); foreach (var r in w.Each<EC>()) ec.Add(r.Item1.V);
        Check(ec.OrderBy(v => v).SequenceEqual(new[] { 255, 256, 1023, 1024, 1099 }));
        // 구간은 아키타입 청크다: EC 엔티티는 {EMut,EB,EC}(255, 1023), {EC}(256), {EB,EC}(1024, 1099) 세 아키타입이라 구간 셋(2, 1, 2)이다. 구간 값도 Get과 같다.
        var lens = new List<int>(); var slots = new List<int>();
        foreach (var chunk in w.Each<EC>().Chunks())
        {
            lens.Add(chunk.Length);
            for (int i = 0; i < chunk.Length; i++) { slots.Add(chunk.EntityAt(i).Index); Check(chunk.Item1[i].V == chunk.EntityAt(i).Index); }
        }
        Check(slots.OrderBy(v => v).SequenceEqual(new[] { 255, 256, 1023, 1024, 1099 }) && lens.Count == 3 && lens.OrderBy(l => l).SequenceEqual(new[] { 1, 2, 2 }));
        int pairs = 0;
        foreach (var chunk in w.Each<EMut, EB>().Chunks())
        {
            // 한 구간의 엔티티는 모두 같은 컴포넌트 집합이다.
            for (int i = 1; i < chunk.Length; i++) Check(w.Has<EC>(chunk.EntityAt(i)) == w.Has<EC>(chunk.EntityAt(0)));
            for (int i = 0; i < chunk.Length; i++) { Check(chunk.Item1[i].V == -chunk.EntityAt(i).Index && chunk.Item2[i].V == chunk.EntityAt(i).Index); pairs++; }
        }
        Check(pairs == expected.Length);
        // 성장 전 ref와 성장 뒤 순회가 같은 슬롯을 본다.
        ref var first = ref w.Get<EMut>(all[0]);
        for (int i = 0; i < 200; i++) w.Create();
        Check(w.Capacity == 2400);
        first.V = 12345;
        foreach (var r in w.Each<EMut>()) { if (r.Entity == all[0]) Check(r.Item1.V == 12345); break; }
    }

    static void ZeroAlloc()
    {
        using var w = new World(2000);
        for (int i = 0; i < 1500; i++)
        {
            var e = w.Create();
            w.Set(e, new EA(i)); if (i % 2 == 0) w.Set(e, new EB(i)); w.Set(e, new EC(i)); if (i % 5 != 0) w.Set(e, new ED(i));
        }
        long sum = 0;
        void Pass()
        {
            foreach (var r in w.Each<EA>()) sum += r.Item1.V;
            foreach (var r in w.Each<EA, EB>()) sum += r.Item2.V;
            foreach (var r in w.Each<EA, EB, EC>()) sum += r.Item3.V;
            foreach (var r in w.Each<EA, EB, EC, ED>()) { sum += r.Item4.V; sum += r.Entity.Index; }
            foreach (var r in w.EachWithout<EA, EB>()) sum += r.Item1.V;
            foreach (var r in w.EachWithout<EA, EC, ED>()) sum += r.Item2.V;
            foreach (var c in w.Each<EA>().Chunks()) foreach (var x in c.Item1) sum += x.V;
            foreach (var c in w.Each<EA, EB>().Chunks()) for (int i = 0; i < c.Length; i++) sum += c.Item2[i].V;
            foreach (var c in w.Each<EA, EB, EC>().Chunks()) for (int i = 0; i < c.Length; i++) sum += c.Item3[i].V;
            foreach (var c in w.Each<EA, EB, EC, ED>().Chunks()) for (int i = 0; i < c.Length; i++) sum += c.Item4[i].V + c.EntityAt(i).Index;
            foreach (var c in w.EachWithout<EA, EB>().Chunks()) sum += c.Length;
            foreach (var c in w.EachWithout<EA, EC, ED>().Chunks()) sum += c.Item2[0].V;
            // 기존 Get/Set/Has/TryGet/Remove 경로(정적 번호 인덱스)도 할당하지 않는다.
            foreach (var r in w.Each<EA, EC>())
            {
                var e = r.Entity;
                sum += w.Get<EA>(e).V + (w.Has<EB>(e) ? 1 : 0) + (w.TryGet<ED>(e, out var d) ? d.V : 0);
                w.Set(e, new EC(r.Item2.V + 1));
            }
        }
        for (int i = 0; i < 50; i++) Pass();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 200; i++) Pass();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(allocated == 0, $"allocated {allocated} bytes");
        Check(sum != 0);
    }

    // 컴포넌트 번호 배열의 초기 크기(8)보다 많은 타입, 그리고 여러 스레드가 동시에 처음 쓰는 타입의 번호가 겹치지 않는지 확인한다.
    // 번호가 겹치면 저장소 캐스트가 실패하거나 다른 타입의 값이 보인다. 월드 자체는 스레드마다 따로 쓴다(World는 스레드 안전하지 않다).
    static void ManyTypesAndThreads()
    {
        var errors = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var start = new ManualResetEventSlim(false);
        var threads = new List<Thread>();
        for (int t = 0; t < 8; t++)
        {
            int seed = t;
            var th = new Thread(() =>
            {
                try
                {
                    start.Wait();
                    using var w = new World(4);
                    var e = w.Create();
                    var order = Enumerable.Range(0, Many.Count).OrderBy(_ => new Random(seed).Next()).ToArray();
                    var rng = new Random(seed);
                    foreach (int i in order.OrderBy(_ => rng.Next())) Many.Set(w, e, i);
                    for (int i = 0; i < Many.Count; i++)
                        if (!Many.Check(w, e, i)) errors.Enqueue($"thread {seed} type {i}");
                }
                catch (Exception ex) { errors.Enqueue(ex.GetType().Name + ": " + ex.Message); }
            });
            th.Start();
            threads.Add(th);
        }
        start.Set();
        foreach (var th in threads) th.Join();
        Check(errors.IsEmpty, string.Join("; ", errors.Take(3)));
    }

    static class Many
    {
        public const int Count = 20;
        public static void Set(World w, Entity e, int i)
        {
            switch (i)
            {
                case 0: w.Set(e, new M0(0)); break; case 1: w.Set(e, new M1(1)); break; case 2: w.Set(e, new M2(2)); break;
                case 3: w.Set(e, new M3(3)); break; case 4: w.Set(e, new M4(4)); break; case 5: w.Set(e, new M5(5)); break;
                case 6: w.Set(e, new M6(6)); break; case 7: w.Set(e, new M7(7)); break; case 8: w.Set(e, new M8(8)); break;
                case 9: w.Set(e, new M9(9)); break; case 10: w.Set(e, new M10(10)); break; case 11: w.Set(e, new M11(11)); break;
                case 12: w.Set(e, new M12(12)); break; case 13: w.Set(e, new M13(13)); break; case 14: w.Set(e, new M14(14)); break;
                case 15: w.Set(e, new M15(15)); break; case 16: w.Set(e, new M16(16)); break; case 17: w.Set(e, new M17(17)); break;
                case 18: w.Set(e, new M18(18)); break; default: w.Set(e, new M19(19)); break;
            }
        }
        public static bool Check(World w, Entity e, int i) => i switch
        {
            0 => w.Get<M0>(e).V == 0, 1 => w.Get<M1>(e).V == 1, 2 => w.Get<M2>(e).V == 2, 3 => w.Get<M3>(e).V == 3,
            4 => w.Get<M4>(e).V == 4, 5 => w.Get<M5>(e).V == 5, 6 => w.Get<M6>(e).V == 6, 7 => w.Get<M7>(e).V == 7,
            8 => w.Get<M8>(e).V == 8, 9 => w.Get<M9>(e).V == 9, 10 => w.Get<M10>(e).V == 10, 11 => w.Get<M11>(e).V == 11,
            12 => w.Get<M12>(e).V == 12, 13 => w.Get<M13>(e).V == 13, 14 => w.Get<M14>(e).V == 14, 15 => w.Get<M15>(e).V == 15,
            16 => w.Get<M16>(e).V == 16, 17 => w.Get<M17>(e).V == 17, 18 => w.Get<M18>(e).V == 18, _ => w.Get<M19>(e).V == 19,
        };
    }
    readonly record struct M0(int V); readonly record struct M1(int V); readonly record struct M2(int V); readonly record struct M3(int V);
    readonly record struct M4(int V); readonly record struct M5(int V); readonly record struct M6(int V); readonly record struct M7(int V);
    readonly record struct M8(int V); readonly record struct M9(int V); readonly record struct M10(int V); readonly record struct M11(int V);
    readonly record struct M12(int V); readonly record struct M13(int V); readonly record struct M14(int V); readonly record struct M15(int V);
    readonly record struct M16(int V); readonly record struct M17(int V); readonly record struct M18(int V); readonly record struct M19(int V);

    // ---- 도우미

    static int Count<T>(EachQuery<T> q) where T : struct { int n = 0; foreach (var _ in q) n++; return n; }
    static int Count<T1, T2>(EachQuery<T1, T2> q) where T1 : struct where T2 : struct { int n = 0; foreach (var _ in q) n++; return n; }

    static List<Entity> Rows1<T>(EachQuery<T> q) where T : struct { var l = new List<Entity>(); foreach (var r in q) l.Add(r.Entity); return l; }
    static List<Entity> Rows2<T1, T2>(EachQuery<T1, T2> q) where T1 : struct where T2 : struct { var l = new List<Entity>(); foreach (var r in q) l.Add(r.Entity); return l; }
    static List<Entity> Rows3<T1, T2, T3>(EachQuery<T1, T2, T3> q) where T1 : struct where T2 : struct where T3 : struct { var l = new List<Entity>(); foreach (var r in q) l.Add(r.Entity); return l; }
    static List<Entity> Rows4<T1, T2, T3, T4>(EachQuery<T1, T2, T3, T4> q) where T1 : struct where T2 : struct where T3 : struct where T4 : struct { var l = new List<Entity>(); foreach (var r in q) l.Add(r.Entity); return l; }
    static List<Entity> Chunks1<T>(EachQuery<T> q) where T : struct { var l = new List<Entity>(); foreach (var c in q.Chunks()) for (int i = 0; i < c.Length; i++) l.Add(c.EntityAt(i)); return l; }
    static List<Entity> Chunks2<T1, T2>(EachQuery<T1, T2> q) where T1 : struct where T2 : struct { var l = new List<Entity>(); foreach (var c in q.Chunks()) for (int i = 0; i < c.Length; i++) l.Add(c.EntityAt(i)); return l; }
    static List<Entity> Chunks3<T1, T2, T3>(EachQuery<T1, T2, T3> q) where T1 : struct where T2 : struct where T3 : struct { var l = new List<Entity>(); foreach (var c in q.Chunks()) for (int i = 0; i < c.Length; i++) l.Add(c.EntityAt(i)); return l; }
    static List<Entity> Chunks4<T1, T2, T3, T4>(EachQuery<T1, T2, T3, T4> q) where T1 : struct where T2 : struct where T3 : struct where T4 : struct { var l = new List<Entity>(); foreach (var c in q.Chunks()) for (int i = 0; i < c.Length; i++) l.Add(c.EntityAt(i)); return l; }

    static bool SameSet(IReadOnlyCollection<Entity> actual, IReadOnlyCollection<Entity> expected) =>
        actual.Count == expected.Count && new HashSet<Entity>(actual).Count == actual.Count && new HashSet<Entity>(expected).SetEquals(actual);

    // 순서는 계약이 아니므로 집합으로 비교하고, 중복이 없는지도 본다.
    static void Same(Entity[] expected, List<Entity> rows, List<Entity> visited)
    {
        var set = new HashSet<Entity>(expected);
        Check(rows.Count == expected.Length && set.SetEquals(rows), "Each enumerator set differs from Query");
        Check(visited.Count == expected.Length && set.SetEquals(visited), "Each chunk set differs from Query");
    }

    static void Check(bool condition, string? what = null, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
    {
        if (!condition) throw new Exception($"Assertion failed (EachTests.cs:{line}){(what == null ? "" : ": " + what)}");
    }
    static void Throws<T>(Action action) where T : Exception
    {
        try { action(); }
        catch (T) { return; }
        throw new Exception($"Expected {typeof(T).Name}");
    }
}
