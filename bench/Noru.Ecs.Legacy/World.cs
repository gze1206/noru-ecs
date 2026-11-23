using System.Runtime.CompilerServices;

namespace Noru.Ecs.Legacy;

/// <summary>월드에 귀속된 세대 핸들. 기본값은 유효하지 않다.</summary>
/// <param name="WorldId">소유 월드 식별자.</param>
/// <param name="Index">슬롯 번호.</param>
/// <param name="Generation">슬롯 세대.</param>
public readonly record struct Entity(Guid WorldId, int Index, uint Generation);

/// <summary>성공한 명령과 건너뛴 명령 수.</summary>
/// <param name="Applied">적용된 명령 수. 동일 값 Set도 포함한다.</param>
/// <param name="Skipped">무효 핸들 또는 없는 컴포넌트 Remove 수.</param>
public readonly record struct FlushReport(int Applied, int Skipped);

/// <summary>성장형 용량 단일 스레드 월드. 동시 접근과 성능 보장은 제공하지 않는다.</summary>
public sealed class World : IDisposable
{
    /// <summary>생성자가 허용하는 capacity/maxCapacity 상한.</summary>
    private const int CapacityLimit = 1_000_000;
    private readonly Guid id = Guid.NewGuid();
    private readonly uint maxGeneration;
    private readonly int maxCapacity;
    private uint[] generations;
    private bool[] alive;
    private readonly Stack<int> free;
    // 컴포넌트 번호(ComponentId<T>.Value)로 직접 인덱싱하는 저장소 배열. 한 번도 쓰지 않은 타입은 null이거나 범위 밖이다.
    private IStore?[] storeById = new IStore?[8];
    // Destroy·Grow가 모든 저장소를 도는 목록. 순서는 의미 없다.
    private readonly List<IStore> storeList = new();
    // 구조 변경(Create, Destroy, 새 컴포넌트 추가, Remove, Dispose)마다 증가한다. 순회자가 시작 값과 비교해 순회 중 구조 변경을 잡는다.
    private int structureVersion;
    private readonly Dictionary<Type, object> resources = new();
    private readonly Dictionary<Type, IEventQueue> events = new();
    private int count;
    private bool disposed;

    /// <summary>
    /// 초기 슬롯 capacity(1~1,000,000)를 예약한다. 빈 슬롯이 없을 때 Create는 용량을 두 배(최대 maxCapacity)로 늘린다.
    /// maxCapacity는 capacity 이상 1,000,000 이하이며, capacity와 같으면 고정 용량이다. 범위를 벗어나면 ArgumentOutOfRangeException.
    /// maxGeneration은 1 이상이며 도달한 슬롯은 파괴 후 영구 은퇴한다.
    /// </summary>
    public World(int capacity = 1024, uint maxGeneration = uint.MaxValue, int maxCapacity = CapacityLimit)
    {
        if (capacity is < 1 or > CapacityLimit) throw new ArgumentOutOfRangeException(nameof(capacity));
        if (maxGeneration == 0) throw new ArgumentOutOfRangeException(nameof(maxGeneration));
        if (maxCapacity < capacity || maxCapacity > CapacityLimit) throw new ArgumentOutOfRangeException(nameof(maxCapacity));
        this.maxGeneration = maxGeneration;
        this.maxCapacity = maxCapacity;
        generations = new uint[capacity];
        Array.Fill(generations, 1u);
        alive = new bool[capacity];
        free = new Stack<int>(capacity);
        for (int i = capacity - 1; i >= 0; i--) free.Push(i);
    }

    /// <summary>살아 있는 엔티티 수.</summary>
    public int Count { get { EnsureUsable(); return count; } }

    /// <summary>현재 할당된 슬롯 수. 처음에는 생성자의 capacity이고 성장할 때만 늘며 줄지 않는다. 슬롯순 query 버퍼 크기의 상한이다.</summary>
    public int Capacity { get { EnsureUsable(); return alive.Length; } }

