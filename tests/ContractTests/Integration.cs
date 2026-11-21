using Noru.Ecs;

/// <summary>
/// 공개 API를 조합한 미니 게임 루프 통합 시나리오. 수백 프레임 동안 지연 생성, ref 이동, 제외 query,
/// 버퍼 파괴, 월드 리소스, 슬롯 재사용을 돌리고 매 프레임 불변식을 확인한다.
/// </summary>
static class MiniGameLoop
{
    readonly record struct Position(int X, int Y);
    readonly record struct Velocity(int X, int Y);
    readonly record struct Origin(int X, int Y);
    record struct Age(int Frames);
    record struct Lifetime(int Frames);
    readonly record struct Frozen;
    sealed class GameState { public int Frame; public int Spawned; public int Despawned; }

    public static void Run(int frames = 600)
    {
        const int capacity = 16;
        var rng = new Random(42);
        using var world = new World(capacity);
        using var commands = world.CreateCommandBuffer();
        world.SetResource(new GameState());
        var scratch = new Entity[capacity];
        var pending = new List<PendingEntity>();
        var everSpawned = new List<Entity>();
        var despawned = new HashSet<Entity>();
        var indices = new HashSet<int>();

        for (int frame = 0; frame < frames; frame++)
        {
            Ensure(world.TryGetResource<GameState>(out var state), "state resource");
            state.Frame = frame;

            // 스폰: 반복 중이 아니어도 지연 생성을 쓰고 프레임 끝에서 확정한다.
            if (frame % 3 == 0)
            {
                var p = commands.Create();
                var origin = new Origin(rng.Next(-50, 50), rng.Next(-50, 50));
                commands.Set(p, new Position(origin.X, origin.Y));
                commands.Set(p, origin);
                commands.Set(p, new Velocity(rng.Next(-3, 4), rng.Next(-3, 4)));
                commands.Set(p, new Age(0));
                commands.Set(p, new Lifetime(rng.Next(5, 30)));
                if (rng.Next(5) == 0) commands.Set(p, new Frozen());
                pending.Add(p);
            }

            // 이동: Frozen 제외, ref로 직접 갱신.
            int moving = world.CopyQueryWithout<Velocity, Frozen>(scratch);
            Ensure(moving <= scratch.Length, "scratch fits");
            foreach (var e in scratch.AsSpan(0, moving))
            {
                ref var pos = ref world.Get<Position>(e);
                var v = world.Get<Velocity>(e);
                pos = new Position(pos.X + v.X, pos.Y + v.Y);
                world.Get<Age>(e).Frames++;
            }

            // 수명: 만료는 버퍼로 파괴, 일부는 반복 중 자식 스폰.
            int living = world.CopyQuery<Lifetime>(scratch);
            foreach (var e in scratch.AsSpan(0, living))
            {
                ref var life = ref world.Get<Lifetime>(e);
                life.Frames--;
                if (life.Frames > 0) continue;
                commands.Destroy(e);
                despawned.Add(e);
                state.Despawned++;
            }

            var report = commands.Flush();
            Ensure(report.Skipped == 0, $"frame {frame}: unexpected skipped {report.Skipped}");
            foreach (var p in pending)
            {
                Ensure(commands.Resolve(p) is Entity created && world.IsAlive(created), "spawned entity resolves");
                var real = commands.Resolve(p)!.Value;
                everSpawned.Add(real);
                indices.Add(real.Index);
                state.Spawned++;
            }
            pending.Clear();

            // 불변식
            Ensure(world.Count == state.Spawned - state.Despawned, $"frame {frame}: count");
            Ensure(world.CopyEntities(scratch) == world.Count, "entity enumeration matches Count");
            foreach (var e in world.QueryEntities())
            {
                Ensure(!despawned.Contains(e), "despawned handle still alive");
                var pos = world.Get<Position>(e);
                var origin = world.Get<Origin>(e);
                var v = world.Get<Velocity>(e);
                int age = world.Get<Age>(e).Frames;
                if (world.Has<Frozen>(e)) Ensure(age == 0 && pos.X == origin.X && pos.Y == origin.Y, "frozen entity moved");
                else Ensure(pos.X == origin.X + v.X * age && pos.Y == origin.Y + v.Y * age, "position integrates velocity");
            }
            foreach (var gone in despawned)
                Ensure(!world.IsAlive(gone) && !world.Has<Position>(gone), "despawned handle rejected");
        }

        Ensure(world.TryGetResource<GameState>(out var final) && final.Frame == frames - 1, "resource persisted");
        Ensure(final.Spawned > capacity * 3, "spawned well beyond capacity");
        Ensure(indices.Count <= capacity && everSpawned.Any(e => e.Generation > 1), "slots reused with new generations");
        Ensure(everSpawned.Distinct().Count() == everSpawned.Count, "handles never repeat");

        foreach (var e in world.QueryEntities()) commands.Destroy(e);
        var cleanup = commands.Flush();
        Ensure(cleanup.Skipped == 0 && world.Count == 0 && world.QueryEntities().Length == 0, "cleanup");
    }

