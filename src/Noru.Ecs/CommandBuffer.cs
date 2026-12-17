namespace Noru.Ecs;

/// <summary>CommandBuffer.Create가 돌려주는 지연 생성 토큰. 발급한 버퍼의 다음 Flush/Clear 전까지만 기록에 쓸 수 있다. 기본값은 유효하지 않다.</summary>
/// <param name="BufferId">발급한 버퍼 식별자.</param>
/// <param name="Epoch">발급 시점의 버퍼 배치 번호. Flush/Clear마다 증가하며 되돌아가지 않는다.</param>
/// <param name="Index">배치 안의 생성 순번.</param>
public readonly record struct PendingEntity(ulong Epoch, int BufferId, int Index);

/// <summary>월드 귀속 FIFO 명령 버퍼. 단일 스레드 전용이며 콜백은 지원하지 않는다.</summary>
public sealed partial class CommandBuffer : IDisposable
{
    private static long nextBufferId;
    private readonly int id = World.AllocateIdentity(ref nextBufferId);
    private readonly World world;
    private readonly List<Command> commands = new();
    private IValues?[] values = Array.Empty<IValues?>();
    private List<Entity> pending = new();
    private List<Entity> resolved = new();
    private ulong epoch = 1;
    private ulong resolvedEpoch;
    private bool disposed;
    internal CommandBuffer(World world) => this.world = world;

    /// <summary>대기 중인 명령 수. Create도 명령 하나로 센다.</summary>
    public int Count { get { EnsureUsable(); return commands.Count; } }

    /// <summary>
    /// 엔티티 생성을 기록하고 토큰을 돌려준다. Flush 때 FIFO 위치에서 World.Create를 호출하며 Applied 1건으로 센다.
    /// 용량 소진 시 Flush가 World.Create처럼 InvalidOperationException을 던지고 대기 명령을 비운다.
    /// </summary>
    public PendingEntity Create()
    {
        EnsureUsable();
        var token = new PendingEntity(epoch, id, pending.Count);
        pending.Add(default);
        commands.Add(new Command(CreateHandler.Instance, default, token.Index));
        return token;
    }

    /// <summary>전체 핸들과 값 복사본을 기록한다. 핸들 검증은 Flush 시점에 수행한다.</summary>
    public void Set<T>(Entity entity, in T value) where T : struct
    {
        EnsureUsable();
        commands.Add(new Command(SetHandler<T>.Instance, entity, -1) { I0 = Store(value) });
    }

    /// <summary>지연 생성 엔티티에 값 설정을 기록한다. 이 버퍼의 현재 배치 토큰이 아니면 ArgumentException. 그 사이 파괴됐으면 Flush에서 건너뛴다.</summary>
    public void Set<T>(PendingEntity entity, in T value) where T : struct
    {
        int index = Accept(entity);
        commands.Add(new Command(SetHandler<T>.Instance, default, index) { I0 = Store(value) });
    }

    /// <summary>컴포넌트 제거를 기록한다. 부재 또는 무효 핸들은 Flush에서 건너뛴다.</summary>
    public void Remove<T>(Entity entity) where T : struct
    {
        EnsureUsable();
        commands.Add(new Command(RemoveHandler<T>.Instance, entity, -1));
    }

    /// <summary>지연 생성 엔티티의 컴포넌트 제거를 기록한다. 토큰 규칙은 Set(PendingEntity)와 같다. 부재는 Flush에서 건너뛴다.</summary>
    public void Remove<T>(PendingEntity entity) where T : struct
    {
        int index = Accept(entity);
        commands.Add(new Command(RemoveHandler<T>.Instance, default, index));
    }

    /// <summary>파괴를 기록한다. 중복 파괴와 무효 핸들은 Flush에서 건너뛴다.</summary>
    public void Destroy(Entity entity)
    {
        EnsureUsable();
        commands.Add(new Command(DestroyHandler.Instance, entity, -1));
    }

    /// <summary>지연 생성 엔티티의 파괴를 기록한다. 토큰 규칙은 Set(PendingEntity)와 같다. 중복 파괴는 Flush에서 건너뛴다.</summary>
    public void Destroy(PendingEntity entity)
    {
        int index = Accept(entity);
        commands.Add(new Command(DestroyHandler.Instance, default, index));
    }

    /// <summary>
    /// 직전 Flush에서 만들어진 실제 핸들. 아직 Flush 전, 다른 버퍼 토큰, Clear 뒤, 그 다음 Flush 뒤, 생성 전 예외로 중단된 경우 null.
    /// 돌려준 핸들은 이미 파괴됐을 수 있으므로 생존 여부는 World.IsAlive로 확인한다.
    /// </summary>
    public Entity? Resolve(PendingEntity entity)
    {
        EnsureUsable();
        if (entity.BufferId != id || entity.Epoch != resolvedEpoch || resolvedEpoch == 0) return null;
        if ((uint)entity.Index >= (uint)resolved.Count) return null;
        var real = resolved[entity.Index];
        return real == default ? null : real;
    }

    /// <summary>적용 없이 모든 명령과 저장한 값 참조를 해제한다. 대기 토큰과 직전 Flush 해석도 무효가 된다.</summary>
    public void Clear()
    {
        EnsureUsable();
        DiscardPending();
    }

    /// <summary>Clear와 같지만 월드 폐기 여부를 검사하지 않는다. 스케줄러가 실패한 시스템의 기록을 버릴 때 원래 예외를 가리지 않기 위해 쓴다.</summary>
    internal void DiscardPending()
    {
        if (disposed) return;
        commands.Clear();
        ClearValues();
        pending.Clear();
        resolved.Clear();
        resolvedEpoch = 0;
        epoch++;
    }