    /// <summary>
    /// 빈 슬롯을 생성한다. 빈 슬롯이 없으면 용량을 min(2배, maxCapacity)로 늘린 뒤 생성한다. 성장은 기존 핸들, 컴포넌트 값,
    /// Get이 돌려준 ref를 무효화하지 않는다. 이미 maxCapacity이고 남은 슬롯(은퇴 제외)이 없으면 상태를 바꾸지 않고 InvalidOperationException.
    /// </summary>
    public Entity Create()
    {
        EnsureUsable();
        if (!free.TryPop(out int index))
        {
            if (alive.Length >= maxCapacity) throw new InvalidOperationException("No reusable entity slots remain and maxCapacity is reached.");
            Grow();
            index = free.Pop();
        }
        alive[index] = true;
        count++;
        structureVersion++;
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
        foreach (var store in storeList) store.Remove(index);
        alive[index] = false;
        count--;
        structureVersion++;
        if (generations[index] < maxGeneration)
        {
            generations[index]++;
            free.Push(index);
        }
        return true;
    }

    /// <summary>값을 복사해 추가 또는 교체한다. 무효 핸들이면 ArgumentException.</summary>
    public void Set<T>(Entity entity, in T value) where T : struct
    {
        if (!IsAlive(entity)) throw new ArgumentException("Entity is not alive in this world.", nameof(entity));
        if (GetOrCreateStore<T>().Write(entity.Index, value)) structureVersion++;
    }

    /// <summary>값 복사 조회. 무효 핸들 또는 컴포넌트 부재 시 false와 기본값.</summary>
    public bool TryGet<T>(Entity entity, out T value) where T : struct
    {
        value = default;
        if (!IsAlive(entity)) return false;
        var store = StoreOf<T>();
        if (store == null || !store.Present[entity.Index]) return false;
        value = store.Slot(entity.Index);
        return true;
    }

    /// <summary>컴포넌트 보유 여부. 무효/다른 월드 핸들 또는 부재 시 false.</summary>
    public bool Has<T>(Entity entity) where T : struct
    {
        if (!IsAlive(entity)) return false;
        var store = StoreOf<T>();
        return store != null && store.Present[entity.Index];
    }

    /// <summary>
    /// 저장 값을 복사 없이 by-ref로 돌려준다. 무효/다른 월드 핸들이면 ArgumentException(Set과 같음),
    /// 컴포넌트 부재 시 KeyNotFoundException. 실패 시 다른 엔티티 슬롯을 가리키는 ref는 절대 돌려주지 않는다.
    /// </summary>
    /// <remarks>
    /// 반환 ref는 해당 슬롯의 저장소를 직접 가리킨다. 값은 고정 크기 페이지에 저장되고 페이지는 옮기지 않으므로,
    /// 다른 엔티티·타입 추가와 용량 성장(Create, Flush 중 Create)으로 ref가 끊기지 않는다. 대신 그 엔티티의 Remove/Destroy,
    /// 그 변경을 담은 CommandBuffer.Flush, World.Dispose 같은 구조 변경 뒤에는 무효다. 슬롯은 기본값으로 지워진 뒤
    /// 새 엔티티에 재사용될 수 있어, 남겨 둔 ref에 쓰면 오류 없이 새 소유자 값을 바꾼다. 구조 변경을 넘겨 ref를
    /// 보관하지 말고 반복 한 번 안에서만 쓴다.
    /// </remarks>
    public ref T Get<T>(Entity entity) where T : struct
    {
        if (!IsAlive(entity)) throw new ArgumentException("Entity is not alive in this world.", nameof(entity));
        var store = StoreOf<T>();
        if (store == null || !store.Present[entity.Index]) ThrowMissing<T>();
        return ref store!.Slot(entity.Index);
    }

    /// <summary>컴포넌트를 제거한다. 무효 핸들 또는 부재 시 false.</summary>
    public bool Remove<T>(Entity entity) where T : struct
    {
        if (!IsAlive(entity)) return false;
        var store = StoreOf<T>();
        if (store == null || !store.Remove(entity.Index)) return false;
        structureVersion++;
        return true;
    }

    /// <summary>슬롯 오름차순 핸들 배열 스냅샷. 이후 생존 여부는 호출자가 재검증해야 한다.</summary>
    public Entity[] Query<T>() where T : struct
    {
        EnsureUsable();
        var store = StoreOf<T>();
        if (store == null) return Array.Empty<Entity>();
        var result = new List<Entity>();
        for (int i = 0; i < alive.Length; i++)
            if (alive[i] && store.Present[i]) result.Add(new Entity(id, i, generations[i]));
        return result.ToArray();
    }

