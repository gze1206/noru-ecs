using Noru.Ecs;
using static Check;

namespace GenRuntime
{
    public struct Position { public float X, Y; }
    public struct Velocity { public float X, Y; }
    public struct Health { public float Value; }
    public struct Faction { public int Id; }
    public struct Dead { }
    public struct Link { public Entity Target; }

    [WorldImageComponent(typeof(Link), "link")]
    public static partial class LinkSchema { }

    [WorldImageComponent(typeof(Position), "position")]
    [WorldImageComponent(typeof(Velocity), "velocity", false)]
    public static partial class ImageSchema { }

    /// <summary>이 프로젝트에 분석기로 붙은 생성기가 Run…을 만드는 실제 시스템들.</summary>
    public static partial class Systems
    {
        [EachSystem]
        static void Move(ref Position p, in Velocity v, float dt)
        {
            p.X += v.X * dt;
            p.Y += v.Y * dt;
        }

        [EachSystem(Without = typeof(Dead))]
        static void Regen(ref Health h, float amount) => h.Value += amount;

        [EachSystem(Without = typeof(Dead))]
        static void Steer(ref Velocity v, in Faction f) => v.X += f.Id;

        [EachSystem]
        static void Four(ref Position p, in Velocity v, ref Health h, in Faction f, float scale)
        {
            h.Value += (p.X + v.Y) * scale + f.Id;
            p.Y -= 1;
        }

        // 구조 변경은 버퍼에 기록한다(루프 도중 월드를 바꾸면 다음 구간에서 예외).
        [EachSystem]
        static void Reap(Entity e, in Health h, CommandBuffer commands)
        {
            if (h.Value <= 0) commands.Destroy(e);
        }

        [EachSystem]
        static void Collect(in Position p, Entity e, List<(Entity, float)> sink) => sink.Add((e, p.X));
    }

    public partial class Host
    {
        internal static partial class Nested
        {
            [EachSystem]
            internal static void Bump(ref Faction f, int by) => f.Id += by;
        }
    }
}

namespace GenRuntime
{
    /// <summary>실행 계약 시험: 생성된 Run…과 손으로 쓴 Each().Chunks() 루프가 같은 결과를 내는지 무작위 월드에서 대조한다.</summary>
    static class RuntimeTests
    {
        public static IEnumerable<(string, Action)> All() => new (string, Action)[]
        {
            ("run-move-matches-hand-a4", MoveMatches),
            ("run-without-matches-hand-a4", WithoutMatches),
            ("run-four-components-matches-hand-a4", FourMatches),
            ("run-entity-and-commandbuffer", EntityAndBuffer),
            ("run-nested-static-method", Nested),
            ("run-structural-change-throws", StructuralChangeThrows),
            ("run-zero-allocation", ZeroAllocation),
            ("run-empty-and-disposed-world", EmptyAndDisposed),
            ("world-image-generated-list-runtime", ImageListRuntime),
            ("world-image-generated-entity-field", ImageEntityField),
        };

        static void ImageEntityField()
        {
            var types = LinkSchema.CreateWorldImageTypes();
            using var world = new World(4);
            var target = world.Create();
            var owner = world.Spawn(new Link { Target = target });
            var image = new byte[world.WorldImageSize(types)];
            world.SaveWorldImage(types, image);
            world.Destroy(target);
            world.Set(owner, default(Link));
            world.RestoreWorldImage(types, image);
            Equal(target, world.Get<Link>(owner).Target);
            True(world.IsAlive(world.Get<Link>(owner).Target));
        }

        static void ImageListRuntime()
        {
            var types = ImageSchema.CreateWorldImageTypes();
            Equal(2, types.Count);
            using var world = new World(4);
            var entity = world.Spawn(new Position { X = 7, Y = 9 }, new Velocity { X = 3, Y = 4 });
            var bytes = new byte[world.WorldImageSize(types)];
            world.SaveWorldImage(types, bytes);
            world.Destroy(entity);
            world.RestoreWorldImage(types, bytes);
            True(world.IsAlive(entity));
            Equal(7f, world.Get<Position>(entity).X);
            Equal(0f, world.Get<Velocity>(entity).X);
        }

