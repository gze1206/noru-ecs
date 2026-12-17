using System.Runtime.CompilerServices;

namespace Noru.Ecs;

/// <summary>월드에 귀속된 세대 핸들. 기본값은 유효하지 않다.</summary>
/// <param name="WorldId">소유 월드 식별자.</param>
/// <param name="Index">슬롯 번호.</param>
/// <param name="Generation">슬롯 세대.</param>
public readonly record struct Entity(int WorldId, int Index, uint Generation);

/// <summary>성공한 명령과 건너뛴 명령 수.</summary>
/// <param name="Applied">적용된 명령 수. 동일 값 Set도 포함한다.</param>
/// <param name="Skipped">무효 핸들 또는 없는 컴포넌트 Remove 수.</param>
public readonly record struct FlushReport(int Applied, int Skipped);

/// <summary>
/// 성장형 용량 단일 스레드 월드. 동시 접근과 성능 보장은 제공하지 않는다.
/// 컴포넌트는 아키타입(같은 컴포넌트 집합) 청크에 저장한다. 컴포넌트를 추가하거나 제거하면 엔티티가 다른 아키타입으로 복사 이동한다.
/// </summary>
public sealed partial class World : IDisposable
{
    /// <summary>생성자가 허용하는 capacity/maxCapacity 상한.</summary>
    private const int CapacityLimit = 1_000_000;
    /// <summary>
    /// 청크 하나의 목표 크기(바이트). 행 수 = 이 값 / (컴포넌트 크기 합 + 엔티티 핸들 8바이트)이다.
    /// 측정으로 정했다(docs/perf/step-3-archetype-2026-11-24.md "청크 크기").
    /// </summary>
    internal const int DefaultChunkBytes = 16 * 1024;
    /// <summary>
    /// 아키타입의 첫 청크 행 수. 청크마다 두 배로 늘어 전체 청크 행 수에서 멈춘다(엔티티가 적은 아키타입의 낭비를 줄인다).
    /// 측정: 32 대비 아키타입이 많고 엔티티가 적은 월드의 메모리가 최대 37% 줄고 순회 차이는 잡음 범위였다.
    /// </summary>
    internal const int DefaultFirstChunkRows = 8;
    private static long nextWorldId;
    private readonly int id = AllocateIdentity(ref nextWorldId);
    private readonly uint maxGeneration;
    private readonly int maxCapacity;
    private readonly int chunkBytes;
    private readonly int firstChunkRows;
    // 슬롯 → (청크, 행, 세대). Chunk가 null이면 빈 슬롯이다.
    private EntityLocation[] locations;
    private readonly Stack<int> free;
    // 아키타입 목록(번호 = 위치). 지우지 않는다. 0번은 컴포넌트 없는 아키타입이며 Create가 엔티티를 여기에 둔다.
    private readonly List<Archetype> archetypes = new();
    private readonly Dictionary<ArchetypeKey, Archetype> archetypeByKey = new();
    private Archetype emptyArchetype;
    // 쿼리·Spawn 조합 번호(QueryKey, SpawnKey)로 직접 인덱싱하는 캐시.
    private QueryCache?[] queryCaches = new QueryCache?[8];
    private SpawnPlan?[] spawnPlans = new SpawnPlan?[8];
    // 슬롯순 스냅샷(Query/CopyQuery/QueryEntities)용 비트 집합. 길이는 용량/64이고 쓰고 나면 0으로 되돌린다.
    private ulong[] slotBits;
    // 구조 변경(Create, Spawn, Destroy, 새 컴포넌트 추가, Remove, Dispose)마다 증가한다. 순회자가 시작 값과 비교해 순회 중 구조 변경을 잡는다.
    private int structureVersion;
    private readonly Dictionary<Type, object> resources = new();
    private readonly Dictionary<Type, IEventQueue> events = new();
    private int count;
    private bool disposed;
    private int ownerThreadId = Environment.CurrentManagedThreadId;
    private volatile bool parallelActive;

    /// <summary>
    /// 초기 슬롯 capacity(1~1,000,000)를 예약한다. 빈 슬롯이 없을 때 Create는 용량을 두 배(최대 maxCapacity)로 늘린다.
    /// maxCapacity는 capacity 이상 1,000,000 이하이며, capacity와 같으면 고정 용량이다. 범위를 벗어나면 ArgumentOutOfRangeException.
    /// maxGeneration은 1 이상이며 도달한 슬롯은 파괴 후 영구 은퇴한다.
    /// </summary>
    public World(int capacity = 1024, uint maxGeneration = uint.MaxValue, int maxCapacity = CapacityLimit)
        : this(capacity, maxGeneration, maxCapacity, DefaultChunkBytes, DefaultFirstChunkRows) { }