    /// <summary>매칭 총수를 반환하며 destination 길이까지 슬롯순 핸들을 복사한다. 부족하면 prefix만 기록한다. 나머지 원소는 유지한다.</summary>
    public int CopyQuery<T>(Span<Entity> destination) where T : struct
    {
        EnsureUsable();
        var store = StoreOf<T>();
        if (store == null) return 0;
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
    public Entity[] Query<T1, T2>() where T1 : struct where T2 : struct
    {
        EnsureUsable();
        if (StoreOf<T1>() is not { } first || StoreOf<T2>() is not { } second)
            return Array.Empty<Entity>();
        var a = first;
        var b = second;
        var result = new List<Entity>();
        for (int i = 0; i < alive.Length; i++)
            if (alive[i] && a.Present[i] && b.Present[i]) result.Add(new Entity(id, i, generations[i]));
        return result.ToArray();
    }

    /// <summary>두 컴포넌트 교집합 매칭 총수를 반환하며 CopyQuery&lt;T&gt;와 같은 prefix 규칙으로 기록한다. 할당하지 않는다.</summary>
    public int CopyQuery<T1, T2>(Span<Entity> destination) where T1 : struct where T2 : struct
    {
        EnsureUsable();
        if (StoreOf<T1>() is not { } first || StoreOf<T2>() is not { } second) return 0;
        var a = first;
        var b = second;
        int matched = 0;
        for (int i = 0; i < alive.Length; i++)
        {
            if (!alive[i] || !a.Present[i] || !b.Present[i]) continue;
            if (matched < destination.Length) destination[matched] = new Entity(id, i, generations[i]);
            matched++;
        }
        return matched;
    }

    /// <summary>세 컴포넌트를 모두 가진 슬롯순 핸들 배열 스냅샷. 중복 타입은 더 적은 타입 query와 같다.</summary>
    public Entity[] Query<T1, T2, T3>() where T1 : struct where T2 : struct where T3 : struct
    {
        EnsureUsable();
        if (StoreOf<T1>() is not { } first || StoreOf<T2>() is not { } second
            || StoreOf<T3>() is not { } third)
            return Array.Empty<Entity>();
        var a = first;
        var b = second;
        var c = third;
        var result = new List<Entity>();
        for (int i = 0; i < alive.Length; i++)
            if (alive[i] && a.Present[i] && b.Present[i] && c.Present[i]) result.Add(new Entity(id, i, generations[i]));
        return result.ToArray();
    }

    /// <summary>세 컴포넌트 교집합 매칭 총수를 반환하며 CopyQuery&lt;T&gt;와 같은 prefix 규칙으로 기록한다. 할당하지 않는다.</summary>
    public int CopyQuery<T1, T2, T3>(Span<Entity> destination) where T1 : struct where T2 : struct where T3 : struct
    {
        EnsureUsable();
        if (StoreOf<T1>() is not { } first || StoreOf<T2>() is not { } second
            || StoreOf<T3>() is not { } third)
            return 0;
        var a = first;
        var b = second;
        var c = third;
        int matched = 0;
        for (int i = 0; i < alive.Length; i++)
        {
            if (!alive[i] || !a.Present[i] || !b.Present[i] || !c.Present[i]) continue;
            if (matched < destination.Length) destination[matched] = new Entity(id, i, generations[i]);
            matched++;
        }
        return matched;
    }

    /// <summary>T를 가졌고 TExclude는 없는 슬롯순 핸들 배열 스냅샷. 같은 타입이면 항상 비어 있다.</summary>
    public Entity[] QueryWithout<T, TExclude>() where T : struct where TExclude : struct
    {
        EnsureUsable();
        if (ComponentId<T>.Value == ComponentId<TExclude>.Value || StoreOf<T>() is not { } store) return Array.Empty<Entity>();
        bool[]? excluded = StoreOf<TExclude>()?.Present;
        var result = new List<Entity>();
        for (int i = 0; i < alive.Length; i++)
            if (alive[i] && store.Present[i] && (excluded == null || !excluded[i])) result.Add(new Entity(id, i, generations[i]));
        return result.ToArray();
    }

    /// <summary>QueryWithout의 할당 없는 판. 매칭 총수를 반환하며 CopyQuery&lt;T&gt;와 같은 prefix 규칙으로 기록한다.</summary>
    public int CopyQueryWithout<T, TExclude>(Span<Entity> destination) where T : struct where TExclude : struct
    {
        EnsureUsable();
        if (ComponentId<T>.Value == ComponentId<TExclude>.Value || StoreOf<T>() is not { } store) return 0;
        bool[]? excluded = StoreOf<TExclude>()?.Present;
        int matched = 0;
        for (int i = 0; i < alive.Length; i++)
        {
            if (!alive[i] || !store.Present[i] || (excluded != null && excluded[i])) continue;
            if (matched < destination.Length) destination[matched] = new Entity(id, i, generations[i]);
            matched++;
        }
        return matched;
    }

    /// <summary>네 컴포넌트를 모두 가진 슬롯순 핸들 배열 스냅샷. 중복 타입은 더 적은 타입 query와 같다.</summary>
    public Entity[] Query<T1, T2, T3, T4>() where T1 : struct where T2 : struct where T3 : struct where T4 : struct
    {
        EnsureUsable();
        if (StoreOf<T1>() is not { } first || StoreOf<T2>() is not { } second
            || StoreOf<T3>() is not { } third || StoreOf<T4>() is not { } fourth)
            return Array.Empty<Entity>();
        var a = first;
        var b = second;
        var c = third;
        var d = fourth;
        var result = new List<Entity>();
        for (int i = 0; i < alive.Length; i++)
            if (alive[i] && a.Present[i] && b.Present[i] && c.Present[i] && d.Present[i]) result.Add(new Entity(id, i, generations[i]));
        return result.ToArray();
    }

    /// <summary>네 컴포넌트 교집합 매칭 총수를 반환하며 CopyQuery&lt;T&gt;와 같은 prefix 규칙으로 기록한다. 할당하지 않는다.</summary>
    public int CopyQuery<T1, T2, T3, T4>(Span<Entity> destination) where T1 : struct where T2 : struct where T3 : struct where T4 : struct
    {
        EnsureUsable();
        if (StoreOf<T1>() is not { } first || StoreOf<T2>() is not { } second
            || StoreOf<T3>() is not { } third || StoreOf<T4>() is not { } fourth)
            return 0;
        var a = first;
        var b = second;
        var c = third;
        var d = fourth;
        int matched = 0;
        for (int i = 0; i < alive.Length; i++)
        {
            if (!alive[i] || !a.Present[i] || !b.Present[i] || !c.Present[i] || !d.Present[i]) continue;
            if (matched < destination.Length) destination[matched] = new Entity(id, i, generations[i]);
            matched++;
        }
        return matched;
    }

    /// <summary>
    /// T1과 T2를 모두 가졌고 TExclude는 없는 슬롯순 핸들 배열 스냅샷. 마지막 타입 인자가 제외 대상이다.
    /// TExclude가 T1 또는 T2와 같으면 항상 비어 있다. 제외가 둘 이상이면 결과를 Has로 거른다.
    /// </summary>
    public Entity[] QueryWithout<T1, T2, TExclude>() where T1 : struct where T2 : struct where TExclude : struct
    {
        EnsureUsable();
        if (ComponentId<T1>.Value == ComponentId<TExclude>.Value || ComponentId<T2>.Value == ComponentId<TExclude>.Value
            || StoreOf<T1>() is not { } first || StoreOf<T2>() is not { } second)
            return Array.Empty<Entity>();
        var a = first;
        var b = second;
        bool[]? excluded = StoreOf<TExclude>()?.Present;
        var result = new List<Entity>();
        for (int i = 0; i < alive.Length; i++)
            if (alive[i] && a.Present[i] && b.Present[i] && (excluded == null || !excluded[i])) result.Add(new Entity(id, i, generations[i]));
        return result.ToArray();
    }

    /// <summary>QueryWithout&lt;T1,T2,TExclude&gt;의 할당 없는 판. 매칭 총수를 반환하며 CopyQuery&lt;T&gt;와 같은 prefix 규칙으로 기록한다.</summary>
    public int CopyQueryWithout<T1, T2, TExclude>(Span<Entity> destination) where T1 : struct where T2 : struct where TExclude : struct
    {
        EnsureUsable();
        if (ComponentId<T1>.Value == ComponentId<TExclude>.Value || ComponentId<T2>.Value == ComponentId<TExclude>.Value
            || StoreOf<T1>() is not { } first || StoreOf<T2>() is not { } second)
            return 0;
        var a = first;
        var b = second;
        bool[]? excluded = StoreOf<TExclude>()?.Present;
        int matched = 0;
        for (int i = 0; i < alive.Length; i++)
        {
            if (!alive[i] || !a.Present[i] || !b.Present[i] || (excluded != null && excluded[i])) continue;
            if (matched < destination.Length) destination[matched] = new Entity(id, i, generations[i]);
            matched++;
        }
        return matched;
    }

    /// <summary>살아 있는 모든 엔티티의 슬롯순 핸들 배열 스냅샷.</summary>
    public Entity[] QueryEntities()
    {
        EnsureUsable();
        var result = new Entity[count];
        int n = 0;
        for (int i = 0; i < alive.Length; i++)
            if (alive[i]) result[n++] = new Entity(id, i, generations[i]);
        return result;
    }

    /// <summary>살아 있는 엔티티 수(Count)를 반환하며 CopyQuery&lt;T&gt;와 같은 prefix 규칙으로 슬롯순 핸들을 기록한다. 할당하지 않는다.</summary>
    public int CopyEntities(Span<Entity> destination)
    {
        EnsureUsable();
        int matched = 0;
        for (int i = 0; i < alive.Length && matched < destination.Length; i++)
            if (alive[i]) destination[matched++] = new Entity(id, i, generations[i]);
        return count;
    }

    /// <summary>
    /// T를 가진 엔티티를 할당 없이 직접 순회하는 query. foreach로 엔티티 하나씩 돌거나(Current.Item1이 ref) Chunks()로 정렬된 Span 구간을 돈다.
    /// 결과 집합은 Query&lt;T&gt;와 같다. 순회 중 구조 변경(Create, Destroy, 새 컴포넌트 Set, Remove, CommandBuffer.Flush, Dispose)은
    /// 다음 단계에서 InvalidOperationException(폐기면 ObjectDisposedException)이다. 지연 변경은 CommandBuffer에 기록하고 순회 뒤 Flush한다.
    /// 이미 있는 컴포넌트를 Set으로 덮어쓰거나 ref로 고치는 것은 구조 변경이 아니다.
    /// </summary>
    public EachQuery<T> Each<T>() where T : struct { EnsureUsable(); return new(this, ExcludeNone); }

    /// <summary>두 컴포넌트를 모두 가진 엔티티의 직접 순회. 규칙은 Each&lt;T&gt;와 같고 결과 집합은 Query&lt;T1,T2&gt;와 같다.</summary>
    public EachQuery<T1, T2> Each<T1, T2>() where T1 : struct where T2 : struct { EnsureUsable(); return new(this, ExcludeNone); }

    /// <summary>세 컴포넌트를 모두 가진 엔티티의 직접 순회. 규칙은 Each&lt;T&gt;와 같고 결과 집합은 Query&lt;T1,T2,T3&gt;와 같다.</summary>
    public EachQuery<T1, T2, T3> Each<T1, T2, T3>() where T1 : struct where T2 : struct where T3 : struct { EnsureUsable(); return new(this, ExcludeNone); }

    /// <summary>네 컴포넌트를 모두 가진 엔티티의 직접 순회. 규칙은 Each&lt;T&gt;와 같고 결과 집합은 Query&lt;T1,T2,T3,T4&gt;와 같다.</summary>
    public EachQuery<T1, T2, T3, T4> Each<T1, T2, T3, T4>() where T1 : struct where T2 : struct where T3 : struct where T4 : struct
    { EnsureUsable(); return new(this, ExcludeNone); }

    /// <summary>T를 가졌고 TExclude는 없는 엔티티의 직접 순회. 결과 집합은 QueryWithout&lt;T,TExclude&gt;와 같다(같은 타입이면 비어 있다).</summary>
    public EachQuery<T> EachWithout<T, TExclude>() where T : struct where TExclude : struct
    {
        EnsureUsable();
        int exclude = ComponentId<TExclude>.Value;
        return new(this, exclude == ComponentId<T>.Value ? ExcludeAll : exclude);
    }

    /// <summary>T1과 T2를 가졌고 TExclude는 없는 엔티티의 직접 순회. 결과 집합은 QueryWithout&lt;T1,T2,TExclude&gt;와 같다.</summary>
    public EachQuery<T1, T2> EachWithout<T1, T2, TExclude>() where T1 : struct where T2 : struct where TExclude : struct
    {
        EnsureUsable();
        int exclude = ComponentId<TExclude>.Value;
        return new(this, exclude == ComponentId<T1>.Value || exclude == ComponentId<T2>.Value ? ExcludeAll : exclude);
    }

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
        if (disposed) return;
        disposed = true;
        storeById = Array.Empty<IStore?>();
        storeList.Clear();
        structureVersion++;
        resources.Clear();
        foreach (var queue in events.Values) queue.ClearAll();
        events.Clear();
        free.Clear();
        Array.Clear(alive, 0, alive.Length);
        Array.Clear(generations, 0, generations.Length);
        count = 0;
    }

