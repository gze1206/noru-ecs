namespace PresentationEcs;

/// <summary>월드에 귀속된 세대 핸들. 기본값은 유효하지 않다.</summary>
/// <param name="WorldId">소유 월드 식별자.</param>
/// <param name="Index">슬롯 번호.</param>
/// <param name="Generation">슬롯 세대.</param>
public readonly record struct Entity(Guid WorldId, int Index, uint Generation);

/// <summary>성공한 명령과 건너뛴 명령 수.</summary>
/// <param name="Applied">적용된 명령 수. 동일 값 Set도 포함한다.</param>
/// <param name="Skipped">무효 핸들 또는 없는 컴포넌트 Remove 수.</param>
public readonly record struct FlushReport(int Applied, int Skipped);

/// <summary>고정 용량 단일 스레드 월드. 동시 접근과 성능 보장은 제공하지 않는다.</summary>
public sealed class World : IDisposable
{
    private readonly Guid id = Guid.NewGuid();
    private readonly uint maxGeneration;
    private readonly uint[] generations;
    private readonly bool[] alive;
    private readonly Stack<int> free;
    private readonly Dictionary<Type, IStore> stores = new();
    private int count;
    private bool disposed;

    /// <summary>1~1,000,000 슬롯을 예약한다. maxGeneration은 1 이상이며 도달한 슬롯은 파괴 후 영구 은퇴한다.</summary>
    public World(int capacity = 1024, uint maxGeneration = uint.MaxValue)
    {
        if (capacity is < 1 or > 1_000_000) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (maxGeneration == 0) throw new ArgumentOutOfRangeException(nameof(maxGeneration));
        this.maxGeneration = maxGeneration;
        generations = new uint[capacity];
        Array.Fill(generations, 1u);
        alive = new bool[capacity];
        free = new Stack<int>(capacity);
        for (int i = capacity - 1; i >= 0; i--) free.Push(i);
    }

    /// <summary>살아 있는 엔티티 수.</summary>
    public int Count { get { EnsureUsable(); return count; } }

    /// <summary>빈 슬롯을 생성한다. 용량 소진 시 InvalidOperationException.</summary>
    public Entity Create()
    {
        EnsureUsable();
        if (!free.TryPop(out int index)) throw new InvalidOperationException("No reusable entity slots remain.");
        alive[index] = true;
        count++;
        return new Entity(id, index, generations[index]);
    }

    /// <summary>현재 월드에 살아 있는 동일 세대 핸들인지 확인한다.</summary>
    public bool IsAlive(Entity entity)
    {
        EnsureUsable();
        return entity.WorldId == id && (uint)entity.Index < (uint)alive.Length
            && alive[entity.Index] && generations[entity.Index] == entity.Generation;
    }

    /// <summary>파괴와 컴포넌트 제거. 무효 핸들이면 false.</summary>
    public bool Destroy(Entity entity)
    {
        if (!IsAlive(entity)) return false;
        int index = entity.Index;
        foreach (var store in stores.Values) store.Remove(index);
        alive[index] = false;
        count--;
        if (generations[index] < maxGeneration)
        {
            generations[index]++;
            free.Push(index);
        }
        return true;
    }

    /// <summary>값을 복사해 추가 또는 교체한다. 무효 핸들이면 ArgumentException.</summary>
    public void Set<T>(Entity entity, in T value) where T : unmanaged
    {
        if (!IsAlive(entity)) throw new ArgumentException("Entity is not alive in this world.", nameof(entity));
        if (!stores.TryGetValue(typeof(T), out var raw))
        {
            raw = new Store<T>(alive.Length);
            stores.Add(typeof(T), raw);
        }
        var store = (Store<T>)raw;
        store.Values[entity.Index] = value;
        store.Present[entity.Index] = true;
    }

    /// <summary>값 복사 조회. 무효 핸들 또는 컴포넌트 부재 시 false와 기본값.</summary>
    public bool TryGet<T>(Entity entity, out T value) where T : unmanaged
    {
        value = default;
        if (!IsAlive(entity) || !stores.TryGetValue(typeof(T), out var raw)) return false;
        var store = (Store<T>)raw;
        if (!store.Present[entity.Index]) return false;
        value = store.Values[entity.Index];
        return true;
    }

    /// <summary>컴포넌트를 제거한다. 무효 핸들 또는 부재 시 false.</summary>
    public bool Remove<T>(Entity entity) where T : unmanaged
    {
        if (!IsAlive(entity) || !stores.TryGetValue(typeof(T), out var raw)) return false;
        return raw.Remove(entity.Index);
    }

    /// <summary>슬롯 오름차순 핸들 배열 스냅샷. 이후 생존 여부는 호출자가 재검증해야 한다.</summary>
    public Entity[] Query<T>() where T : unmanaged
    {
        EnsureUsable();
        if (!stores.TryGetValue(typeof(T), out var raw)) return Array.Empty<Entity>();
        var store = (Store<T>)raw;
        var result = new List<Entity>();
        for (int i = 0; i < alive.Length; i++)
            if (alive[i] && store.Present[i]) result.Add(new Entity(id, i, generations[i]));
        return result.ToArray();
    }

    /// <summary>매칭 총수를 반환하며 destination 길이까지 슬롯순 핸들을 복사한다. 부족하면 prefix만 기록한다. 나머지 원소는 유지한다.</summary>
    public int CopyQuery<T>(Span<Entity> destination) where T : unmanaged
    {
        EnsureUsable();
        if (!stores.TryGetValue(typeof(T), out var raw)) return 0;
        var store = (Store<T>)raw;
        int matched = 0;
        for (int i = 0; i < alive.Length; i++)
        {
            if (!alive[i] || !store.Present[i]) continue;
            if (matched < destination.Length) destination[matched] = new Entity(id, i, generations[i]);
            matched++;
        }
        return matched;
    }

    /// <summary>두 컴포넌트를 모두 가진 슬롯순 핸들 배열 스냅샷. 동일 타입은 단일 타입과 같다.</summary>
    public Entity[] Query<T1, T2>() where T1 : unmanaged where T2 : unmanaged
    {
        EnsureUsable();
        if (!stores.TryGetValue(typeof(T1), out var first) || !stores.TryGetValue(typeof(T2), out var second))
            return Array.Empty<Entity>();
        var a = (Store<T1>)first;
        var b = (Store<T2>)second;
        var result = new List<Entity>();
        for (int i = 0; i < alive.Length; i++)
            if (alive[i] && a.Present[i] && b.Present[i]) result.Add(new Entity(id, i, generations[i]));
        return result.ToArray();
    }
    /// <summary>이 월드에만 적용하는 독립 FIFO 버퍼를 만든다. 호출자가 Dispose해야 한다.</summary>
    public CommandBuffer CreateCommandBuffer() { EnsureUsable(); return new CommandBuffer(this); }

    /// <summary>저장 값을 해제한다. 반복 호출은 안전하다. 이후 모든 월드 연산은 실패한다.</summary>
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        stores.Clear();
        free.Clear();
        Array.Clear(alive);
        Array.Clear(generations);
        count = 0;
    }

    internal void EnsureUsable() => ObjectDisposedException.ThrowIf(disposed, this);

    private interface IStore { bool Remove(int index); }
    private sealed class Store<T>(int capacity) : IStore where T : unmanaged
    {
        internal readonly T[] Values = new T[capacity];
        internal readonly bool[] Present = new bool[capacity];
        public bool Remove(int index)
        {
            if (!Present[index]) return false;
            Present[index] = false;
            Values[index] = default;
            return true;
        }
    }
}
