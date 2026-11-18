namespace PresentationEcs;

/// <summary>월드 귀속 FIFO 명령 버퍼. 단일 스레드 전용이며 지연 생성과 콜백은 지원하지 않는다.</summary>
public sealed class CommandBuffer : IDisposable
{
    private readonly World world;
    private readonly List<ICommand> commands = new();
    private bool disposed;
    internal CommandBuffer(World world) => this.world = world;

    /// <summary>대기 중인 명령 수.</summary>
    public int Count { get { EnsureUsable(); return commands.Count; } }

    /// <summary>전체 핸들과 값 복사본을 기록한다. 핸들 검증은 Flush 시점에 수행한다.</summary>
    public void Set<T>(Entity entity, in T value) where T : unmanaged
    {
        EnsureUsable();
        commands.Add(new SetCommand<T>(entity, value));
    }

    /// <summary>컴포넌트 제거를 기록한다. 부재 또는 무효 핸들은 Flush에서 건너뛴다.</summary>
    public void Remove<T>(Entity entity) where T : unmanaged
    {
        EnsureUsable();
        commands.Add(new RemoveCommand<T>(entity));
    }

    /// <summary>파괴를 기록한다. 중복 파괴와 무효 핸들은 Flush에서 건너뛴다.</summary>
    public void Destroy(Entity entity)
    {
        EnsureUsable();
        commands.Add(new DestroyCommand(entity));
    }

    /// <summary>적용 없이 모든 명령과 저장한 값 참조를 해제한다.</summary>
    public void Clear() { EnsureUsable(); commands.Clear(); }

    /// <summary>FIFO로 적용 후 비운다. 무효/다른 월드 핸들과 없는 컴포넌트 제거는 Skipped. 원자적 트랜잭션은 아니다.</summary>
    public FlushReport Flush()
    {
        EnsureUsable();
        int applied = 0, skipped = 0;
        try
        {
            foreach (var command in commands)
            {
                if (command.Apply(world)) applied++;
                else skipped++;
            }
            return new FlushReport(applied, skipped);
        }
        finally { commands.Clear(); }
    }

    /// <summary>대기 값을 해제한다. 월드가 폐기된 뒤에도 호출할 수 있으며 반복 호출은 안전하다.</summary>
    public void Dispose()
    {
        if (disposed) return;
        commands.Clear();
        disposed = true;
    }

    private void EnsureUsable()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        world.EnsureUsable();
    }

    private interface ICommand { bool Apply(World world); }
    private sealed class SetCommand<T>(Entity entity, T value) : ICommand where T : unmanaged
    {
        public bool Apply(World world)
        {
            if (!world.IsAlive(entity)) return false;
            world.Set(entity, value);
            return true;
        }
    }
    private sealed class RemoveCommand<T>(Entity entity) : ICommand where T : unmanaged
    {
        public bool Apply(World world) => world.Remove<T>(entity);
    }
    private sealed class DestroyCommand(Entity entity) : ICommand
    {
        public bool Apply(World world) => world.Destroy(entity);
    }
}
