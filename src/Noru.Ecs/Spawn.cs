// 이 파일은 scripts/gen-each.py가 만든다. 컴포넌트 수(1~8)별로 같은 모양을 반복한다.

namespace Noru.Ecs;

public sealed partial class World
{
    /// <summary>
    /// 컴포넌트 1개를 가진 엔티티를 한 번에 만든다(선언형 생성). 아키타입이 한 번에 정해져 Create 뒤 Set을 반복할 때 생기는 아키타입 이동(행 복사)이 없다.
    /// 결과는 Create 뒤 Set(component1), Set(component2)...를 차례로 부른 것과 같다(같은 타입을 두 번 주면 뒤 값). 용량·성장 규칙과 예외는 Create와 같다.
    /// </summary>
    public Entity Spawn<T1>(in T1 component1) where T1 : struct
    {
        EnsureUsable();
        var plan = LookupSpawn(SpawnKey<T1>.Value) ?? AddSpawn(SpawnKey<T1>.Value, new[] { ComponentId<T1>.Type });
        var chunk = BeginSpawn(plan, out int index, out int row);
        var columns = chunk.Columns;
        var at = plan.Columns;
        ((T1[])columns[at[0]])[row] = component1;
        return Commit(index, chunk, row);
    }

    /// <summary>
    /// 컴포넌트 2개를 가진 엔티티를 한 번에 만든다(선언형 생성). 아키타입이 한 번에 정해져 Create 뒤 Set을 반복할 때 생기는 아키타입 이동(행 복사)이 없다.
    /// 결과는 Create 뒤 Set(component1), Set(component2)...를 차례로 부른 것과 같다(같은 타입을 두 번 주면 뒤 값). 용량·성장 규칙과 예외는 Create와 같다.
    /// </summary>
    public Entity Spawn<T1, T2>(in T1 component1, in T2 component2) where T1 : struct where T2 : struct
    {
        EnsureUsable();
        var plan = LookupSpawn(SpawnKey<T1, T2>.Value) ?? AddSpawn(SpawnKey<T1, T2>.Value, new[] { ComponentId<T1>.Type, ComponentId<T2>.Type });
        var chunk = BeginSpawn(plan, out int index, out int row);
        var columns = chunk.Columns;
        var at = plan.Columns;
        ((T1[])columns[at[0]])[row] = component1;
        ((T2[])columns[at[1]])[row] = component2;
        return Commit(index, chunk, row);
    }

    /// <summary>
    /// 컴포넌트 3개를 가진 엔티티를 한 번에 만든다(선언형 생성). 아키타입이 한 번에 정해져 Create 뒤 Set을 반복할 때 생기는 아키타입 이동(행 복사)이 없다.
    /// 결과는 Create 뒤 Set(component1), Set(component2)...를 차례로 부른 것과 같다(같은 타입을 두 번 주면 뒤 값). 용량·성장 규칙과 예외는 Create와 같다.
    /// </summary>
    public Entity Spawn<T1, T2, T3>(in T1 component1, in T2 component2, in T3 component3) where T1 : struct where T2 : struct where T3 : struct
    {
        EnsureUsable();
        var plan = LookupSpawn(SpawnKey<T1, T2, T3>.Value) ?? AddSpawn(SpawnKey<T1, T2, T3>.Value, new[] { ComponentId<T1>.Type, ComponentId<T2>.Type, ComponentId<T3>.Type });
        var chunk = BeginSpawn(plan, out int index, out int row);
        var columns = chunk.Columns;
        var at = plan.Columns;
        ((T1[])columns[at[0]])[row] = component1;
        ((T2[])columns[at[1]])[row] = component2;
        ((T3[])columns[at[2]])[row] = component3;
        return Commit(index, chunk, row);
    }