    internal void EnsureUsable() => Guard.NotDisposed(disposed, this);

    // 저장소를 먼저 늘리고 슬롯 배열은 새로 만든 뒤 교체한다. 도중 OutOfMemory가 나도 월드 용량은 그대로이고
    // 저장소가 더 클 뿐이라 불변식(저장소 길이 >= 용량)이 깨지지 않는다.
    private void Grow()
    {
        int old = alive.Length;
        int next = (int)Math.Min(maxCapacity, Math.Max(2L * old, old + 1L));
        foreach (var store in storeList) store.Grow(next);
        var nextGenerations = new uint[next];
        Array.Copy(generations, nextGenerations, old);
        Array.Fill(nextGenerations, 1u, old, next - old);
        var nextAlive = new bool[next];
        Array.Copy(alive, nextAlive, old);
        generations = nextGenerations;
        alive = nextAlive;
        for (int i = next - 1; i >= old; i--) free.Push(i);
    }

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

    /// <summary>T 저장소. 이 월드에서 T를 한 번도 저장하지 않았으면 null.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal ComponentStore<T>? StoreOf<T>() where T : struct
    {
        int index = ComponentId<T>.Value;
        var array = storeById;
        // 번호와 저장소 형식은 1:1이다(GetOrCreateStore만 이 칸에 ComponentStore<T>를 넣는다). 봉인 클래스 캐스트라 형식 비교 한 번이다.
        return (uint)index < (uint)array.Length ? (ComponentStore<T>?)array[index] : null;
    }