        /// <summary>같은 시드로 두 월드를 만든다. 컴포넌트 조합을 섞어 아키타입이 여러 개가 되게 한다.</summary>
        static (World, World) Pair(int seed, int n)
        {
            return (Build(seed, n), Build(seed, n));
            static World Build(int seed, int n)
            {
                var rng = new Random(seed);
                var w = new World(16);
                var all = new List<Entity>();
                for (int i = 0; i < n; i++)
                {
                    var e = w.Create();
                    all.Add(e);
                    if (rng.Next(10) < 9) w.Set(e, new Position { X = rng.Next(100), Y = rng.Next(100) });
                    if (rng.Next(10) < 7) w.Set(e, new Velocity { X = rng.Next(5), Y = rng.Next(5) });
                    if (rng.Next(10) < 5) w.Set(e, new Health { Value = rng.Next(-3, 10) });
                    if (rng.Next(10) < 5) w.Set(e, new Faction { Id = rng.Next(4) });
                    if (rng.Next(10) < 2) w.Set(e, new Dead());
                    if (rng.Next(10) < 1 && all.Count > 1) w.Destroy(all[rng.Next(all.Count - 1)]);
                }
                return w;
            }
        }

        static void SameState(World a, World b)
        {
            True(a.Count == b.Count, "count");
            // 두 월드는 월드 ID만 다르고 같은 순서로 만들었으므로 (슬롯, 세대)가 같다.
            var ea = a.QueryEntities(); var eb = b.QueryEntities();
            True(ea.Select(Key).SequenceEqual(eb.Select(Key)), "entities");
            for (int k = 0; k < ea.Length; k++)
            {
                var e = ea[k]; var f = eb[k];
                True(a.TryGet<Position>(e, out var pa) == b.TryGet<Position>(f, out var pb) && pa.X == pb.X && pa.Y == pb.Y, "position");
                True(a.TryGet<Velocity>(e, out var va) == b.TryGet<Velocity>(f, out var vb) && va.X == vb.X && va.Y == vb.Y, "velocity");
                True(a.TryGet<Health>(e, out var ha) == b.TryGet<Health>(f, out var hb) && ha.Value == hb.Value, "health");
                True(a.TryGet<Faction>(e, out var fa) == b.TryGet<Faction>(f, out var fb) && fa.Id == fb.Id, "faction");
            }
        }

        static (int, uint) Key(Entity e) => (e.Index, e.Generation);

        static void MoveMatches()
        {
            foreach (int seed in Enumerable.Range(1, 40))
            {
                var (gen, hand) = Pair(seed, 1 + seed * 37 % 600);
                using (gen) using (hand)
                {
                    for (int frame = 0; frame < 3; frame++)
                    {
                        gen.RunMove(0.25f);
                        foreach (var chunk in hand.Each<Position, Velocity>().Chunks())
                        {
                            var ps = chunk.Item1; ReadOnlySpan<Velocity> vs = chunk.Item2;
                            for (int i = 0; i < ps.Length; i++) { ps[i].X += vs[i].X * 0.25f; ps[i].Y += vs[i].Y * 0.25f; }
                        }
                    }
                    SameState(gen, hand);
                }
            }
        }

        static void WithoutMatches()
        {
            foreach (int seed in Enumerable.Range(100, 30))
            {
                var (gen, hand) = Pair(seed, 300);
                using (gen) using (hand)
                {
                    gen.RunRegen(1.5f);
                    gen.RunSteer();
                    foreach (var chunk in hand.EachWithout<Health, Dead>().Chunks())
                        foreach (ref var h in chunk.Item1) h.Value += 1.5f;
                    foreach (var chunk in hand.EachWithout<Velocity, Faction, Dead>().Chunks())
                        for (int i = 0; i < chunk.Length; i++) chunk.Item1[i].X += chunk.Item2[i].Id;
                    SameState(gen, hand);
                }
            }
        }