    /// <summary>
    /// 컴포넌트 4개를 가진 엔티티를 한 번에 만든다(선언형 생성). 아키타입이 한 번에 정해져 Create 뒤 Set을 반복할 때 생기는 아키타입 이동(행 복사)이 없다.
    /// 결과는 Create 뒤 Set(component1), Set(component2)...를 차례로 부른 것과 같다(같은 타입을 두 번 주면 뒤 값). 용량·성장 규칙과 예외는 Create와 같다.
    /// </summary>
    public Entity Spawn<T1, T2, T3, T4>(in T1 component1, in T2 component2, in T3 component3, in T4 component4) where T1 : struct where T2 : struct where T3 : struct where T4 : struct
    {
        EnsureUsable();
        var plan = LookupSpawn(SpawnKey<T1, T2, T3, T4>.Value) ?? AddSpawn(SpawnKey<T1, T2, T3, T4>.Value, new[] { ComponentId<T1>.Type, ComponentId<T2>.Type, ComponentId<T3>.Type, ComponentId<T4>.Type });
        var chunk = BeginSpawn(plan, out int index, out int row);
        var columns = chunk.Columns;
        var at = plan.Columns;
        ((T1[])columns[at[0]])[row] = component1;
        ((T2[])columns[at[1]])[row] = component2;
        ((T3[])columns[at[2]])[row] = component3;
        ((T4[])columns[at[3]])[row] = component4;
        return Commit(index, chunk, row);
    }

    /// <summary>
    /// 컴포넌트 5개를 가진 엔티티를 한 번에 만든다(선언형 생성). 아키타입이 한 번에 정해져 Create 뒤 Set을 반복할 때 생기는 아키타입 이동(행 복사)이 없다.
    /// 결과는 Create 뒤 Set(component1), Set(component2)...를 차례로 부른 것과 같다(같은 타입을 두 번 주면 뒤 값). 용량·성장 규칙과 예외는 Create와 같다.
    /// </summary>
    public Entity Spawn<T1, T2, T3, T4, T5>(in T1 component1, in T2 component2, in T3 component3, in T4 component4, in T5 component5) where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct
    {
        EnsureUsable();
        var plan = LookupSpawn(SpawnKey<T1, T2, T3, T4, T5>.Value) ?? AddSpawn(SpawnKey<T1, T2, T3, T4, T5>.Value, new[] { ComponentId<T1>.Type, ComponentId<T2>.Type, ComponentId<T3>.Type, ComponentId<T4>.Type, ComponentId<T5>.Type });
        var chunk = BeginSpawn(plan, out int index, out int row);
        var columns = chunk.Columns;
        var at = plan.Columns;
        ((T1[])columns[at[0]])[row] = component1;
        ((T2[])columns[at[1]])[row] = component2;
        ((T3[])columns[at[2]])[row] = component3;
        ((T4[])columns[at[3]])[row] = component4;
        ((T5[])columns[at[4]])[row] = component5;
        return Commit(index, chunk, row);
    }

    /// <summary>
    /// 컴포넌트 6개를 가진 엔티티를 한 번에 만든다(선언형 생성). 아키타입이 한 번에 정해져 Create 뒤 Set을 반복할 때 생기는 아키타입 이동(행 복사)이 없다.
    /// 결과는 Create 뒤 Set(component1), Set(component2)...를 차례로 부른 것과 같다(같은 타입을 두 번 주면 뒤 값). 용량·성장 규칙과 예외는 Create와 같다.
    /// </summary>
    public Entity Spawn<T1, T2, T3, T4, T5, T6>(in T1 component1, in T2 component2, in T3 component3, in T4 component4, in T5 component5, in T6 component6) where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct where T6 : struct
    {
        EnsureUsable();
        var plan = LookupSpawn(SpawnKey<T1, T2, T3, T4, T5, T6>.Value) ?? AddSpawn(SpawnKey<T1, T2, T3, T4, T5, T6>.Value, new[] { ComponentId<T1>.Type, ComponentId<T2>.Type, ComponentId<T3>.Type, ComponentId<T4>.Type, ComponentId<T5>.Type, ComponentId<T6>.Type });
        var chunk = BeginSpawn(plan, out int index, out int row);
        var columns = chunk.Columns;
        var at = plan.Columns;
        ((T1[])columns[at[0]])[row] = component1;
        ((T2[])columns[at[1]])[row] = component2;
        ((T3[])columns[at[2]])[row] = component3;
        ((T4[])columns[at[3]])[row] = component4;
        ((T5[])columns[at[4]])[row] = component5;
        ((T6[])columns[at[5]])[row] = component6;
        return Commit(index, chunk, row);
    }