    private ComponentStore<T> GetOrCreateStore<T>() where T : struct
    {
        var store = StoreOf<T>();
        if (store != null) return store;
        int index = ComponentId<T>.Value;
        if (index >= storeById.Length) Array.Resize(ref storeById, Math.Max(index + 1, storeById.Length * 2));
        store = new ComponentStore<T>(alive.Length);
        storeById[index] = store;
        storeList.Add(store);
        return store;
    }

    internal const int ExcludeNone = -1;
    internal const int ExcludeAll = -2;
    internal int SlotCount => alive.Length;

    /// <summary>번호 componentId 저장소의 존재 배열. 제외 없음(음수) 또는 이 월드에 없는 타입이면 null.</summary>
    internal bool[]? PresentOf(int componentId) =>
        (uint)componentId < (uint)storeById.Length ? storeById[componentId]?.PresentMask : null;

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    internal static void ThrowStructureChanged(World world)
    {
        world.EnsureUsable();
        throw new InvalidOperationException("World structure changed during Each iteration (Create, Destroy, adding Set, Remove, or Flush). Record changes in a CommandBuffer and flush after the loop.");
    }

    internal int StructureVersion => structureVersion;
    internal bool IsDisposed => disposed;
    internal Guid Id => id;
    internal uint[] Generations => generations;

    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    private static void ThrowMissing<T>() => throw new KeyNotFoundException($"Entity has no {typeof(T).Name} component.");
}
