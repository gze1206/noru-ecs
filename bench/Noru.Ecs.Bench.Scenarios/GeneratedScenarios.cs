// 소스 생성기([EachSystem]) 비교 시나리오. 아키타입 백엔드에서 생성기를 분석기로 붙여 컴파일한다.
// 같은 시스템 본문(위치 += 속도 × dt × 진영 배율)을 네 형태로 돈다.
//   sys-hand    손으로 쓴 A4: foreach (chunk in Each<P,V,F>().Chunks()) + for i, 본문을 루프 안에 직접 쓴다
//   sys-gen     생성기 출력: world.RunMoveSystem(dt) → 생성된 같은 구간 루프가 정적 메서드 MoveSystem(ref, in, in, dt)를 부른다
//   sys-gen-ai  위와 같고 시스템 메서드에 [MethodImpl(AggressiveInlining)]을 붙인 것(인라인 부여 여부 판단용)
//   sys-each    A1: foreach (row in Each<P,V,F>()) 본문 직접
//   sys-hand-call 손으로 쓴 A4 루프가 같은 정적 메서드를 ref/in으로 부른다(생성 루프 모양과 "메서드 호출 모델" 비용을 가르기 위한 진단용)
// 체크섬은 측정 대상 루프 밖에서 엔티티 하나의 위치를 읽는다(본문에 누적 변수를 두지 않아 네 형태가 정확히 같은 일을 한다).
using System.Runtime.CompilerServices;
using Noru.Ecs;

namespace Noru.Ecs.Bench;

public enum SystemForm { Hand, Generated, GeneratedInlined, Each, HandCall }

public static partial class GeneratedSystems
{
    [EachSystem]
    static void MoveSystem(ref Position p, in Velocity v, in Faction f, float dt)
    {
        float s = f.Id == 0 ? 0.5f : 1f;
        p.X += v.X * dt * s;
        p.Y += v.Y * dt * s;
    }

    /// <summary>sys-hand-call용: 손 루프에서 같은 시스템 본문을 부른다.</summary>
    internal static void Call(ref Position p, in Velocity v, in Faction f, float dt) => MoveSystem(ref p, in v, in f, dt);

    [EachSystem]
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void MoveSystemInlined(ref Position p, in Velocity v, in Faction f, float dt)
    {
        float s = f.Id == 0 ? 0.5f : 1f;
        p.X += v.X * dt * s;
        p.Y += v.Y * dt * s;
    }
}

/// <summary>dense = 모든 엔티티가 세 컴포넌트, frag50 = 진영 무작위 50% 결손, run4 = 슬롯 4개마다 하나 진영 결손(MoveShaped와 같은 규칙).</summary>
public sealed class MoveSystemScenario(string shape, SystemForm form) : NoruScenario
{
    private Entity probe;
    // 상수 Dt를 바로 넘기면 JIT가 인라인한 형태에서만 상수 접기를 할 수 있다. 필드에서 읽어 네 형태 조건을 같게 한다.
    private float dt = Dt;

    public override string Name => (shape == "dense" ? "move/" : $"move-{shape}/") + form switch
    {
        SystemForm.Hand => "sys-hand", SystemForm.Generated => "sys-gen", SystemForm.GeneratedInlined => "sys-gen-ai", SystemForm.HandCall => "sys-hand-call", _ => "sys-each",
    };

    protected override void SetupCore(int n)
    {
        var all = Populate(n, n, false);
        var rng = new Rng(99);
        switch (shape)
        {
            case "dense": break;
            case "frag50": foreach (var e in all) if (rng.Next(100) < 50) World.Remove<Faction>(e); break;
            case "run4": for (int i = 0; i < all.Length; i++) if (i % 5 == 4) World.Remove<Faction>(all[i]); break;
            default: throw new ArgumentException(shape);
        }
        probe = all[0];
    }

    public override double Run()
    {
        switch (form)
        {
            case SystemForm.Hand: Hand(World, dt); break;
            case SystemForm.Generated: World.RunMoveSystem(dt); break;
            case SystemForm.GeneratedInlined: World.RunMoveSystemInlined(dt); break;
            case SystemForm.HandCall: HandCall(World, dt); break;
            default: Each(World, dt); break;
        }
        return World.Get<Position>(probe).X;
    }

    private static void Hand(World world, float dt)
    {
        foreach (var chunk in world.Each<Position, Velocity, Faction>().Chunks())
        {
            var ps = chunk.Item1; ReadOnlySpan<Velocity> vs = chunk.Item2; ReadOnlySpan<Faction> fs = chunk.Item3;
            for (int i = 0; i < ps.Length; i++)
            {
                // README·기존 MoveWithChunks와 같은 손 루프 모양(행 ref를 한 번 받는다).
                ref var p = ref ps[i];
                float s = fs[i].Id == 0 ? 0.5f : 1f;
                p.X += vs[i].X * dt * s;
                p.Y += vs[i].Y * dt * s;
            }
        }
    }

    private static void HandCall(World world, float dt)
    {
        foreach (var chunk in world.Each<Position, Velocity, Faction>().Chunks())
        {
            var ps = chunk.Item1; ReadOnlySpan<Velocity> vs = chunk.Item2; ReadOnlySpan<Faction> fs = chunk.Item3;
            for (int i = 0; i < ps.Length; i++) GeneratedSystems.Call(ref ps[i], in vs[i], in fs[i], dt);
        }
    }

    private static void Each(World world, float dt)
    {
        foreach (var row in world.Each<Position, Velocity, Faction>())
        {
            ref var p = ref row.Item1;
            ref readonly var v = ref row.Item2;
            float s = row.Item3.Id == 0 ? 0.5f : 1f;
            p.X += v.X * dt * s;
            p.Y += v.Y * dt * s;
        }
    }

    public static IEnumerable<NoruScenario> All()
    {
        foreach (var shape in new[] { "dense", "frag50", "run4" })
            foreach (var form in new[] { SystemForm.Hand, SystemForm.Generated, SystemForm.GeneratedInlined, SystemForm.Each, SystemForm.HandCall })
                yield return new MoveSystemScenario(shape, form);
    }
}