    /// <summary>
    /// 컴포넌트 7개를 가진 엔티티를 한 번에 만든다(선언형 생성). 아키타입이 한 번에 정해져 Create 뒤 Set을 반복할 때 생기는 아키타입 이동(행 복사)이 없다.
    /// 결과는 Create 뒤 Set(component1), Set(component2)...를 차례로 부른 것과 같다(같은 타입을 두 번 주면 뒤 값). 용량·성장 규칙과 예외는 Create와 같다.
    /// </summary>
    public Entity Spawn<T1, T2, T3, T4, T5, T6, T7>(in T1 component1, in T2 component2, in T3 component3, in T4 component4, in T5 component5, in T6 component6, in T7 component7) where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct where T6 : struct where T7 : struct
    {
        EnsureUsable();
        var plan = LookupSpawn(SpawnKey<T1, T2, T3, T4, T5, T6, T7>.Value) ?? AddSpawn(SpawnKey<T1, T2, T3, T4, T5, T6, T7>.Value, new[] { ComponentId<T1>.Type, ComponentId<T2>.Type, ComponentId<T3>.Type, ComponentId<T4>.Type, ComponentId<T5>.Type, ComponentId<T6>.Type, ComponentId<T7>.Type });
        var chunk = BeginSpawn(plan, out int index, out int row);
        var columns = chunk.Columns;
        var at = plan.Columns;
        ((T1[])columns[at[0]])[row] = component1;
        ((T2[])columns[at[1]])[row] = component2;
        ((T3[])columns[at[2]])[row] = component3;
        ((T4[])columns[at[3]])[row] = component4;
        ((T5[])columns[at[4]])[row] = component5;
        ((T6[])columns[at[5]])[row] = component6;
        ((T7[])columns[at[6]])[row] = component7;
        return Commit(index, chunk, row);
    }

    /// <summary>
    /// 컴포넌트 8개를 가진 엔티티를 한 번에 만든다(선언형 생성). 아키타입이 한 번에 정해져 Create 뒤 Set을 반복할 때 생기는 아키타입 이동(행 복사)이 없다.
    /// 결과는 Create 뒤 Set(component1), Set(component2)...를 차례로 부른 것과 같다(같은 타입을 두 번 주면 뒤 값). 용량·성장 규칙과 예외는 Create와 같다.
    /// </summary>
    public Entity Spawn<T1, T2, T3, T4, T5, T6, T7, T8>(in T1 component1, in T2 component2, in T3 component3, in T4 component4, in T5 component5, in T6 component6, in T7 component7, in T8 component8) where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct where T6 : struct where T7 : struct where T8 : struct
    {
        EnsureUsable();
        var plan = LookupSpawn(SpawnKey<T1, T2, T3, T4, T5, T6, T7, T8>.Value) ?? AddSpawn(SpawnKey<T1, T2, T3, T4, T5, T6, T7, T8>.Value, new[] { ComponentId<T1>.Type, ComponentId<T2>.Type, ComponentId<T3>.Type, ComponentId<T4>.Type, ComponentId<T5>.Type, ComponentId<T6>.Type, ComponentId<T7>.Type, ComponentId<T8>.Type });
        var chunk = BeginSpawn(plan, out int index, out int row);
        var columns = chunk.Columns;
        var at = plan.Columns;
        ((T1[])columns[at[0]])[row] = component1;
        ((T2[])columns[at[1]])[row] = component2;
        ((T3[])columns[at[2]])[row] = component3;
        ((T4[])columns[at[3]])[row] = component4;
        ((T5[])columns[at[4]])[row] = component5;
        ((T6[])columns[at[5]])[row] = component6;
        ((T7[])columns[at[6]])[row] = component7;
        ((T8[])columns[at[7]])[row] = component8;
        return Commit(index, chunk, row);
    }
}