    /// <summary>FIFO로 적용 후 비운다. 무효/다른 월드 핸들과 없는 컴포넌트 제거는 Skipped. 원자적 트랜잭션은 아니다.</summary>
    public FlushReport Flush()
    {
        EnsureUsable();
        int applied = 0, skipped = 0;
        try
        {
            foreach (var command in commands)
            {
                if (command.Handler.Apply(this, in command)) applied++;
                else skipped++;
            }
            return new FlushReport(applied, skipped);
        }
        finally
        {
            commands.Clear();
            ClearValues();
            (resolved, pending) = (pending, resolved);
            pending.Clear();
            resolvedEpoch = epoch;
            epoch++;
        }
    }

    /// <summary>대기 값을 해제한다. 월드가 폐기된 뒤에도 호출할 수 있으며 반복 호출은 안전하다.</summary>
    public void Dispose()
    {
        world.EnsureOwnerThread();
        if (disposed) return;
        commands.Clear();
        ClearValues();
        pending.Clear();
        resolved.Clear();
        disposed = true;
    }

    private int Accept(PendingEntity entity)
    {
        EnsureUsable();
        if (entity.BufferId != id || entity.Epoch != epoch || (uint)entity.Index >= (uint)pending.Count)
            throw new ArgumentException("Pending entity is not from the current batch of this buffer.", nameof(entity));
        return entity.Index;
    }

    private void EnsureUsable()
    {
        world.EnsureOwnerThread();
        Guard.NotDisposed(disposed, this);
        world.EnsureUsable();
    }

    // 작업 전용 기록기는 공개 CommandBuffer를 노출하지 않고 별도 작업 하나에서만 이 경로를 쓴다.
    internal PendingEntity JobCreate()
    {
        var token = new PendingEntity(epoch, id, pending.Count);
        pending.Add(default);
        commands.Add(new Command(CreateHandler.Instance, default, token.Index));
        return token;
    }
    internal void JobSet<T>(Entity entity, in T value) where T : struct => commands.Add(new Command(SetHandler<T>.Instance, entity, -1) { I0 = Store(value) });
    internal void JobSet<T>(PendingEntity entity, in T value) where T : struct => commands.Add(new Command(SetHandler<T>.Instance, default, JobAccept(entity)) { I0 = Store(value) });
    internal void JobRemove<T>(Entity entity) where T : struct => commands.Add(new Command(RemoveHandler<T>.Instance, entity, -1));
    internal void JobRemove<T>(PendingEntity entity) where T : struct => commands.Add(new Command(RemoveHandler<T>.Instance, default, JobAccept(entity)));
    internal void JobDestroy(Entity entity) => commands.Add(new Command(DestroyHandler.Instance, entity, -1));
    internal void JobDestroy(PendingEntity entity) => commands.Add(new Command(DestroyHandler.Instance, default, JobAccept(entity)));
    private int JobAccept(PendingEntity entity)
    {
        if (entity.BufferId != id || entity.Epoch != epoch || (uint)entity.Index >= (uint)pending.Count)
            throw new ArgumentException("Pending entity is not from the current job.", nameof(entity));
        return entity.Index;
    }

    private struct Command(IHandler handler, Entity entity, int pendingIndex)
    {
        internal IHandler Handler = handler;
        internal Entity Entity = entity;
        internal int PendingIndex = pendingIndex;
        internal int I0, I1, I2, I3, I4, I5, I6, I7;
    }
    private interface IHandler { bool Apply(CommandBuffer owner, in Command command); }
    private interface IValues { void Clear(); }
    private sealed class Values<T> : IValues where T : struct
    {
        private T[] items = new T[4];
        private int count;
        internal int Add(in T value)
        {
            if (count == items.Length) Array.Resize(ref items, checked(count * 2));
            items[count] = value;
            return count++;
        }
        internal T Get(int index) => items[index];
        public void Clear() { if (System.Runtime.CompilerServices.RuntimeHelpers.IsReferenceOrContainsReferences<T>()) Array.Clear(items, 0, count); count = 0; }
    }
    private Values<T> ValuesOf<T>() where T : struct
    {
        int id = ComponentId<T>.Value;
        if (id >= values.Length) Array.Resize(ref values, Math.Max(id + 1, Math.Max(4, values.Length * 2)));
        return (Values<T>)(values[id] ??= new Values<T>());
    }
    private int Store<T>(in T value) where T : struct => ValuesOf<T>().Add(value);
    private T Value<T>(int index) where T : struct => ValuesOf<T>().Get(index);
    private void ClearValues() { foreach (var store in values) store?.Clear(); }
    private Entity Target(in Command command) => command.PendingIndex < 0 ? command.Entity : pending[command.PendingIndex];
    private sealed class CreateHandler : IHandler
    {
        internal static readonly CreateHandler Instance = new();
        public bool Apply(CommandBuffer owner, in Command command) { owner.pending[command.PendingIndex] = owner.world.Create(); return true; }
    }
    private sealed class SetHandler<T> : IHandler where T : struct
    {
        internal static readonly SetHandler<T> Instance = new();
        public bool Apply(CommandBuffer owner, in Command command)
        {
            var entity = owner.Target(in command);
            if (!owner.world.IsAlive(entity)) return false;
            owner.world.Set(entity, owner.Value<T>(command.I0));
            return true;
        }
    }
    private sealed class RemoveHandler<T> : IHandler where T : struct
    {
        internal static readonly RemoveHandler<T> Instance = new();
        public bool Apply(CommandBuffer owner, in Command command) => owner.world.Remove<T>(owner.Target(in command));
    }
    private sealed class DestroyHandler : IHandler
    {
        internal static readonly DestroyHandler Instance = new();
        public bool Apply(CommandBuffer owner, in Command command) => owner.world.Destroy(owner.Target(in command));
    }
}
