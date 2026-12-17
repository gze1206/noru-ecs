namespace Noru.Ecs;

/// <summary>각 작업 번호를 정확히 한 번 실행하고 모든 작업이 끝난 뒤 반환하는 동기 실행기다.</summary>
public interface IParallelExecutor
{
    /// <summary>작업 번호 0부터 count 미만까지 실행한다. 예외가 나도 모든 작업을 종료한 뒤 전파한다.</summary>
    void Execute(int count, Action<int> work);
}

/// <summary>작업을 호출 스레드에서 번호 순서로 실행한다.</summary>
public sealed class SequentialParallelExecutor : IParallelExecutor
{
    /// <summary>공유 순차 실행기다.</summary>
    public static SequentialParallelExecutor Instance { get; } = new();
    private SequentialParallelExecutor() { }
    /// <inheritdoc />
    public void Execute(int count, Action<int> work) { for (int i = 0; i < count; i++) work(i); }
}

/// <summary>한 청크에서 실행할 작업이다.</summary>
public delegate void ParallelJob<T>(ParallelChunk<T> chunk) where T : struct;

/// <summary>작업 하나에만 유효한 청크와 읽기 조회, 작업 전용 명령 기록기다.</summary>
public readonly ref struct ParallelChunk<T> where T : struct
{
    private readonly World world;
    private readonly Chunk chunk;
    private readonly CommandBuffer commands;
    private readonly Span<T> items;
    internal ParallelChunk(World world, Chunk chunk, CommandBuffer commands) { this.world = world; this.chunk = chunk; this.commands = commands; items = ((T[])chunk.Columns[chunk.Archetype.Column(ComponentId<T>.Value)]).AsSpan(0, chunk.Count); }
    /// <summary>현재 청크의 포함 컴포넌트 열이다.</summary>
    public Span<T> Items => items;
    /// <summary>청크의 해당 행에 있는 엔티티 핸들이다.</summary>
    public Entity EntityAt(int row) { if ((uint)row >= (uint)chunk.Count) throw new ArgumentOutOfRangeException(nameof(row)); var e = chunk.Entities[row]; return new Entity(world.Id, e.Index, e.Generation); }
    /// <summary>핸들의 생존 여부를 조회한다.</summary>
    public bool IsAlive(Entity entity) => world.JobIsAlive(entity);
    /// <summary>컴포넌트 보유 여부를 조회한다.</summary>
    public bool Has<TValue>(Entity entity) where TValue : struct => world.JobHas<TValue>(entity);
    /// <summary>포함 타입이 아닌 컴포넌트를 복사해 조회한다.</summary>
    public bool TryGet<TValue>(Entity entity, out TValue value) where TValue : struct
    {
        if (typeof(TValue) == typeof(T)) throw new InvalidOperationException("The included component can be modified by another job.");
        return world.JobTryGet(entity, out value);
    }
    /// <summary>작업 순서로 적용할 엔티티 생성을 기록한다.</summary>
    public PendingEntity Create() => commands.JobCreate();
    /// <summary>작업 순서로 적용할 값 설정을 기록한다.</summary>
    public void Set<TValue>(Entity entity, in TValue value) where TValue : struct => commands.JobSet(entity, value);
    /// <summary>작업에서 생성할 엔티티에 값 설정을 기록한다.</summary>
    public void Set<TValue>(PendingEntity entity, in TValue value) where TValue : struct => commands.JobSet(entity, value);
    /// <summary>작업 순서로 적용할 컴포넌트 제거를 기록한다.</summary>
    public void Remove<TValue>(Entity entity) where TValue : struct => commands.JobRemove<TValue>(entity);
    /// <summary>작업에서 생성할 엔티티의 컴포넌트 제거를 기록한다.</summary>
    public void Remove<TValue>(PendingEntity entity) where TValue : struct => commands.JobRemove<TValue>(entity);
    /// <summary>작업 순서로 적용할 엔티티 파괴를 기록한다.</summary>
    public void Destroy(Entity entity) => commands.JobDestroy(entity);
    /// <summary>작업에서 생성할 엔티티의 파괴를 기록한다.</summary>
    public void Destroy(PendingEntity entity) => commands.JobDestroy(entity);
}