internal static class SpawnKey<T1> where T1 : struct
{ internal static readonly int Value = SpawnRegistry.Register(); }
internal static class SpawnKey<T1, T2> where T1 : struct where T2 : struct
{ internal static readonly int Value = SpawnRegistry.Register(); }
internal static class SpawnKey<T1, T2, T3> where T1 : struct where T2 : struct where T3 : struct
{ internal static readonly int Value = SpawnRegistry.Register(); }
internal static class SpawnKey<T1, T2, T3, T4> where T1 : struct where T2 : struct where T3 : struct where T4 : struct
{ internal static readonly int Value = SpawnRegistry.Register(); }
internal static class SpawnKey<T1, T2, T3, T4, T5> where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct
{ internal static readonly int Value = SpawnRegistry.Register(); }
internal static class SpawnKey<T1, T2, T3, T4, T5, T6> where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct where T6 : struct
{ internal static readonly int Value = SpawnRegistry.Register(); }
internal static class SpawnKey<T1, T2, T3, T4, T5, T6, T7> where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct where T6 : struct where T7 : struct
{ internal static readonly int Value = SpawnRegistry.Register(); }
internal static class SpawnKey<T1, T2, T3, T4, T5, T6, T7, T8> where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct where T6 : struct where T7 : struct where T8 : struct
{ internal static readonly int Value = SpawnRegistry.Register(); }

internal static class SpawnRegistry
{
    private static int next = -1;
    internal static int Register() => Interlocked.Increment(ref next);
}

public sealed partial class CommandBuffer
{
    /// <summary>
    /// 컴포넌트 1개를 가진 엔티티의 선언형 생성을 기록하고 토큰을 돌려준다. Flush 때 FIFO 위치에서 World.Spawn을 호출하며 Applied 1건으로 센다.
    /// 값은 기록 시점에 복사한다. 토큰과 용량 규칙은 Create와 같다.
    /// </summary>
    public PendingEntity Spawn<T1>(in T1 component1) where T1 : struct
    {
        EnsureUsable();
        var token = new PendingEntity(id, epoch, pending.Count);
        pending.Add(default);
        commands.Add(new Command(SpawnHandler<T1>.Instance, default, token.Index) { I0 = Store(component1) });
        return token;
    }

    /// <summary>
    /// 컴포넌트 2개를 가진 엔티티의 선언형 생성을 기록하고 토큰을 돌려준다. Flush 때 FIFO 위치에서 World.Spawn을 호출하며 Applied 1건으로 센다.
    /// 값은 기록 시점에 복사한다. 토큰과 용량 규칙은 Create와 같다.
    /// </summary>
    public PendingEntity Spawn<T1, T2>(in T1 component1, in T2 component2) where T1 : struct where T2 : struct
    {
        EnsureUsable();
        var token = new PendingEntity(id, epoch, pending.Count);
        pending.Add(default);
        commands.Add(new Command(SpawnHandler<T1, T2>.Instance, default, token.Index) { I0 = Store(component1), I1 = Store(component2) });
        return token;
    }

    /// <summary>
    /// 컴포넌트 3개를 가진 엔티티의 선언형 생성을 기록하고 토큰을 돌려준다. Flush 때 FIFO 위치에서 World.Spawn을 호출하며 Applied 1건으로 센다.
    /// 값은 기록 시점에 복사한다. 토큰과 용량 규칙은 Create와 같다.
    /// </summary>
    public PendingEntity Spawn<T1, T2, T3>(in T1 component1, in T2 component2, in T3 component3) where T1 : struct where T2 : struct where T3 : struct
    {
        EnsureUsable();
        var token = new PendingEntity(id, epoch, pending.Count);
        pending.Add(default);
        commands.Add(new Command(SpawnHandler<T1, T2, T3>.Instance, default, token.Index) { I0 = Store(component1), I1 = Store(component2), I2 = Store(component3) });
        return token;
    }

    /// <summary>
    /// 컴포넌트 4개를 가진 엔티티의 선언형 생성을 기록하고 토큰을 돌려준다. Flush 때 FIFO 위치에서 World.Spawn을 호출하며 Applied 1건으로 센다.
    /// 값은 기록 시점에 복사한다. 토큰과 용량 규칙은 Create와 같다.
    /// </summary>
    public PendingEntity Spawn<T1, T2, T3, T4>(in T1 component1, in T2 component2, in T3 component3, in T4 component4) where T1 : struct where T2 : struct where T3 : struct where T4 : struct
    {
        EnsureUsable();
        var token = new PendingEntity(id, epoch, pending.Count);
        pending.Add(default);
        commands.Add(new Command(SpawnHandler<T1, T2, T3, T4>.Instance, default, token.Index) { I0 = Store(component1), I1 = Store(component2), I2 = Store(component3), I3 = Store(component4) });
        return token;
    }