    /// <summary>벤치 전용: 청크 크기와 첫 청크 행 수(0 이하면 처음부터 전체 크기)를 바꿔 잰다.</summary>
    internal World(int capacity, uint maxGeneration, int maxCapacity, int chunkBytes, int firstChunkRows)
    {
        if (capacity is < 1 or > CapacityLimit) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (maxGeneration == 0) throw new ArgumentOutOfRangeException(nameof(maxGeneration));
        if (maxCapacity < capacity || maxCapacity > CapacityLimit) throw new ArgumentOutOfRangeException(nameof(maxCapacity));
        if (chunkBytes < 1) throw new ArgumentOutOfRangeException(nameof(chunkBytes));
        this.maxGeneration = maxGeneration;
        this.maxCapacity = maxCapacity;
        this.chunkBytes = chunkBytes;
        this.firstChunkRows = firstChunkRows;
        locations = new EntityLocation[capacity];
        for (int i = 0; i < capacity; i++) locations[i].Generation = 1;
        slotBits = new ulong[BitWords(capacity)];
        free = new Stack<int>(capacity);
        for (int i = capacity - 1; i >= 0; i--) free.Push(i);
        emptyArchetype = GetOrCreateArchetype(Array.Empty<ColumnType>());
    }

    /// <summary>살아 있는 엔티티 수.</summary>
    public int Count { get { EnsureUsable(); return count; } }

    /// <summary>현재 할당된 슬롯 수. 처음에는 생성자의 capacity이고 성장할 때만 늘며 줄지 않는다. 슬롯순 query 버퍼 크기의 상한이다.</summary>
    public int Capacity { get { EnsureUsable(); return locations.Length; } }

    /// <summary>소유 스레드에서 호출해 월드와 그 버퍼·스케줄러의 소유권을 지정한 관리 스레드로 넘긴다. 관리 스레드 ID는 스레드 종료 뒤 재사용될 수 있다.</summary>
    public void TransferOwnership(int managedThreadId)
    {
        EnsureUsable();
        if (managedThreadId <= 0) throw new ArgumentOutOfRangeException(nameof(managedThreadId));
        ownerThreadId = managedThreadId;
    }

    /// <summary>
    /// 컴포넌트 없는 엔티티를 생성한다. 빈 슬롯이 없으면 용량을 min(2배, maxCapacity)로 늘린 뒤 생성한다. 성장은 기존 핸들, 컴포넌트 값,
    /// Get이 돌려준 ref를 무효화하지 않는다. 이미 maxCapacity이고 남은 슬롯(은퇴 제외)이 없으면 상태를 바꾸지 않고 InvalidOperationException.
    /// 컴포넌트를 함께 줄 때는 Spawn이 낫다(Create 뒤 Set마다 아키타입 이동이 일어난다).
    /// </summary>
    public Entity Create()
    {
        EnsureUsable();
        int index = AllocateSlot();
        try
        {
            var chunk = emptyArchetype.Append(new EntityRef(index, locations[index].Generation), out int row);
            return Commit(index, chunk, row);
        }
        catch
        {
            free.Push(index);
            throw;
        }
    }

    /// <summary>현재 월드에 살아 있는 동일 세대 핸들인지 확인한다.</summary>
    public bool IsAlive(Entity entity)
    {
        EnsureUsable();
        if (entity.WorldId != id || (uint)entity.Index >= (uint)locations.Length) return false;
        ref var location = ref locations[entity.Index];
        return location.Chunk != null && location.Generation == entity.Generation;
    }

    /// <summary>파괴와 컴포넌트 제거. 무효 핸들이면 false.</summary>
    public bool Destroy(Entity entity)
    {
        if (!IsAlive(entity)) return false;
        int index = entity.Index;
        ref var location = ref locations[index];
        RemoveRow(location.Chunk!, location.Row);
        location.Chunk = null;
        location.Row = 0;
        count--;
        structureVersion++;
        if (location.Generation < maxGeneration)
        {
            location.Generation++;
            free.Push(index);
        }
        return true;
    }

    /// <summary>
    /// 값을 복사해 추가 또는 교체한다. 무효 핸들이면 ArgumentException.
    /// 없던 컴포넌트를 추가하면 엔티티가 다른 아키타입으로 이동한다(구조 변경). 이미 있던 컴포넌트는 그 자리에서 바꾼다(구조 변경 아님).
    /// </summary>
    public void Set<T>(Entity entity, in T value) where T : struct
    {
        if (!IsAlive(entity)) throw InvalidEntity(entity);
        ref var location = ref locations[entity.Index];
        var chunk = location.Chunk!;
        int componentId = ComponentId<T>.Value;
        int column = ColumnLookup.Of(chunk.ColumnOf, componentId);
        if (column >= 0)
        {
            ((T[])chunk.Columns[column])[location.Row] = value;
            return;
        }
        // value가 이동으로 바뀌는 저장 칸을 가리킬 수 없지만(출발 아키타입에는 T가 없다) 먼저 복사해 둔다.
        T copy = value;
        var archetype = chunk.Archetype;
        var edges = archetype.AddEdges;
        var transition = ((uint)componentId < (uint)edges.Length ? edges[componentId] : null) ?? CreateAddEdge(archetype, ComponentId<T>.Type);
        var target = Move(entity.Index, ref location, transition);
        ((T[])target.Columns[transition.Target.ColumnOf[componentId]])[location.Row] = copy;
        structureVersion++;
    }

    /// <summary>값 복사 조회. 무효 핸들 또는 컴포넌트 부재 시 false와 기본값.</summary>
    public bool TryGet<T>(Entity entity, out T value) where T : struct
    {
        value = default;
        if (!IsAlive(entity)) return false;
        ref var location = ref locations[entity.Index];
        var chunk = location.Chunk!;
        int column = ColumnLookup.Of(chunk.ColumnOf, ComponentId<T>.Value);
        if (column < 0) return false;
        value = ((T[])chunk.Columns[column])[location.Row];
        return true;
    }

