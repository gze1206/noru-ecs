namespace Noru.Ecs;

/// <summary>시스템 한 번 실행에 넘기는 값. 필드가 늘어도 ISystem 시그니처는 바뀌지 않게 하는 묶음이다.</summary>
public readonly struct SystemContext
{
    /// <summary>시스템 단위 테스트처럼 스케줄러 밖에서 직접 만들 때 쓴다. world/commands가 null이면 ArgumentNullException.</summary>
    public SystemContext(World world, CommandBuffer commands, float deltaTime)
    {
        Guard.NotNull(world, nameof(world));
        Guard.NotNull(commands, nameof(commands));
        World = world;
        Commands = commands;
        DeltaTime = deltaTime;
    }

    /// <summary>시스템이 읽고 쓰는 월드.</summary>
    public World World { get; }

    /// <summary>스케줄러가 소유한 버퍼. 시스템이 끝날 때마다 스케줄러가 Flush한다.</summary>
    public CommandBuffer Commands { get; }

    /// <summary>이번 Update에 넘긴 경과 시간(초). 스케줄러는 유한한 0 이상 값만 넘긴다.</summary>
    public float DeltaTime { get; }
}

/// <summary>사용자 시스템. 스케줄러가 등록 순서대로 한 프레임에 한 번씩 호출한다.</summary>
public interface ISystem
{
    /// <summary>한 프레임 분량을 실행한다. 예외를 던지면 그 프레임의 남은 시스템은 실행하지 않는다.</summary>
    void Update(SystemContext context);
}

/// <summary>
/// 한 월드의 시스템을 등록 순서대로 실행하는 단일 스레드 스케줄러. 시스템이 정상 종료할 때마다 소유 CommandBuffer를 Flush해
/// 다음 시스템이 앞 시스템의 구조 변경을 보게 한다. 호출자가 Dispose해야 하며 월드는 폐기하지 않는다.
/// </summary>
public sealed class Scheduler : IDisposable
{
    private readonly World world;
    private readonly CommandBuffer commands;
    private readonly List<ISystem> systems = new();
    private bool running;
    private bool disposed;

    /// <summary>world에 귀속된 버퍼를 하나 만든다. null이면 ArgumentNullException, 폐기된 월드면 ObjectDisposedException.</summary>
    public Scheduler(World world)
    {
        Guard.NotNull(world, nameof(world));
        this.world = world;
        commands = world.CreateCommandBuffer();
    }

    /// <summary>등록된 시스템 수. 같은 인스턴스를 여러 번 등록하면 각각 센다.</summary>
    public int Count { get { EnsureNotDisposed(); return systems.Count; } }

    /// <summary>시스템을 맨 뒤에 등록한다. null이면 ArgumentNullException, Update 실행 중이면 InvalidOperationException.</summary>
    public void Add(ISystem system)
    {
        EnsureIdle();
        Guard.NotNull(system, nameof(system));
        systems.Add(system);
    }

    /// <summary>대리자를 시스템으로 감싸 맨 뒤에 등록한다. 규칙은 Add(ISystem)과 같다.</summary>
    public void Add(Action<SystemContext> update)
    {
        EnsureIdle();
        Guard.NotNull(update, nameof(update));
        systems.Add(new DelegateSystem(update));
    }

    /// <summary>
    /// 한 프레임을 실행한다. 먼저 World.AdvanceEvents로 이벤트 프레임을 넘긴 뒤 시스템을 등록 순서대로 호출하고, 각 시스템이 정상 종료하면 버퍼를 Flush한다. 시스템이 던지면 그 시스템이 버퍼에 남긴 대기 명령은 버리고(적용하지 않음)
    /// 같은 예외 인스턴스를 그대로 전파하며 남은 시스템은 실행하지 않는다. 시스템이 이미 월드에 직접 한 변경은 되돌리지 않는다.
    /// Flush가 던지면(예: 최대 용량 소진) 그 예외를 전파하고 남은 시스템을 건너뛴다. 어느 경우든 스케줄러는 계속 쓸 수 있고 다음
    /// Update는 첫 시스템부터 다시 돈다. deltaTime이 NaN/무한/음수면 아무것도 실행하지 않고 ArgumentOutOfRangeException.
    /// 실행 중 재호출은 InvalidOperationException.
    /// </summary>
    public void Update(float deltaTime)
    {
        EnsureIdle();
        world.EnsureUsable();
        if (!float.IsFinite(deltaTime) || deltaTime < 0) throw new ArgumentOutOfRangeException(nameof(deltaTime));
        running = true;
        try
        {
            world.AdvanceEvents();
            var context = new SystemContext(world, commands, deltaTime);
            for (int i = 0; i < systems.Count; i++)
            {
                try { systems[i].Update(context); }
                catch
                {
                    commands.DiscardPending();
                    throw;
                }
                commands.Flush();
            }
        }
        finally
        {
            running = false;
        }
    }

    /// <summary>소유 버퍼를 해제한다. 반복 호출은 안전하다. Update 실행 중이면 InvalidOperationException.</summary>
    public void Dispose()
    {
        world.EnsureOwnerThread();
        if (disposed) return;
        if (running) throw new InvalidOperationException("Scheduler cannot be disposed while Update is running.");
        disposed = true;
        commands.Dispose();
        systems.Clear();
    }

    private void EnsureNotDisposed()
    {
        world.EnsureOwnerThread();
        Guard.NotDisposed(disposed, this);
    }

    private void EnsureIdle()
    {
        EnsureNotDisposed();
        if (running) throw new InvalidOperationException("Scheduler is already running Update.");
    }

    private sealed class DelegateSystem(Action<SystemContext> update) : ISystem
    {
        public void Update(SystemContext context) => update(context);
    }
}