    /// <summary>
    /// 컴포넌트 5개를 가진 엔티티의 선언형 생성을 기록하고 토큰을 돌려준다. Flush 때 FIFO 위치에서 World.Spawn을 호출하며 Applied 1건으로 센다.
    /// 값은 기록 시점에 복사한다. 토큰과 용량 규칙은 Create와 같다.
    /// </summary>
    public PendingEntity Spawn<T1, T2, T3, T4, T5>(in T1 component1, in T2 component2, in T3 component3, in T4 component4, in T5 component5) where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct
    {
        EnsureUsable();
        var token = new PendingEntity(id, epoch, pending.Count);
        pending.Add(default);
        commands.Add(new Command(SpawnHandler<T1, T2, T3, T4, T5>.Instance, default, token.Index) { I0 = Store(component1), I1 = Store(component2), I2 = Store(component3), I3 = Store(component4), I4 = Store(component5) });
        return token;
    }

    /// <summary>
    /// 컴포넌트 6개를 가진 엔티티의 선언형 생성을 기록하고 토큰을 돌려준다. Flush 때 FIFO 위치에서 World.Spawn을 호출하며 Applied 1건으로 센다.
    /// 값은 기록 시점에 복사한다. 토큰과 용량 규칙은 Create와 같다.
    /// </summary>
    public PendingEntity Spawn<T1, T2, T3, T4, T5, T6>(in T1 component1, in T2 component2, in T3 component3, in T4 component4, in T5 component5, in T6 component6) where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct where T6 : struct
    {
        EnsureUsable();
        var token = new PendingEntity(id, epoch, pending.Count);
        pending.Add(default);
        commands.Add(new Command(SpawnHandler<T1, T2, T3, T4, T5, T6>.Instance, default, token.Index) { I0 = Store(component1), I1 = Store(component2), I2 = Store(component3), I3 = Store(component4), I4 = Store(component5), I5 = Store(component6) });
        return token;
    }

    /// <summary>
    /// 컴포넌트 7개를 가진 엔티티의 선언형 생성을 기록하고 토큰을 돌려준다. Flush 때 FIFO 위치에서 World.Spawn을 호출하며 Applied 1건으로 센다.
    /// 값은 기록 시점에 복사한다. 토큰과 용량 규칙은 Create와 같다.
    /// </summary>
    public PendingEntity Spawn<T1, T2, T3, T4, T5, T6, T7>(in T1 component1, in T2 component2, in T3 component3, in T4 component4, in T5 component5, in T6 component6, in T7 component7) where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct where T6 : struct where T7 : struct
    {
        EnsureUsable();
        var token = new PendingEntity(id, epoch, pending.Count);
        pending.Add(default);
        commands.Add(new Command(SpawnHandler<T1, T2, T3, T4, T5, T6, T7>.Instance, default, token.Index) { I0 = Store(component1), I1 = Store(component2), I2 = Store(component3), I3 = Store(component4), I4 = Store(component5), I5 = Store(component6), I6 = Store(component7) });
        return token;
    }

    /// <summary>
    /// 컴포넌트 8개를 가진 엔티티의 선언형 생성을 기록하고 토큰을 돌려준다. Flush 때 FIFO 위치에서 World.Spawn을 호출하며 Applied 1건으로 센다.
    /// 값은 기록 시점에 복사한다. 토큰과 용량 규칙은 Create와 같다.
    /// </summary>
    public PendingEntity Spawn<T1, T2, T3, T4, T5, T6, T7, T8>(in T1 component1, in T2 component2, in T3 component3, in T4 component4, in T5 component5, in T6 component6, in T7 component7, in T8 component8) where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct where T6 : struct where T7 : struct where T8 : struct
    {
        EnsureUsable();
        var token = new PendingEntity(id, epoch, pending.Count);
        pending.Add(default);
        commands.Add(new Command(SpawnHandler<T1, T2, T3, T4, T5, T6, T7, T8>.Instance, default, token.Index) { I0 = Store(component1), I1 = Store(component2), I2 = Store(component3), I3 = Store(component4), I4 = Store(component5), I5 = Store(component6), I6 = Store(component7), I7 = Store(component8) });
        return token;
    }

    private sealed class SpawnHandler<T1> : IHandler where T1 : struct
    {
        internal static readonly SpawnHandler<T1> Instance = new();
        public bool Apply(CommandBuffer owner, in Command command)
        {
            owner.pending[command.PendingIndex] = owner.world.Spawn(owner.Value<T1>(command.I0));
            return true;
        }
    }