    /// <summary>컴포넌트 보유 여부. 무효/다른 월드 핸들 또는 부재 시 false.</summary>
    public bool Has<T>(Entity entity) where T : struct
    {
        if (!IsAlive(entity)) return false;
        return ColumnLookup.Of(locations[entity.Index].Chunk!.ColumnOf, ComponentId<T>.Value) >= 0;
    }

    /// <summary>
    /// 저장 값을 복사 없이 by-ref로 돌려준다. 무효/다른 월드 핸들이면 ArgumentException(Set과 같음),
    /// 컴포넌트 부재 시 KeyNotFoundException. 실패 시 다른 엔티티 슬롯을 가리키는 ref는 절대 돌려주지 않는다.
    /// </summary>
    /// <remarks>
    /// 반환 ref는 엔티티가 지금 있는 아키타입 청크의 행을 직접 가리킨다. 청크는 옮기거나 다시 할당하지 않으므로 엔티티 생성(Create, Spawn,
    /// Flush 중 생성)과 용량 성장, 이미 있는 컴포넌트의 Set(덮어쓰기)으로는 ref가 끊기지 않는다. 그 밖의 구조 변경, 곧 어느 엔티티든
    /// 새 컴포넌트를 추가하는 Set, Remove, Destroy, 그 변경을 담은 CommandBuffer.Flush, RestoreWorldImage, World.Dispose 뒤에는 무효일 수 있다.
    /// 그 엔티티가 다른 아키타입으로 옮겨 가거나, 같은 아키타입의 다른 엔티티가 빠지면서 마지막 행이 빈자리로 옮겨 오기 때문이다.
    /// 무효가 된 ref에 쓰면 오류 없이 다른 엔티티 값이나 비어 있는 행을 바꾼다(메모리 안전성은 깨지지 않는다). 구조 변경 뒤에는 Get으로 다시 얻고,
    /// 구조 변경을 넘겨 ref를 보관하지 말고 반복 한 번 안에서만 쓴다.
    /// </remarks>
    public ref T Get<T>(Entity entity) where T : struct
    {
        if (!IsAlive(entity)) throw InvalidEntity(entity);
        ref var location = ref locations[entity.Index];
        var chunk = location.Chunk!;
        int column = ColumnLookup.Of(chunk.ColumnOf, ComponentId<T>.Value);
        if (column < 0) ThrowMissing<T>();
        return ref ((T[])chunk.Columns[column])[location.Row];
    }

    /// <summary>컴포넌트를 제거한다. 무효 핸들 또는 부재 시 false. 제거하면 엔티티가 다른 아키타입으로 이동한다(구조 변경).</summary>
    public bool Remove<T>(Entity entity) where T : struct
    {
        if (!IsAlive(entity)) return false;
        ref var location = ref locations[entity.Index];
        var archetype = location.Chunk!.Archetype;
        int componentId = ComponentId<T>.Value;
        if (!archetype.Has(componentId)) return false;
        var edges = archetype.RemoveEdges;
        var transition = ((uint)componentId < (uint)edges.Length ? edges[componentId] : null) ?? CreateRemoveEdge(archetype, componentId);
        Move(entity.Index, ref location, transition);
        structureVersion++;
        return true;
    }

    /// <summary>슬롯 오름차순 핸들 배열 스냅샷. 이후 생존 여부는 호출자가 재검증해야 한다.</summary>
    public Entity[] Query<T>() where T : struct
    {
        EnsureUsable();
        return Snapshot(CacheOf<T>());
    }

    /// <summary>매칭 총수를 반환하며 destination 길이까지 슬롯순 핸들을 복사한다. 부족하면 prefix만 기록한다. 나머지 원소는 유지한다.</summary>
    public int CopyQuery<T>(Span<Entity> destination) where T : struct
    {
        EnsureUsable();
        return CopySorted(CacheOf<T>(), destination);
    }

    /// <summary>두 컴포넌트를 모두 가진 슬롯순 핸들 배열 스냅샷. 동일 타입은 단일 타입과 같다.</summary>
    public Entity[] Query<T1, T2>() where T1 : struct where T2 : struct
    {
        EnsureUsable();
        return Snapshot(CacheOf<T1, T2>());
    }

    /// <summary>두 컴포넌트 교집합 매칭 총수를 반환하며 CopyQuery&lt;T&gt;와 같은 prefix 규칙으로 기록한다. 할당하지 않는다.</summary>
    public int CopyQuery<T1, T2>(Span<Entity> destination) where T1 : struct where T2 : struct
    {
        EnsureUsable();
        return CopySorted(CacheOf<T1, T2>(), destination);
    }

    /// <summary>세 컴포넌트를 모두 가진 슬롯순 핸들 배열 스냅샷. 중복 타입은 더 적은 타입 query와 같다.</summary>
    public Entity[] Query<T1, T2, T3>() where T1 : struct where T2 : struct where T3 : struct
    {
        EnsureUsable();
        return Snapshot(CacheOf<T1, T2, T3>());
    }

    /// <summary>세 컴포넌트 교집합 매칭 총수를 반환하며 CopyQuery&lt;T&gt;와 같은 prefix 규칙으로 기록한다. 할당하지 않는다.</summary>
    public int CopyQuery<T1, T2, T3>(Span<Entity> destination) where T1 : struct where T2 : struct where T3 : struct
    {
        EnsureUsable();
        return CopySorted(CacheOf<T1, T2, T3>(), destination);
    }

