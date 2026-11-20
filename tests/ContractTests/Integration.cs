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