    private sealed class SpawnHandler<T1, T2> : IHandler where T1 : struct where T2 : struct
    {
        internal static readonly SpawnHandler<T1, T2> Instance = new();
        public bool Apply(CommandBuffer owner, in Command command)
        {
            owner.pending[command.PendingIndex] = owner.world.Spawn(owner.Value<T1>(command.I0), owner.Value<T2>(command.I1));
            return true;
        }
    }

    private sealed class SpawnHandler<T1, T2, T3> : IHandler where T1 : struct where T2 : struct where T3 : struct
    {
        internal static readonly SpawnHandler<T1, T2, T3> Instance = new();
        public bool Apply(CommandBuffer owner, in Command command)
        {
            owner.pending[command.PendingIndex] = owner.world.Spawn(owner.Value<T1>(command.I0), owner.Value<T2>(command.I1), owner.Value<T3>(command.I2));
            return true;
        }
    }

    private sealed class SpawnHandler<T1, T2, T3, T4> : IHandler where T1 : struct where T2 : struct where T3 : struct where T4 : struct
    {
        internal static readonly SpawnHandler<T1, T2, T3, T4> Instance = new();
        public bool Apply(CommandBuffer owner, in Command command)
        {
            owner.pending[command.PendingIndex] = owner.world.Spawn(owner.Value<T1>(command.I0), owner.Value<T2>(command.I1), owner.Value<T3>(command.I2), owner.Value<T4>(command.I3));
            return true;
        }
    }

    private sealed class SpawnHandler<T1, T2, T3, T4, T5> : IHandler where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct
    {
        internal static readonly SpawnHandler<T1, T2, T3, T4, T5> Instance = new();
        public bool Apply(CommandBuffer owner, in Command command)
        {
            owner.pending[command.PendingIndex] = owner.world.Spawn(owner.Value<T1>(command.I0), owner.Value<T2>(command.I1), owner.Value<T3>(command.I2), owner.Value<T4>(command.I3), owner.Value<T5>(command.I4));
            return true;
        }
    }

    private sealed class SpawnHandler<T1, T2, T3, T4, T5, T6> : IHandler where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct where T6 : struct
    {
        internal static readonly SpawnHandler<T1, T2, T3, T4, T5, T6> Instance = new();
        public bool Apply(CommandBuffer owner, in Command command)
        {
            owner.pending[command.PendingIndex] = owner.world.Spawn(owner.Value<T1>(command.I0), owner.Value<T2>(command.I1), owner.Value<T3>(command.I2), owner.Value<T4>(command.I3), owner.Value<T5>(command.I4), owner.Value<T6>(command.I5));
            return true;
        }
    }

    private sealed class SpawnHandler<T1, T2, T3, T4, T5, T6, T7> : IHandler where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct where T6 : struct where T7 : struct
    {
        internal static readonly SpawnHandler<T1, T2, T3, T4, T5, T6, T7> Instance = new();
        public bool Apply(CommandBuffer owner, in Command command)
        {
            owner.pending[command.PendingIndex] = owner.world.Spawn(owner.Value<T1>(command.I0), owner.Value<T2>(command.I1), owner.Value<T3>(command.I2), owner.Value<T4>(command.I3), owner.Value<T5>(command.I4), owner.Value<T6>(command.I5), owner.Value<T7>(command.I6));
            return true;
        }
    }

    private sealed class SpawnHandler<T1, T2, T3, T4, T5, T6, T7, T8> : IHandler where T1 : struct where T2 : struct where T3 : struct where T4 : struct where T5 : struct where T6 : struct where T7 : struct where T8 : struct
    {
        internal static readonly SpawnHandler<T1, T2, T3, T4, T5, T6, T7, T8> Instance = new();
        public bool Apply(CommandBuffer owner, in Command command)
        {
            owner.pending[command.PendingIndex] = owner.world.Spawn(owner.Value<T1>(command.I0), owner.Value<T2>(command.I1), owner.Value<T3>(command.I2), owner.Value<T4>(command.I3), owner.Value<T5>(command.I4), owner.Value<T6>(command.I5), owner.Value<T7>(command.I6), owner.Value<T8>(command.I7));
            return true;
        }
    }
}