    /// <summary>T를 가졌고 TExclude는 없는 슬롯순 핸들 배열 스냅샷. 같은 타입이면 항상 비어 있다.</summary>
    public Entity[] QueryWithout<T, TExclude>() where T : struct where TExclude : struct
    {
        EnsureUsable();
        return Snapshot(CacheWithout<T, TExclude>());
    }

    /// <summary>QueryWithout의 할당 없는 판. 매칭 총수를 반환하며 CopyQuery&lt;T&gt;와 같은 prefix 규칙으로 기록한다.</summary>
    public int CopyQueryWithout<T, TExclude>(Span<Entity> destination) where T : struct where TExclude : struct
    {
        EnsureUsable();
        return CopySorted(CacheWithout<T, TExclude>(), destination);
    }

    /// <summary>네 컴포넌트를 모두 가진 슬롯순 핸들 배열 스냅샷. 중복 타입은 더 적은 타입 query와 같다.</summary>
    public Entity[] Query<T1, T2, T3, T4>() where T1 : struct where T2 : struct where T3 : struct where T4 : struct
    {
        EnsureUsable();
        return Snapshot(CacheOf<T1, T2, T3, T4>());
    }

    /// <summary>네 컴포넌트 교집합 매칭 총수를 반환하며 CopyQuery&lt;T&gt;와 같은 prefix 규칙으로 기록한다. 할당하지 않는다.</summary>
    public int CopyQuery<T1, T2, T3, T4>(Span<Entity> destination) where T1 : struct where T2 : struct where T3 : struct where T4 : struct
    {
        EnsureUsable();
        return CopySorted(CacheOf<T1, T2, T3, T4>(), destination);
    }

    /// <summary>
    /// T1과 T2를 모두 가졌고 TExclude는 없는 슬롯순 핸들 배열 스냅샷. 마지막 타입 인자가 제외 대상이다.
    /// TExclude가 T1 또는 T2와 같으면 항상 비어 있다. 제외가 둘 이상이면 결과를 Has로 거른다.
    /// </summary>
    public Entity[] QueryWithout<T1, T2, TExclude>() where T1 : struct where T2 : struct where TExclude : struct
    {
        EnsureUsable();
        return Snapshot(CacheWithout<T1, T2, TExclude>());
    }

    /// <summary>QueryWithout&lt;T1,T2,TExclude&gt;의 할당 없는 판. 매칭 총수를 반환하며 CopyQuery&lt;T&gt;와 같은 prefix 규칙으로 기록한다.</summary>
    public int CopyQueryWithout<T1, T2, TExclude>(Span<Entity> destination) where T1 : struct where T2 : struct where TExclude : struct
    {
        EnsureUsable();
        return CopySorted(CacheWithout<T1, T2, TExclude>(), destination);
    }

    /// <summary>살아 있는 모든 엔티티의 슬롯순 핸들 배열 스냅샷.</summary>
    public Entity[] QueryEntities()
    {
        EnsureUsable();
        var result = new Entity[count];
        if (count > 0) CopySorted(null, result);
        return result;
    }

    /// <summary>살아 있는 엔티티 수(Count)를 반환하며 CopyQuery&lt;T&gt;와 같은 prefix 규칙으로 슬롯순 핸들을 기록한다. 할당하지 않는다.</summary>
    public int CopyEntities(Span<Entity> destination)
    {
        EnsureUsable();
        return CopySorted(null, destination);
    }

    /// <summary>
    /// T를 가진 엔티티를 할당 없이 직접 순회하는 query. foreach로 엔티티 하나씩 돌거나(Current.Item1이 ref) Chunks()로 정렬된 Span 구간을 돈다.
    /// 결과 집합은 Query&lt;T&gt;와 같다. 순회 중 구조 변경(Create, Spawn, Destroy, 새 컴포넌트 Set, Remove, CommandBuffer.Flush, Dispose)은
    /// 다음 단계에서 InvalidOperationException(폐기면 ObjectDisposedException)이다. 지연 변경은 CommandBuffer에 기록하고 순회 뒤 Flush한다.
    /// 이미 있는 컴포넌트를 Set으로 덮어쓰거나 ref로 고치는 것은 구조 변경이 아니다.
    /// </summary>
    public EachQuery<T> Each<T>() where T : struct { EnsureUsable(); return new(this, CacheOf<T>()); }

    /// <summary>두 컴포넌트를 모두 가진 엔티티의 직접 순회. 규칙은 Each&lt;T&gt;와 같고 결과 집합은 Query&lt;T1,T2&gt;와 같다.</summary>
    public EachQuery<T1, T2> Each<T1, T2>() where T1 : struct where T2 : struct { EnsureUsable(); return new(this, CacheOf<T1, T2>()); }

    /// <summary>세 컴포넌트를 모두 가진 엔티티의 직접 순회. 규칙은 Each&lt;T&gt;와 같고 결과 집합은 Query&lt;T1,T2,T3&gt;와 같다.</summary>
    public EachQuery<T1, T2, T3> Each<T1, T2, T3>() where T1 : struct where T2 : struct where T3 : struct { EnsureUsable(); return new(this, CacheOf<T1, T2, T3>()); }