public sealed partial class World
{
    private readonly Dictionary<Type, object> parallelRunners = new();

    /// <summary>일치 청크를 구조 변경 없이 실행하고 작업 번호 순서로 기록을 적용한다. 실행기는 반환 전 모든 작업을 완료해야 한다.</summary>
    public void ParallelEach<T>(ParallelJob<T> job, IParallelExecutor? executor = null) where T : struct
    {
        EnsureUsable();
        if (job == null) throw new ArgumentNullException(nameof(job));
        if (!parallelRunners.TryGetValue(typeof(T), out var saved)) parallelRunners.Add(typeof(T), saved = new ParallelRunner<T>(this));
        var runner = (ParallelRunner<T>)saved;
        var cache = CacheOf<T>();
        cache.Refresh(archetypes);
        runner.Prepare(cache, job);
        parallelActive = true;
        try { (executor ?? SequentialParallelExecutor.Instance).Execute(runner.Count, runner.Run); runner.CheckCompleted(); }
        catch { runner.Discard(); throw; }
        finally { parallelActive = false; }
        runner.Flush();
    }

    internal bool JobIsAlive(Entity entity) => entity.WorldId == id && (uint)entity.Index < (uint)locations.Length && locations[entity.Index].Chunk != null && locations[entity.Index].Generation == entity.Generation;
    internal bool JobHas<T>(Entity entity) where T : struct => JobIsAlive(entity) && ColumnLookup.Of(locations[entity.Index].Chunk!.ColumnOf, ComponentId<T>.Value) >= 0;
    internal bool JobTryGet<T>(Entity entity, out T value) where T : struct
    {
        value = default;
        if (!JobIsAlive(entity)) return false;
        var location = locations[entity.Index];
        int column = ColumnLookup.Of(location.Chunk!.ColumnOf, ComponentId<T>.Value);
        if (column < 0) return false;
        value = ((T[])location.Chunk.Columns[column])[location.Row];
        return true;
    }

    private sealed class ParallelRunner<T> where T : struct
    {
        private readonly World world;
        private Chunk[] chunks = Array.Empty<Chunk>();
        private CommandBuffer[] buffers = Array.Empty<CommandBuffer>();
        private int[] called = Array.Empty<int>();
        private ParallelJob<T>? job;
        internal int Count { get; private set; }
        internal readonly Action<int> Run;
        internal ParallelRunner(World world) { this.world = world; Run = Execute; }
        internal void Prepare(QueryCache cache, ParallelJob<T> operation)
        {
            int needed = 0;
            for (int i = 0; i < cache.Count; i++) needed = checked(needed + cache.Matches[i].ChunkCount);
            if (chunks.Length < needed) { Array.Resize(ref chunks, needed); Array.Resize(ref buffers, needed); Array.Resize(ref called, needed); }
            Count = needed; job = operation;
            int at = 0;
            for (int i = 0; i < cache.Count; i++)
                for (int j = 0; j < cache.Matches[i].ChunkCount; j++)
                {
                    chunks[at] = cache.Matches[i].Chunks[j]!;
                    buffers[at] ??= new CommandBuffer(world);
                    called[at++] = 0;
                }
        }
        private void Execute(int index)
        {
            if ((uint)index >= (uint)Count || Interlocked.Exchange(ref called[index], 1) != 0) throw new InvalidOperationException("Executor invoked an invalid or duplicate job.");
            job!(new ParallelChunk<T>(world, chunks[index], buffers[index]));
            Volatile.Write(ref called[index], 2);
        }
        internal void CheckCompleted() { for (int i = 0; i < Count; i++) if (Volatile.Read(ref called[i]) != 2) throw new InvalidOperationException("Executor did not complete every job."); }
        internal void Discard() { for (int i = 0; i < Count; i++) buffers[i].DiscardPending(); Array.Clear(chunks, 0, Count); job = null; }
        internal void Flush()
        {
            try { for (int i = 0; i < Count; i++) buffers[i].Flush(); }
            finally { Discard(); }
        }
    }
}