        static void FourMatches()
        {
            foreach (int seed in Enumerable.Range(200, 30))
            {
                var (gen, hand) = Pair(seed, 400);
                using (gen) using (hand)
                {
                    gen.RunFour(0.5f);
                    foreach (var c in hand.Each<Position, Velocity, Health, Faction>().Chunks())
                        for (int i = 0; i < c.Length; i++)
                        {
                            c.Item3[i].Value += (c.Item1[i].X + c.Item2[i].Y) * 0.5f + c.Item4[i].Id;
                            c.Item1[i].Y -= 1;
                        }
                    SameState(gen, hand);
                }
            }
        }

        static void EntityAndBuffer()
        {
            foreach (int seed in Enumerable.Range(300, 20))
            {
                var (gen, hand) = Pair(seed, 500);
                using (gen) using (hand)
                {
                    // Entity 인자는 그 행의 핸들이다: 생성 Collect가 모은 (핸들, X)가 손으로 읽은 값과 같다.
                    var collected = new List<(Entity, float)>();
                    gen.RunCollect(collected);
                    var expected = new List<(Entity, float)>();
                    foreach (var c in hand.Each<Position>().Chunks())
                        for (int i = 0; i < c.Length; i++) expected.Add((c.EntityAt(i), c.Item1[i].X));
                    True(collected.Select(x => (Key(x.Item1), x.Item2)).SequenceEqual(expected.Select(x => (Key(x.Item1), x.Item2))), "collect");
                    True(collected.Select(x => x.Item1).OrderBy(e => e.Index).SequenceEqual(gen.Query<Position>()), "collect = Query");

                    // CommandBuffer 인자: 호출자가 넘긴 버퍼에 기록하고, Flush 뒤 손 루프와 같은 엔티티가 사라진다.
                    using var gb = gen.CreateCommandBuffer();
                    using var hb = hand.CreateCommandBuffer();
                    gen.RunReap(gb);
                    foreach (var c in hand.Each<Health>().Chunks())
                        for (int i = 0; i < c.Length; i++) if (c.Item1[i].Value <= 0) hb.Destroy(c.EntityAt(i));
                    True(gb.Count == hb.Count, "buffered count");
                    True(gb.Flush() == hb.Flush(), "flush report");
                    SameState(gen, hand);
                }
            }
        }

        static void Nested()
        {
            using var w = new World();
            var e = w.Spawn(new Faction { Id = 1 });
            Host.Nested.RunBump(w, 4);
            True(w.Get<Faction>(e).Id == 5);
        }

        static void StructuralChangeThrows()
        {
            // 시스템이 월드를 직접 바꾸면 기존 Each 규칙대로 다음 구간(MoveNext)에서 InvalidOperationException이다.
            using var w = new World();
            for (int i = 0; i < 4; i++) w.Spawn(new Position(), new Velocity());
            for (int i = 0; i < 4; i++) w.Spawn(new Position(), new Velocity(), new Health());   // 두 번째 아키타입 → 구간 2개 이상
            Throws<InvalidOperationException>(() => ThrowingSystems.RunSpawnInside(w, w));
        }

        static void ZeroAllocation()
        {
            using var w = new World();
            for (int i = 0; i < 1000; i++) w.Spawn(new Position(), new Velocity { X = 1 }, new Health { Value = 1 }, new Faction());
            for (int i = 0; i < 300; i++) w.Spawn(new Position(), new Velocity { X = 1 }, new Dead());
            using var buffer = w.CreateCommandBuffer();
            for (int k = 0; k < 10; k++) { w.RunMove(0.1f); w.RunRegen(1); w.RunSteer(); w.RunFour(1); w.RunReap(buffer); }
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int k = 0; k < 1000; k++) { w.RunMove(0.1f); w.RunRegen(1); w.RunSteer(); w.RunFour(1); w.RunReap(buffer); }
            True(GC.GetAllocatedBytesForCurrentThread() == before, "Run… allocates");
        }

        static void EmptyAndDisposed()
        {
            using (var empty = new World()) empty.RunMove(1);   // 일치 아키타입 없음: 아무 일도 하지 않는다
            var w = new World();
            w.Dispose();
            Throws<ObjectDisposedException>(() => w.RunMove(1));
        }
    }

    static partial class ThrowingSystems
    {
        [EachSystem]
        static void SpawnInside(ref Position p, World world) => world.Spawn(new Position(), new Velocity());
    }
}