    /// <summary>네 컴포넌트를 모두 가진 엔티티의 직접 순회. 규칙은 Each&lt;T&gt;와 같고 결과 집합은 Query&lt;T1,T2,T3,T4&gt;와 같다.</summary>
    public EachQuery<T1, T2, T3, T4> Each<T1, T2, T3, T4>() where T1 : struct where T2 : struct where T3 : struct where T4 : struct
    { EnsureUsable(); return new(this, CacheOf<T1, T2, T3, T4>()); }

    /// <summary>T를 가졌고 TExclude는 없는 엔티티의 직접 순회. 결과 집합은 QueryWithout&lt;T,TExclude&gt;와 같다(같은 타입이면 비어 있다).</summary>
    public EachQuery<T> EachWithout<T, TExclude>() where T : struct where TExclude : struct
    { EnsureUsable(); return new(this, CacheWithout<T, TExclude>()); }

    /// <summary>T1과 T2를 가졌고 TExclude는 없는 엔티티의 직접 순회. 결과 집합은 QueryWithout&lt;T1,T2,TExclude&gt;와 같다.</summary>
    public EachQuery<T1, T2> EachWithout<T1, T2, TExclude>() where T1 : struct where T2 : struct where TExclude : struct
    { EnsureUsable(); return new(this, CacheWithout<T1, T2, TExclude>()); }

    /// <summary>타입당 하나인 월드 리소스를 추가 또는 교체한다. 키는 정확한 T이며 상속·인터페이스로 찾지 않는다. null이면 ArgumentNullException.</summary>
    public void SetResource<T>(T value) where T : notnull
    {
        EnsureUsable();
        if (value is null) throw new ArgumentNullException(nameof(value));
        resources[typeof(T)] = value;
    }