    static void Ensure([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool condition, string what)
    {
        if (!condition) throw new Exception("integration: " + what);
    }
}

/// <summary>
/// 같은 게임 루프를 Scheduler와 이벤트로 돌린다. 이벤트를 읽는 시스템이 보내는 시스템보다 앞에 있어도
/// 모든 이벤트를 정확히 한 번, 보낸 다음 프레임에 보는지와 시스템 끝 Flush가 다음 시스템에 보이는지 확인한다.
/// </summary>
static class ScheduledGameLoop
{
    readonly record struct Position(int X, int Y);
    readonly record struct Velocity(int X, int Y);
    readonly record struct Origin(int X, int Y);
    record struct Age(int Frames);
    record struct Lifetime(int Frames);
    readonly record struct Frozen;
    readonly record struct Despawned(Entity Entity, int Frame);
    readonly record struct Bonus(int Points);
    sealed class GameState { public int Frame; public int Spawned; public int Despawned; public int Scored; public int Bonus; public int BonusSent; }

    // Func<Span<T>, int>는 .NET 9 이상에서만 컴파일되므로 net8 검증을 위해 전용 델리게이트를 둔다.
    delegate int CopyFn(Span<Entity> destination);

    public static void Run(int frames = 600, int capacity = 2)
    {
        var rng = new Random(7);
        using var world = new World(capacity);
        using var scheduler = new Scheduler(world);
        var state = new GameState();
        world.SetResource(state);
        var scratch = new Entity[capacity];
        // 월드가 성장하면 CopyQuery 반환값이 scratch보다 커진다. 그때 Capacity 크기로 다시 잡는다.
        int Fill(CopyFn copy)
        {
            int n = copy(scratch);
            if (n <= scratch.Length) return n;
            scratch = new Entity[world.Capacity];
            n = copy(scratch);
            Ensure(n <= scratch.Length, "Capacity bounds matches");
            return n;
        }
        var despawned = new HashSet<Entity>();
        var scored = new HashSet<Entity>();

        // 1) 점수: 보내는 시스템보다 앞에 있다. 지난 프레임 이벤트만 보인다.
        scheduler.Add(ctx =>
        {
            foreach (var ev in ctx.World.ReadEvents<Despawned>())
            {
                Ensure(ev.Frame == state.Frame - 1, $"frame {state.Frame}: event from frame {ev.Frame}");
                Ensure(!ctx.World.IsAlive(ev.Entity), "despawned entity already destroyed by Flush");
                Ensure(scored.Add(ev.Entity), "event delivered once");
                state.Scored++;
            }
            foreach (var bonus in ctx.World.ReadEvents<Bonus>()) state.Bonus += bonus.Points;
        });
        // 2) 스폰: 버퍼에 기록하고 시스템 끝에서 적용된다.
        scheduler.Add(ctx =>
        {
            if (state.Frame % 3 != 0) return;
            var p = ctx.Commands.Create();
            var origin = new Origin(rng.Next(-50, 50), rng.Next(-50, 50));
            ctx.Commands.Set(p, new Position(origin.X, origin.Y));
            ctx.Commands.Set(p, origin);
            ctx.Commands.Set(p, new Velocity(rng.Next(-3, 4), rng.Next(-3, 4)));
            ctx.Commands.Set(p, new Age(0));
            ctx.Commands.Set(p, new Lifetime(rng.Next(5, 30)));
            if (rng.Next(5) == 0) ctx.Commands.Set(p, new Frozen());
            state.Spawned++;
        });
        // 3) 이동: 방금 스폰된 엔티티도 이 프레임에 움직인다(앞 시스템 Flush가 보인다).
        scheduler.Add(ctx =>
        {
            var w = ctx.World;
            int moving = Fill(span => w.CopyQueryWithout<Velocity, Frozen>(span));
            foreach (var e in scratch.AsSpan(0, moving))
            {
                ref var pos = ref w.Get<Position>(e);
                var v = w.Get<Velocity>(e);
                pos = new Position(pos.X + v.X, pos.Y + v.Y);
                w.Get<Age>(e).Frames++;
            }
        });
        // 4) 수명: 만료는 버퍼로 파괴하고 이벤트를 보낸다.
        scheduler.Add(ctx =>
        {
            var w = ctx.World;
            int living = Fill(span => w.CopyQuery<Lifetime>(span));
            foreach (var e in scratch.AsSpan(0, living))
            {
                ref var life = ref w.Get<Lifetime>(e);
                life.Frames--;
                if (life.Frames > 0) continue;
                ctx.Commands.Destroy(e);
                w.SendEvent(new Despawned(e, state.Frame));
                despawned.Add(e);
                state.Despawned++;
            }
        });
        // 5) 불변식: 앞 시스템들의 Flush가 모두 반영돼 있다.
        scheduler.Add(ctx =>
        {
            var w = ctx.World;
            Ensure(w.Count == state.Spawned - state.Despawned, $"frame {state.Frame}: count");
            foreach (var e in w.QueryEntities())
            {
                Ensure(!despawned.Contains(e), "despawned handle still alive");
                var pos = w.Get<Position>(e);
                var origin = w.Get<Origin>(e);
                var v = w.Get<Velocity>(e);
                int age = w.Get<Age>(e).Frames;
                if (w.Has<Frozen>(e)) Ensure(age == 0 && pos == new Position(origin.X, origin.Y), "frozen entity moved");
                else Ensure(pos.X == origin.X + v.X * age && pos.Y == origin.Y + v.Y * age, "position integrates velocity");
            }
        });

        for (int frame = 0; frame < frames; frame++)
        {
            state.Frame = frame;
            if (frame % 50 == 49) { world.SendEvent(new Bonus(10)); state.BonusSent += 10; }  // 호스트 입력 흉내
            scheduler.Update(1f / 60);
        }

        // 마지막 프레임 이벤트는 아직 읽히지 않았다. 한 프레임 더 돌려 비운다.
        int despawnedBefore = state.Despawned;
        state.Frame = frames;
        scheduler.Update(1f / 60);
        Ensure(state.Scored == despawnedBefore && scored.IsSubsetOf(despawned), "every despawn scored exactly once");
        Ensure(state.Spawned > capacity * 3 && world.Capacity > capacity && world.Capacity <= 16, "grew from small initial capacity");
        Ensure(state.Bonus == state.BonusSent, "every host bonus delivered once");
        Ensure(world.TryGetResource<GameState>(out var final) && ReferenceEquals(final, state), "resource persisted");
    }

    static void Ensure([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool condition, string what)
    {
        if (!condition) throw new Exception("scheduled integration: " + what);
    }
}