    /// <summary>리소스 조회. 없으면 false와 기본값. class 리소스는 같은 인스턴스를, struct 리소스는 복사본을 준다.</summary>
    public bool TryGetResource<T>([System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out T value) where T : notnull
    {
        EnsureUsable();
        if (resources.TryGetValue(typeof(T), out var raw)) { value = (T)raw; return true; }
        value = default;
        return false;
    }

    /// <summary>리소스를 제거한다. 없으면 false.</summary>
    public bool RemoveResource<T>() where T : notnull
    {
        EnsureUsable();
        return resources.Remove(typeof(T));
    }

    /// <summary>
    /// 타입 T 이벤트를 쓰기 쪽 버퍼 끝에 복사해 넣는다. 다음 AdvanceEvents 뒤 한 이벤트 프레임 동안 ReadEvents에 발행 순서대로 보인다.
    /// 지금 읽는 쪽 버퍼는 바꾸지 않으므로 ReadEvents 순회 중에 보내도 안전하다.
    /// </summary>
    public void SendEvent<T>(in T value) where T : struct
    {
        EnsureUsable();
        if (!events.TryGetValue(typeof(T), out var raw))
        {
            raw = new EventQueue<T>();
            events.Add(typeof(T), raw);
        }
        ((EventQueue<T>)raw).Write.Add(value);
    }

    /// <summary>
    /// 직전 AdvanceEvents 이전 이벤트 프레임에 보낸 T 이벤트를 발행 순서대로 돌려준다. 같은 이벤트 프레임 안에서는 몇 번 읽어도 같다.
    /// span은 다음 AdvanceEvents 또는 Dispose 전까지만 쓴다. 이후에는 다른 이벤트를 가리킬 수 있다.
    /// </summary>
    public ReadOnlySpan<T> ReadEvents<T>() where T : struct
    {
        EnsureUsable();
        return events.TryGetValue(typeof(T), out var raw)
            ? ((EventQueue<T>)raw).Read.AsSpan()
            : ReadOnlySpan<T>.Empty;
    }

    /// <summary>
    /// 모든 타입의 이벤트 프레임을 넘긴다. 읽는 쪽을 비우고(값 참조 해제) 그동안 보낸 이벤트를 읽는 쪽으로 옮긴다.
    /// Scheduler.Update가 시작할 때 한 번 부른다. 스케줄러 없이 돌 때는 호스트가 프레임마다 한 번 부른다.
    /// </summary>
    public void AdvanceEvents()
    {
        EnsureUsable();
        foreach (var queue in events.Values) queue.Advance();
    }

    /// <summary>이 월드에만 적용하는 독립 FIFO 버퍼를 만든다. 호출자가 Dispose해야 한다.</summary>
    public CommandBuffer CreateCommandBuffer() { EnsureUsable(); return new CommandBuffer(this); }

    /// <summary>저장 값을 해제한다. 반복 호출은 안전하다. 이후 모든 월드 연산은 실패한다.</summary>
    public void Dispose()
    {
        EnsureOwnerThread();
        if (disposed) return;
        disposed = true;
        // 순회자나 query 값이 캐시를 붙잡고 있어도 값이 남지 않게 청크 참조까지 끊는다.
        foreach (var archetype in archetypes)
        {
            Array.Clear(archetype.Chunks, 0, archetype.Chunks.Length);
            archetype.ChunkCount = 0;
            archetype.Count = 0;
        }
        archetypes.Clear();
        archetypeByKey.Clear();
        queryCaches = Array.Empty<QueryCache?>();
        parallelRunners.Clear();
        spawnPlans = Array.Empty<SpawnPlan?>();
        structureVersion++;
        resources.Clear();
        foreach (var queue in events.Values) queue.ClearAll();
        events.Clear();
        free.Clear();
        Array.Clear(locations, 0, locations.Length);
        count = 0;
    }

    internal static int AllocateIdentity(ref long counter)
    {
        long value = Interlocked.Increment(ref counter);
        if (value <= 0 || value > uint.MaxValue) throw new InvalidOperationException("Process identity space is exhausted.");
        return unchecked((int)value);
    }

    internal void EnsureOwnerThread()
    {
        if (parallelActive) throw new InvalidOperationException("World operations are unavailable during parallel iteration.");
        if (Environment.CurrentManagedThreadId != ownerThreadId)
            throw new InvalidOperationException("World can only be accessed from its owner thread.");
    }

    internal void EnsureUsable()
    {
        EnsureOwnerThread();
        Guard.NotDisposed(disposed, this);
    }

    private ArgumentException InvalidEntity(Entity entity)
    {
        string reason = entity == default ? "Entity is the default handle."
            : entity.WorldId != id ? "Entity belongs to another world."
            : (uint)entity.Index >= (uint)locations.Length ? "Entity slot is outside the world capacity."
            : "Entity is not alive or its generation is stale.";
        return new ArgumentException(reason, nameof(entity));
    }

    private int AllocateSlot()
    {
        if (!free.TryPop(out int index))
        {
            if (locations.Length >= maxCapacity) throw new InvalidOperationException("No reusable entity slots remain and maxCapacity is reached.");
            Grow();
            index = free.Pop();
        }
        return index;
    }

    private Entity Commit(int index, Chunk chunk, int row)
    {
        ref var location = ref locations[index];
        location.Chunk = chunk;
        location.Row = row;
        count++;
        structureVersion++;
        return new Entity(id, index, location.Generation);
    }

    // 슬롯 배열은 새로 만든 뒤 교체한다. 도중 OutOfMemory가 나도 월드 용량은 그대로다. 청크는 건드리지 않는다(값과 ref가 그대로다).
    private void Grow()
    {
        int old = locations.Length;
        int next = (int)Math.Min(maxCapacity, Math.Max(2L * old, old + 1L));
        var nextLocations = new EntityLocation[next];
        Array.Copy(locations, nextLocations, old);
        for (int i = old; i < next; i++) nextLocations[i].Generation = 1;
        var nextBits = new ulong[BitWords(next)];
        locations = nextLocations;
        slotBits = nextBits;
        for (int i = next - 1; i >= old; i--) free.Push(i);
    }

    private static int BitWords(int slots) => (slots + 63) >> 6;

    // 엔티티를 transition.Target으로 옮긴다. 도착 행에 공통 열을 복사하고 출발 행은 swap-remove로 지운다(열마다 형식 호출 한 번).
    // 새로 생긴 열(추가)은 호출자가 채운다. location을 새 위치로 고치고 도착 청크를 돌려준다.
    private Chunk Move(int index, ref EntityLocation location, Transition transition)
    {
        var source = location.Chunk!;
        int sourceRow = location.Row;
        var destination = transition.Target.Append(source.Entities[sourceRow], out int row);
        TakeOutRow(source, sourceRow, destination, row, transition.Map);
        location.Chunk = destination;
        location.Row = row;
        return destination;
    }

    private void RemoveRow(Chunk chunk, int row) => TakeOutRow(chunk, row, null, 0, null);

    // (chunk, row)의 값을 destination 행으로 복사하고(map[k]가 도착 열, -1이면 버림), 아키타입의 마지막 행을 빈자리로 옮긴 뒤
    // 마지막 행을 지운다. 옮겨진 엔티티의 위치를 고친다. 참조를 담은 열은 비운 행을 기본값으로 지워 값이 남지 않게 한다(GC가 회수할 수 있게).
    private void TakeOutRow(Chunk chunk, int row, Chunk? destination, int destinationRow, int[]? map)
    {
        var archetype = chunk.Archetype;
        var last = archetype.Chunks[archetype.ChunkCount - 1]!;
        int lastRow = last.Count - 1;
        bool swap = last != chunk || lastRow != row;
        var types = archetype.Types;
        var columns = chunk.Columns;
        var lastColumns = last.Columns;
        for (int k = 0; k < types.Length; k++)
        {
            int d = map == null ? -1 : map[k];
            types[k].TakeOut(columns[k], row, d >= 0 ? destination!.Columns[d] : null, destinationRow, lastColumns[k], lastRow, swap);
        }
        if (swap)
        {
            var moved = last.Entities[lastRow];
            chunk.Entities[row] = moved;
            ref var movedLocation = ref locations[moved.Index];
            movedLocation.Chunk = chunk;
            movedLocation.Row = row;
        }
        last.Entities[lastRow] = default;
        last.Count--;
        archetype.Count--;
        if (last.Count == 0) archetype.ChunkCount--;
    }

    private Archetype GetOrCreateArchetype(ColumnType[] sortedTypes)
    {
        var ids = new int[sortedTypes.Length];
        for (int k = 0; k < ids.Length; k++) ids[k] = sortedTypes[k].Id;
        var key = new ArchetypeKey(ids);
        if (archetypeByKey.TryGetValue(key, out var found)) return found;
        var archetype = new Archetype(archetypes.Count, sortedTypes, chunkBytes, firstChunkRows);
        archetypes.Add(archetype);
        archetypeByKey.Add(key, archetype);
        return archetype;
    }

    private Transition CreateAddEdge(Archetype from, ColumnType added)
    {
        var types = new ColumnType[from.Types.Length + 1];
        int n = 0;
        bool placed = false;
        foreach (var t in from.Types)
        {
            if (!placed && added.Id < t.Id) { types[n++] = added; placed = true; }
            types[n++] = t;
        }
        if (!placed) types[n] = added;
        var target = GetOrCreateArchetype(types);
        var map = new int[from.Types.Length];
        for (int k = 0; k < map.Length; k++) map[k] = target.Column(from.Ids[k]);
        var transition = new Transition(target, map);
        if (added.Id >= from.AddEdges.Length) Array.Resize(ref from.AddEdges, Math.Max(added.Id + 1, from.AddEdges.Length * 2));
        from.AddEdges[added.Id] = transition;
        return transition;
    }

    private Transition CreateRemoveEdge(Archetype from, int removedId)
    {
        var types = new ColumnType[from.Types.Length - 1];
        int n = 0;
        foreach (var t in from.Types) if (t.Id != removedId) types[n++] = t;
        var target = GetOrCreateArchetype(types);
        var map = new int[from.Types.Length];
        for (int k = 0; k < map.Length; k++) map[k] = target.Column(from.Ids[k]);
        var transition = new Transition(target, map);
        if (removedId >= from.RemoveEdges.Length) Array.Resize(ref from.RemoveEdges, Math.Max(removedId + 1, from.RemoveEdges.Length * 2));
        from.RemoveEdges[removedId] = transition;
        return transition;
    }

    private Entity[] Snapshot(QueryCache cache)
    {
        int total = cache.EntityCount();
        if (total == 0) return Array.Empty<Entity>();
        var result = new Entity[total];
        CopySorted(cache, result);
        return result;
    }

    // 일치 아키타입의 엔티티 슬롯을 비트 집합에 표시한 뒤 낮은 번호부터 꺼내 슬롯순을 만든다(정렬 없이 O(매칭 + 용량/64)).
    // cache가 null이면 모든 엔티티다. 매칭 총수를 돌려주고 destination에는 앞에서부터 들어가는 만큼만 쓴다.
    private int CopySorted(QueryCache? cache, Span<Entity> destination)
    {
        int total = cache == null ? count : cache.EntityCount();
        if (total == 0 || destination.Length == 0) return total;
        var bits = slotBits;
        if (cache == null)
        {
            foreach (var archetype in archetypes) Mark(archetype, bits);
        }
        else
        {
            var matches = cache.Matches;
            for (int m = 0; m < cache.Count; m++) Mark(matches[m], bits);
        }
        var slots = locations;
        int written = 0, limit = destination.Length;
        for (int w = 0; w < bits.Length; w++)
        {
            ulong word = bits[w];
            if (word == 0) continue;
            bits[w] = 0;
            while (word != 0 && written < limit)
            {
                int index = (w << 6) + TrailingZeroCount(word);
                destination[written++] = new Entity(id, index, slots[index].Generation);
                word &= word - 1;
            }
        }
        return total;
    }

    private static void Mark(Archetype archetype, ulong[] bits)
    {
        var chunks = archetype.Chunks;
        for (int c = 0; c < archetype.ChunkCount; c++)
        {
            var chunk = chunks[c]!;
            var entities = chunk.Entities;
            for (int r = 0; r < chunk.Count; r++)
            {
                int index = entities[r].Index;
                bits[index >> 6] |= 1UL << (index & 63);
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int TrailingZeroCount(ulong value)
    {
#if NET8_0_OR_GREATER
        return System.Numerics.BitOperations.TrailingZeroCount(value);
#else
        // de Bruijn 곱(value != 0일 때만 부른다).
        return DeBruijn[(int)(((value & (ulong)-(long)value) * 0x03F79D71B4CB0A89UL) >> 58)];
#endif
    }

#if !NET8_0_OR_GREATER
    private static readonly byte[] DeBruijn =
    {
        0, 1, 48, 2, 57, 49, 28, 3, 61, 58, 50, 42, 38, 29, 17, 4, 62, 55, 59, 36, 53, 51, 43, 22, 45, 39, 33, 30, 24, 18, 12, 5,
        63, 47, 56, 27, 60, 41, 37, 16, 54, 35, 52, 21, 44, 32, 23, 11, 46, 26, 40, 15, 34, 20, 31, 10, 25, 14, 19, 9, 13, 8, 7, 6,
    };
#endif

    private interface IEventQueue { void Advance(); void ClearAll(); }
    private sealed class EventQueue<T> : IEventQueue where T : struct
    {
        internal EventBuffer<T> Read = new();
        internal EventBuffer<T> Write = new();
        public void Advance()
        {
            Read.Clear();
            (Read, Write) = (Write, Read);
        }
        // Dispose에서 두 버퍼의 값을 모두 비운다. 배열이 어딘가에서 계속 참조돼도 담긴 참조 값은 풀어 준다.
        public void ClearAll() { Read.Clear(); Write.Clear(); }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private QueryCache? LookupCache(int key)
    {
        var caches = queryCaches;
        var cache = (uint)key < (uint)caches.Length ? caches[key] : null;
        cache?.Refresh(archetypes);
        return cache;
    }

    private QueryCache AddCache(int key, int[] include, int exclude)
    {
        if (key >= queryCaches.Length) Array.Resize(ref queryCaches, Math.Max(key + 1, queryCaches.Length * 2));
        var cache = new QueryCache(include, exclude);
        cache.Refresh(archetypes);
        queryCaches[key] = cache;
        return cache;
    }

    internal QueryCache CacheOf<T1>() where T1 : struct =>
        LookupCache(QueryKey<T1>.Value) ?? AddCache(QueryKey<T1>.Value, new[] { ComponentId<T1>.Value }, -1);

    internal QueryCache CacheOf<T1, T2>() where T1 : struct where T2 : struct =>
        LookupCache(QueryKey<T1, T2>.Value)
        ?? AddCache(QueryKey<T1, T2>.Value, new[] { ComponentId<T1>.Value, ComponentId<T2>.Value }, -1);

    internal QueryCache CacheOf<T1, T2, T3>() where T1 : struct where T2 : struct where T3 : struct =>
        LookupCache(QueryKey<T1, T2, T3>.Value)
        ?? AddCache(QueryKey<T1, T2, T3>.Value, new[] { ComponentId<T1>.Value, ComponentId<T2>.Value, ComponentId<T3>.Value }, -1);

    internal QueryCache CacheOf<T1, T2, T3, T4>() where T1 : struct where T2 : struct where T3 : struct where T4 : struct =>
        LookupCache(QueryKey<T1, T2, T3, T4>.Value)
        ?? AddCache(QueryKey<T1, T2, T3, T4>.Value,
            new[] { ComponentId<T1>.Value, ComponentId<T2>.Value, ComponentId<T3>.Value, ComponentId<T4>.Value }, -1);

    // 제외가 포함과 같으면 어떤 아키타입도 "가졌고 없다"를 만족하지 않아 결과가 저절로 비어 있다.
    internal QueryCache CacheWithout<T1, TExclude>() where T1 : struct where TExclude : struct =>
        LookupCache(QueryWithoutKey<T1, TExclude>.Value)
        ?? AddCache(QueryWithoutKey<T1, TExclude>.Value, new[] { ComponentId<T1>.Value }, ComponentId<TExclude>.Value);

    internal QueryCache CacheWithout<T1, T2, TExclude>() where T1 : struct where T2 : struct where TExclude : struct =>
        LookupCache(QueryWithoutKey<T1, T2, TExclude>.Value)
        ?? AddCache(QueryWithoutKey<T1, T2, TExclude>.Value, new[] { ComponentId<T1>.Value, ComponentId<T2>.Value }, ComponentId<TExclude>.Value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private SpawnPlan? LookupSpawn(int key)
    {
        var plans = spawnPlans;
        return (uint)key < (uint)plans.Length ? plans[key] : null;
    }

    // 타입 인자 순서의 형식 정보로 Spawn 경로를 만든다. 중복 타입은 한 열이고 뒤 값이 이긴다(Set을 차례로 부른 것과 같다).
    private SpawnPlan AddSpawn(int key, ColumnType[] argumentTypes)
    {
        var distinct = new List<ColumnType>(argumentTypes.Length);
        foreach (var t in argumentTypes)
        {
            bool seen = false;
            foreach (var d in distinct) if (d.Id == t.Id) { seen = true; break; }
            if (!seen) distinct.Add(t);
        }
        distinct.Sort((a, b) => a.Id.CompareTo(b.Id));
        var archetype = GetOrCreateArchetype(distinct.ToArray());
        var columns = new int[argumentTypes.Length];
        for (int k = 0; k < columns.Length; k++) columns[k] = archetype.Column(argumentTypes[k].Id);
        if (key >= spawnPlans.Length) Array.Resize(ref spawnPlans, Math.Max(key + 1, spawnPlans.Length * 2));
        var plan = new SpawnPlan(archetype, columns);
        spawnPlans[key] = plan;
        return plan;
    }

    // Spawn 공통: 슬롯을 받고 아키타입에 행을 붙인다. 슬롯이 없어 던지면 상태를 바꾸지 않는다.
    private Chunk BeginSpawn(SpawnPlan plan, out int index, out int row)
    {
        index = AllocateSlot();
        try { return plan.Archetype.Append(new EntityRef(index, locations[index].Generation), out row); }
        catch { free.Push(index); throw; }
    }

    internal int StructureVersion => structureVersion;
    /// <summary>월드가 폐기됐는지 나타낸다. 소유 스레드는 폐기 뒤에도 읽을 수 있다.</summary>
    public bool IsDisposed { get { EnsureOwnerThread(); return disposed; } }
    internal int Id => id;
    internal List<Archetype> Archetypes => archetypes;

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    internal static void ThrowStructureChanged(World world)
    {
        world.EnsureUsable();
        throw new InvalidOperationException("World structure changed during Each iteration (Create, Spawn, Destroy, adding Set, Remove, or Flush). Record changes in a CommandBuffer and flush after the loop.");
    }

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void ThrowMissing<T>() => throw new KeyNotFoundException($"Entity has no {typeof(T).Name} component.");
}
