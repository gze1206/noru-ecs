// 이 파일은 포함 타입 수(1~4)별로 같은 모양을 반복한다. 한 곳을 고치면 네 곳을 함께 고친다.

namespace Noru.Ecs.Legacy;

/// <summary>
/// 할당 없는 직접 순회 query. World.Each로 만든다. foreach로 엔티티 하나씩 돌거나(GetEnumerator), Chunks()로 정렬된 Span 구간을 돈다.
/// 저장소 해석과 구조 버전 기록은 열거를 시작할 때 하므로 이 값을 필드에 보관해 매 프레임 다시 써도 된다. 제외 조건은 World.EachWithout으로만 붙는다.
/// 순서는 계약이 아니다(지금은 슬롯 오름차순). 결과 엔티티 집합은 같은 조건의 Query/CopyQuery와 같다.
/// </summary>
public readonly struct EachQuery<T1> where T1 : struct
{
    private readonly World world;
    private readonly int exclude;

    internal EachQuery(World world, int exclude)
    {
        this.world = world;
        this.exclude = exclude;
    }

    /// <summary>엔티티 하나씩 도는 foreach용 열거자. 폐기된 월드면 ObjectDisposedException.</summary>
    public EachEnumerator<T1> GetEnumerator() => new(world, exclude);

    /// <summary>
    /// 매칭 엔티티를 구간(chunk)으로 돈다. 한 구간 안에서는 모든 ItemK Span이 같은 길이로 정렬돼 있어 i번째 원소가 같은 엔티티다.
    /// 구간 길이는 저장 방식과 엔티티 배치에 따라 1 이상 임의다(계약 아님). 폐기된 월드면 ObjectDisposedException.
    /// </summary>
    public EachChunkEnumerator<T1> Chunks() => new(world, exclude);
}

/// <summary>
/// EachQuery의 엔티티 단위 열거자. 매 MoveNext가 시작 때 기록한 구조 버전을 확인해, 순회 중 구조 변경이 있었으면 InvalidOperationException
/// (월드가 폐기됐으면 ObjectDisposedException)을 던진다. Current는 MoveNext가 true를 돌려준 뒤에만 쓰고, 그 ref는 다음 MoveNext 전까지만 쓴다.
/// </summary>
public ref struct EachEnumerator<T1> where T1 : struct
{
    private readonly World? world;
    private readonly int version;
    private readonly int end;
    private readonly T1[]?[]? pages1;
    private readonly bool[]? present1;
    private readonly bool[]? excluded;
    private T1[]? page1;
    private int index;
    private int loadedPage;

    internal EachEnumerator(World world, int exclude)
    {
        this.world = world;
        excluded = null;
        index = -1;
        loadedPage = -1;
        page1 = null;
        if (world == null)
        {
            version = 0;
            end = 0;
            pages1 = null; present1 = null;
            return;
        }
        world.EnsureUsable();
        version = world.StructureVersion;
        var store1 = world.StoreOf<T1>();
        bool empty = store1 == null || exclude == World.ExcludeAll;
        end = empty ? 0 : world.SlotCount;
        pages1 = store1?.Pages; present1 = store1?.Present;
        if (!empty) excluded = world.PresentOf(exclude);
    }

    /// <summary>현재 매칭 엔티티의 핸들과 컴포넌트 ref. MoveNext가 true를 돌려준 뒤에만 쓴다.</summary>
    public readonly EachRow<T1> Current => new(world!, index, index & ComponentStore<T1>.PageMask, page1!);

    /// <summary>다음 매칭 엔티티로 간다. 순회 중 구조 변경이 있었으면 InvalidOperationException.</summary>
    public bool MoveNext()
    {
        var w = world;
        if (w == null) return false;
        if (w.StructureVersion != version) World.ThrowStructureChanged(w);
        var p1 = present1!;
        var ex = excluded;
        int last = end;
        int i = index;
        while (++i < last)
        {
            int page = i >> ComponentStore<T1>.PageShift;
            if (page != loadedPage)
            {
                loadedPage = page;
                page1 = pages1![page];
                if (page1 == null)
                {
                    // 이 페이지에는 매칭이 없다. 다음 페이지로 건너뛴다.
                    i = ((page + 1) << ComponentStore<T1>.PageShift) - 1;
                    continue;
                }
            }
            if (p1[i] && (ex == null || !ex[i]))
            {
                index = i;
                return true;
            }
        }
        index = end;
        return false;
    }
}

/// <summary>
/// EachEnumerator.Current. 컴포넌트 ref는 저장 슬롯을 직접 가리키며(복사 없음) 다음 MoveNext 전까지만 쓴다.
/// 같은 타입을 두 번 넣었으면 두 Item이 같은 슬롯을 가리킨다.
/// </summary>
public readonly ref struct EachRow<T1> where T1 : struct
{
    private readonly World world;
    private readonly int index;
    private readonly int offset;
    private readonly T1[] page1;

    internal EachRow(World world, int index, int offset, T1[] page1)
    {
        this.world = world;
        this.index = index;
        this.offset = offset;
        this.page1 = page1;
    }

    /// <summary>이 엔티티의 핸들. CommandBuffer에 지연 변경을 기록할 때 쓴다.</summary>
    public Entity Entity => new(world.Id, index, world.Generations[index]);

    /// <summary>T1 값의 ref.</summary>
    public ref T1 Item1 => ref page1[offset];
}

/// <summary>
/// EachQuery.Chunks()의 구간 열거자. foreach에 바로 쓴다. 매 MoveNext가 구조 버전을 확인해 순회 중 구조 변경이 있었으면
/// InvalidOperationException(폐기면 ObjectDisposedException)을 던진다. 구간 안을 도는 동안의 구조 변경은 다음 MoveNext에서 잡힌다.
/// </summary>
public ref struct EachChunkEnumerator<T1> where T1 : struct
{
    private readonly World? world;
    private readonly int version;
    private readonly int end;
    private readonly T1[]?[]? pages1;
    private readonly bool[]? present1;
    private readonly bool[]? excluded;
    private T1[]? page1;
    private int loadedPage;
    // 다음 탐색을 시작할 슬롯과 현재 구간(시작 슬롯, 길이).
    private int next;
    private int runStart;
    private int runLength;

    internal EachChunkEnumerator(World world, int exclude)
    {
        this.world = world;
        excluded = null;
        loadedPage = -1;
        next = 0;
        runStart = 0;
        runLength = 0;
        page1 = null;
        if (world == null)
        {
            version = 0;
            end = 0;
            pages1 = null; present1 = null;
            return;
        }
        world.EnsureUsable();
        version = world.StructureVersion;
        var store1 = world.StoreOf<T1>();
        bool empty = store1 == null || exclude == World.ExcludeAll;
        end = empty ? 0 : world.SlotCount;
        pages1 = store1?.Pages; present1 = store1?.Present;
        if (!empty) excluded = world.PresentOf(exclude);
    }

    /// <summary>foreach 패턴용. 자기 자신을 돌려준다.</summary>
    public readonly EachChunkEnumerator<T1> GetEnumerator() => this;

    /// <summary>현재 구간. MoveNext가 true를 돌려준 뒤에만 쓰고, 그 Span은 다음 MoveNext 전까지만 쓴다.</summary>
    public readonly EachChunk<T1> Current
    {
        get
        {
            int offset = runStart & ComponentStore<T1>.PageMask;
            return new EachChunk<T1>(world!, runStart, new Span<T1>(page1, offset, runLength));
        }
    }

    /// <summary>다음 구간으로 간다. 순회 중 구조 변경이 있었으면 InvalidOperationException.</summary>
    public bool MoveNext()
    {
        var w = world;
        if (w == null) return false;
        if (w.StructureVersion != version) World.ThrowStructureChanged(w);
        var p1 = present1!;
        var ex = excluded;
        int last = end;
        int i = next;
        while (i < last)
        {
            int page = i >> ComponentStore<T1>.PageShift;
            if (page != loadedPage)
            {
                loadedPage = page;
                page1 = pages1![page];
                if (page1 == null)
                {
                    // 이 페이지에는 매칭이 없다. 다음 페이지로 건너뛴다.
                    i = (page + 1) << ComponentStore<T1>.PageShift;
                    continue;
                }
            }
            // 구간은 페이지를 넘지 않는다(페이지마다 따로 할당된 배열이라 Span 하나로 이을 수 없다).
            int stop = Math.Min((page + 1) << ComponentStore<T1>.PageShift, last);
            while (i < stop && !(p1[i] && (ex == null || !ex[i]))) i++;
            if (i == stop) continue;
            int start = i;
            while (i < stop && p1[i] && (ex == null || !ex[i])) i++;
            runStart = start;
            runLength = i - start;
            next = i;
            return true;
        }
        next = end;
        runLength = 0;
        return false;
    }
}

/// <summary>
/// 매칭 엔티티의 한 구간. 모든 ItemK는 길이가 Length로 같고 i번째 원소가 같은 엔티티(EntityAt(i))의 저장 슬롯이다(복사 없음).
/// Span은 다음 MoveNext 전까지만 쓴다. 같은 타입을 두 번 넣었으면 두 Span이 같은 메모리다.
/// </summary>
public readonly ref struct EachChunk<T1> where T1 : struct
{
    private readonly World world;
    private readonly int start;

    internal EachChunk(World world, int start, Span<T1> item1)
    {
        this.world = world;
        this.start = start;
        Item1 = item1;
    }

    /// <summary>구간의 엔티티 수(1 이상).</summary>
    public int Length => Item1.Length;

    /// <summary>i번째(0부터) 엔티티의 핸들. 범위를 벗어나면 ArgumentOutOfRangeException.</summary>
    public Entity EntityAt(int i)
    {
        if ((uint)i >= (uint)Item1.Length) throw new ArgumentOutOfRangeException(nameof(i));
        int slot = start + i;
        return new Entity(world.Id, slot, world.Generations[slot]);
    }

    /// <summary>T1 값들. 길이는 Length다.</summary>
    public Span<T1> Item1 { get; }
}

/// <summary>
/// 할당 없는 직접 순회 query. World.Each로 만든다. foreach로 엔티티 하나씩 돌거나(GetEnumerator), Chunks()로 정렬된 Span 구간을 돈다.
/// 저장소 해석과 구조 버전 기록은 열거를 시작할 때 하므로 이 값을 필드에 보관해 매 프레임 다시 써도 된다. 제외 조건은 World.EachWithout으로만 붙는다.
/// 순서는 계약이 아니다(지금은 슬롯 오름차순). 결과 엔티티 집합은 같은 조건의 Query/CopyQuery와 같다.
/// </summary>
public readonly struct EachQuery<T1, T2> where T1 : struct where T2 : struct
{
    private readonly World world;
    private readonly int exclude;

    internal EachQuery(World world, int exclude)
    {
        this.world = world;
        this.exclude = exclude;
    }

    /// <summary>엔티티 하나씩 도는 foreach용 열거자. 폐기된 월드면 ObjectDisposedException.</summary>
    public EachEnumerator<T1, T2> GetEnumerator() => new(world, exclude);

    /// <summary>
    /// 매칭 엔티티를 구간(chunk)으로 돈다. 한 구간 안에서는 모든 ItemK Span이 같은 길이로 정렬돼 있어 i번째 원소가 같은 엔티티다.
    /// 구간 길이는 저장 방식과 엔티티 배치에 따라 1 이상 임의다(계약 아님). 폐기된 월드면 ObjectDisposedException.
    /// </summary>
    public EachChunkEnumerator<T1, T2> Chunks() => new(world, exclude);
}

/// <summary>
/// EachQuery의 엔티티 단위 열거자. 매 MoveNext가 시작 때 기록한 구조 버전을 확인해, 순회 중 구조 변경이 있었으면 InvalidOperationException
/// (월드가 폐기됐으면 ObjectDisposedException)을 던진다. Current는 MoveNext가 true를 돌려준 뒤에만 쓰고, 그 ref는 다음 MoveNext 전까지만 쓴다.
/// </summary>
public ref struct EachEnumerator<T1, T2> where T1 : struct where T2 : struct
{
    private readonly World? world;
    private readonly int version;
    private readonly int end;
    private readonly T1[]?[]? pages1;
    private readonly bool[]? present1;
    private readonly T2[]?[]? pages2;
    private readonly bool[]? present2;
    private readonly bool[]? excluded;
    private T1[]? page1;
    private T2[]? page2;
    private int index;
    private int loadedPage;

    internal EachEnumerator(World world, int exclude)
    {
        this.world = world;
        excluded = null;
        index = -1;
        loadedPage = -1;
        page1 = null;
        page2 = null;
        if (world == null)
        {
            version = 0;
            end = 0;
            pages1 = null; present1 = null;
            pages2 = null; present2 = null;
            return;
        }
        world.EnsureUsable();
        version = world.StructureVersion;
        var store1 = world.StoreOf<T1>();
        var store2 = world.StoreOf<T2>();
        bool empty = store1 == null || store2 == null || exclude == World.ExcludeAll;
        end = empty ? 0 : world.SlotCount;
        pages1 = store1?.Pages; present1 = store1?.Present;
        pages2 = store2?.Pages; present2 = store2?.Present;
        if (!empty) excluded = world.PresentOf(exclude);
    }

    /// <summary>현재 매칭 엔티티의 핸들과 컴포넌트 ref. MoveNext가 true를 돌려준 뒤에만 쓴다.</summary>
    public readonly EachRow<T1, T2> Current => new(world!, index, index & ComponentStore<T1>.PageMask, page1!, page2!);

    /// <summary>다음 매칭 엔티티로 간다. 순회 중 구조 변경이 있었으면 InvalidOperationException.</summary>
    public bool MoveNext()
    {
        var w = world;
        if (w == null) return false;
        if (w.StructureVersion != version) World.ThrowStructureChanged(w);
        var p1 = present1!;
        var p2 = present2!;
        var ex = excluded;
        int last = end;
        int i = index;
        while (++i < last)
        {
            int page = i >> ComponentStore<T1>.PageShift;
            if (page != loadedPage)
            {
                loadedPage = page;
                page1 = pages1![page];
                page2 = pages2![page];
                if (page1 == null || page2 == null)
                {
                    // 이 페이지에는 매칭이 없다. 다음 페이지로 건너뛴다.
                    i = ((page + 1) << ComponentStore<T1>.PageShift) - 1;
                    continue;
                }
            }
            if (p1[i] && p2[i] && (ex == null || !ex[i]))
            {
                index = i;
                return true;
            }
        }
        index = end;
        return false;
    }
}

/// <summary>
/// EachEnumerator.Current. 컴포넌트 ref는 저장 슬롯을 직접 가리키며(복사 없음) 다음 MoveNext 전까지만 쓴다.
/// 같은 타입을 두 번 넣었으면 두 Item이 같은 슬롯을 가리킨다.
/// </summary>
public readonly ref struct EachRow<T1, T2> where T1 : struct where T2 : struct
{
    private readonly World world;
    private readonly int index;
    private readonly int offset;
    private readonly T1[] page1;
    private readonly T2[] page2;

    internal EachRow(World world, int index, int offset, T1[] page1, T2[] page2)
    {
        this.world = world;
        this.index = index;
        this.offset = offset;
        this.page1 = page1;
        this.page2 = page2;
    }

    /// <summary>이 엔티티의 핸들. CommandBuffer에 지연 변경을 기록할 때 쓴다.</summary>
    public Entity Entity => new(world.Id, index, world.Generations[index]);

    /// <summary>T1 값의 ref.</summary>
    public ref T1 Item1 => ref page1[offset];

    /// <summary>T2 값의 ref.</summary>
    public ref T2 Item2 => ref page2[offset];
}

/// <summary>
/// EachQuery.Chunks()의 구간 열거자. foreach에 바로 쓴다. 매 MoveNext가 구조 버전을 확인해 순회 중 구조 변경이 있었으면
/// InvalidOperationException(폐기면 ObjectDisposedException)을 던진다. 구간 안을 도는 동안의 구조 변경은 다음 MoveNext에서 잡힌다.
/// </summary>
public ref struct EachChunkEnumerator<T1, T2> where T1 : struct where T2 : struct
{
    private readonly World? world;
    private readonly int version;
    private readonly int end;
    private readonly T1[]?[]? pages1;
    private readonly bool[]? present1;
    private readonly T2[]?[]? pages2;
    private readonly bool[]? present2;
    private readonly bool[]? excluded;
    private T1[]? page1;
    private T2[]? page2;
    private int loadedPage;
    // 다음 탐색을 시작할 슬롯과 현재 구간(시작 슬롯, 길이).
    private int next;
    private int runStart;
    private int runLength;

    internal EachChunkEnumerator(World world, int exclude)
    {
        this.world = world;
        excluded = null;
        loadedPage = -1;
        next = 0;
        runStart = 0;
        runLength = 0;
        page1 = null;
        page2 = null;
        if (world == null)
        {
            version = 0;
            end = 0;
            pages1 = null; present1 = null;
            pages2 = null; present2 = null;
            return;
        }
        world.EnsureUsable();
        version = world.StructureVersion;
        var store1 = world.StoreOf<T1>();
        var store2 = world.StoreOf<T2>();
        bool empty = store1 == null || store2 == null || exclude == World.ExcludeAll;
        end = empty ? 0 : world.SlotCount;
        pages1 = store1?.Pages; present1 = store1?.Present;
        pages2 = store2?.Pages; present2 = store2?.Present;
        if (!empty) excluded = world.PresentOf(exclude);
    }

    /// <summary>foreach 패턴용. 자기 자신을 돌려준다.</summary>
    public readonly EachChunkEnumerator<T1, T2> GetEnumerator() => this;

    /// <summary>현재 구간. MoveNext가 true를 돌려준 뒤에만 쓰고, 그 Span은 다음 MoveNext 전까지만 쓴다.</summary>
    public readonly EachChunk<T1, T2> Current
    {
        get
        {
            int offset = runStart & ComponentStore<T1>.PageMask;
            return new EachChunk<T1, T2>(world!, runStart, new Span<T1>(page1, offset, runLength), new Span<T2>(page2, offset, runLength));
        }
    }

    /// <summary>다음 구간으로 간다. 순회 중 구조 변경이 있었으면 InvalidOperationException.</summary>
    public bool MoveNext()
    {
        var w = world;
        if (w == null) return false;
        if (w.StructureVersion != version) World.ThrowStructureChanged(w);
        var p1 = present1!;
        var p2 = present2!;
        var ex = excluded;
        int last = end;
        int i = next;
        while (i < last)
        {
            int page = i >> ComponentStore<T1>.PageShift;
            if (page != loadedPage)
            {
                loadedPage = page;
                page1 = pages1![page];
                page2 = pages2![page];
                if (page1 == null || page2 == null)
                {
                    // 이 페이지에는 매칭이 없다. 다음 페이지로 건너뛴다.
                    i = (page + 1) << ComponentStore<T1>.PageShift;
                    continue;
                }
            }
            // 구간은 페이지를 넘지 않는다(페이지마다 따로 할당된 배열이라 Span 하나로 이을 수 없다).
            int stop = Math.Min((page + 1) << ComponentStore<T1>.PageShift, last);
            while (i < stop && !(p1[i] && p2[i] && (ex == null || !ex[i]))) i++;
            if (i == stop) continue;
            int start = i;
            while (i < stop && p1[i] && p2[i] && (ex == null || !ex[i])) i++;
            runStart = start;
            runLength = i - start;
            next = i;
            return true;
        }
        next = end;
        runLength = 0;
        return false;
    }
}

/// <summary>
/// 매칭 엔티티의 한 구간. 모든 ItemK는 길이가 Length로 같고 i번째 원소가 같은 엔티티(EntityAt(i))의 저장 슬롯이다(복사 없음).
/// Span은 다음 MoveNext 전까지만 쓴다. 같은 타입을 두 번 넣었으면 두 Span이 같은 메모리다.
/// </summary>
public readonly ref struct EachChunk<T1, T2> where T1 : struct where T2 : struct
{
    private readonly World world;
    private readonly int start;

    internal EachChunk(World world, int start, Span<T1> item1, Span<T2> item2)
    {
        this.world = world;
        this.start = start;
        Item1 = item1;
        Item2 = item2;
    }

    /// <summary>구간의 엔티티 수(1 이상).</summary>
    public int Length => Item1.Length;

    /// <summary>i번째(0부터) 엔티티의 핸들. 범위를 벗어나면 ArgumentOutOfRangeException.</summary>
    public Entity EntityAt(int i)
    {
        if ((uint)i >= (uint)Item1.Length) throw new ArgumentOutOfRangeException(nameof(i));
        int slot = start + i;
        return new Entity(world.Id, slot, world.Generations[slot]);
    }

    /// <summary>T1 값들. 길이는 Length다.</summary>
    public Span<T1> Item1 { get; }

    /// <summary>T2 값들. 길이는 Length다.</summary>
    public Span<T2> Item2 { get; }
}

/// <summary>
/// 할당 없는 직접 순회 query. World.Each로 만든다. foreach로 엔티티 하나씩 돌거나(GetEnumerator), Chunks()로 정렬된 Span 구간을 돈다.
/// 저장소 해석과 구조 버전 기록은 열거를 시작할 때 하므로 이 값을 필드에 보관해 매 프레임 다시 써도 된다.
/// 순서는 계약이 아니다(지금은 슬롯 오름차순). 결과 엔티티 집합은 같은 조건의 Query/CopyQuery와 같다.
/// </summary>
public readonly struct EachQuery<T1, T2, T3> where T1 : struct where T2 : struct where T3 : struct
{
    private readonly World world;
    private readonly int exclude;

    internal EachQuery(World world, int exclude)
    {
        this.world = world;
        this.exclude = exclude;
    }

    /// <summary>엔티티 하나씩 도는 foreach용 열거자. 폐기된 월드면 ObjectDisposedException.</summary>
    public EachEnumerator<T1, T2, T3> GetEnumerator() => new(world, exclude);

    /// <summary>
    /// 매칭 엔티티를 구간(chunk)으로 돈다. 한 구간 안에서는 모든 ItemK Span이 같은 길이로 정렬돼 있어 i번째 원소가 같은 엔티티다.
    /// 구간 길이는 저장 방식과 엔티티 배치에 따라 1 이상 임의다(계약 아님). 폐기된 월드면 ObjectDisposedException.
    /// </summary>
    public EachChunkEnumerator<T1, T2, T3> Chunks() => new(world, exclude);
}

/// <summary>
/// EachQuery의 엔티티 단위 열거자. 매 MoveNext가 시작 때 기록한 구조 버전을 확인해, 순회 중 구조 변경이 있었으면 InvalidOperationException
/// (월드가 폐기됐으면 ObjectDisposedException)을 던진다. Current는 MoveNext가 true를 돌려준 뒤에만 쓰고, 그 ref는 다음 MoveNext 전까지만 쓴다.
/// </summary>
public ref struct EachEnumerator<T1, T2, T3> where T1 : struct where T2 : struct where T3 : struct
{
    private readonly World? world;
    private readonly int version;
    private readonly int end;
    private readonly T1[]?[]? pages1;
    private readonly bool[]? present1;
    private readonly T2[]?[]? pages2;
    private readonly bool[]? present2;
    private readonly T3[]?[]? pages3;
    private readonly bool[]? present3;
    private readonly bool[]? excluded;
    private T1[]? page1;
    private T2[]? page2;
    private T3[]? page3;
    private int index;
    private int loadedPage;

    internal EachEnumerator(World world, int exclude)
    {
        this.world = world;
        excluded = null;
        index = -1;
        loadedPage = -1;
        page1 = null;
        page2 = null;
        page3 = null;
        if (world == null)
        {
            version = 0;
            end = 0;
            pages1 = null; present1 = null;
            pages2 = null; present2 = null;
            pages3 = null; present3 = null;
            return;
        }
        world.EnsureUsable();
        version = world.StructureVersion;
        var store1 = world.StoreOf<T1>();
        var store2 = world.StoreOf<T2>();
        var store3 = world.StoreOf<T3>();
        bool empty = store1 == null || store2 == null || store3 == null || exclude == World.ExcludeAll;
        end = empty ? 0 : world.SlotCount;
        pages1 = store1?.Pages; present1 = store1?.Present;
        pages2 = store2?.Pages; present2 = store2?.Present;
        pages3 = store3?.Pages; present3 = store3?.Present;
        if (!empty) excluded = world.PresentOf(exclude);
    }

    /// <summary>현재 매칭 엔티티의 핸들과 컴포넌트 ref. MoveNext가 true를 돌려준 뒤에만 쓴다.</summary>
    public readonly EachRow<T1, T2, T3> Current => new(world!, index, index & ComponentStore<T1>.PageMask, page1!, page2!, page3!);

    /// <summary>다음 매칭 엔티티로 간다. 순회 중 구조 변경이 있었으면 InvalidOperationException.</summary>
    public bool MoveNext()
    {
        var w = world;
        if (w == null) return false;
        if (w.StructureVersion != version) World.ThrowStructureChanged(w);
        var p1 = present1!;
        var p2 = present2!;
        var p3 = present3!;
        var ex = excluded;
        int last = end;
        int i = index;
        while (++i < last)
        {
            int page = i >> ComponentStore<T1>.PageShift;
            if (page != loadedPage)
            {
                loadedPage = page;
                page1 = pages1![page];
                page2 = pages2![page];
                page3 = pages3![page];
                if (page1 == null || page2 == null || page3 == null)
                {
                    // 이 페이지에는 매칭이 없다. 다음 페이지로 건너뛴다.
                    i = ((page + 1) << ComponentStore<T1>.PageShift) - 1;
                    continue;
                }
            }
            if (p1[i] && p2[i] && p3[i] && (ex == null || !ex[i]))
            {
                index = i;
                return true;
            }
        }
        index = end;
        return false;
    }
}

/// <summary>
/// EachEnumerator.Current. 컴포넌트 ref는 저장 슬롯을 직접 가리키며(복사 없음) 다음 MoveNext 전까지만 쓴다.
/// 같은 타입을 두 번 넣었으면 두 Item이 같은 슬롯을 가리킨다.
/// </summary>
public readonly ref struct EachRow<T1, T2, T3> where T1 : struct where T2 : struct where T3 : struct
{
    private readonly World world;
    private readonly int index;
    private readonly int offset;
    private readonly T1[] page1;
    private readonly T2[] page2;
    private readonly T3[] page3;

    internal EachRow(World world, int index, int offset, T1[] page1, T2[] page2, T3[] page3)
    {
        this.world = world;
        this.index = index;
        this.offset = offset;
        this.page1 = page1;
        this.page2 = page2;
        this.page3 = page3;
    }

    /// <summary>이 엔티티의 핸들. CommandBuffer에 지연 변경을 기록할 때 쓴다.</summary>
    public Entity Entity => new(world.Id, index, world.Generations[index]);

    /// <summary>T1 값의 ref.</summary>
    public ref T1 Item1 => ref page1[offset];

    /// <summary>T2 값의 ref.</summary>
    public ref T2 Item2 => ref page2[offset];

    /// <summary>T3 값의 ref.</summary>
    public ref T3 Item3 => ref page3[offset];
}

/// <summary>
/// EachQuery.Chunks()의 구간 열거자. foreach에 바로 쓴다. 매 MoveNext가 구조 버전을 확인해 순회 중 구조 변경이 있었으면
/// InvalidOperationException(폐기면 ObjectDisposedException)을 던진다. 구간 안을 도는 동안의 구조 변경은 다음 MoveNext에서 잡힌다.
/// </summary>
public ref struct EachChunkEnumerator<T1, T2, T3> where T1 : struct where T2 : struct where T3 : struct
{
    private readonly World? world;
    private readonly int version;
    private readonly int end;
    private readonly T1[]?[]? pages1;
    private readonly bool[]? present1;
    private readonly T2[]?[]? pages2;
    private readonly bool[]? present2;
    private readonly T3[]?[]? pages3;
    private readonly bool[]? present3;
    private readonly bool[]? excluded;
    private T1[]? page1;
    private T2[]? page2;
    private T3[]? page3;
    private int loadedPage;
    // 다음 탐색을 시작할 슬롯과 현재 구간(시작 슬롯, 길이).
    private int next;
    private int runStart;
    private int runLength;

    internal EachChunkEnumerator(World world, int exclude)
    {
        this.world = world;
        excluded = null;
        loadedPage = -1;
        next = 0;
        runStart = 0;
        runLength = 0;
        page1 = null;
        page2 = null;
        page3 = null;
        if (world == null)
        {
            version = 0;
            end = 0;
            pages1 = null; present1 = null;
            pages2 = null; present2 = null;
            pages3 = null; present3 = null;
            return;
        }
        world.EnsureUsable();
        version = world.StructureVersion;
        var store1 = world.StoreOf<T1>();
        var store2 = world.StoreOf<T2>();
        var store3 = world.StoreOf<T3>();
        bool empty = store1 == null || store2 == null || store3 == null || exclude == World.ExcludeAll;
        end = empty ? 0 : world.SlotCount;
        pages1 = store1?.Pages; present1 = store1?.Present;
        pages2 = store2?.Pages; present2 = store2?.Present;
        pages3 = store3?.Pages; present3 = store3?.Present;
        if (!empty) excluded = world.PresentOf(exclude);
    }

    /// <summary>foreach 패턴용. 자기 자신을 돌려준다.</summary>
    public readonly EachChunkEnumerator<T1, T2, T3> GetEnumerator() => this;

    /// <summary>현재 구간. MoveNext가 true를 돌려준 뒤에만 쓰고, 그 Span은 다음 MoveNext 전까지만 쓴다.</summary>
    public readonly EachChunk<T1, T2, T3> Current
    {
        get
        {
            int offset = runStart & ComponentStore<T1>.PageMask;
            return new EachChunk<T1, T2, T3>(world!, runStart, new Span<T1>(page1, offset, runLength), new Span<T2>(page2, offset, runLength), new Span<T3>(page3, offset, runLength));
        }
    }

    /// <summary>다음 구간으로 간다. 순회 중 구조 변경이 있었으면 InvalidOperationException.</summary>
    public bool MoveNext()
    {
        var w = world;
        if (w == null) return false;
        if (w.StructureVersion != version) World.ThrowStructureChanged(w);
        var p1 = present1!;
        var p2 = present2!;
        var p3 = present3!;
        var ex = excluded;
        int last = end;
        int i = next;
        while (i < last)
        {
            int page = i >> ComponentStore<T1>.PageShift;
            if (page != loadedPage)
            {
                loadedPage = page;
                page1 = pages1![page];
                page2 = pages2![page];
                page3 = pages3![page];
                if (page1 == null || page2 == null || page3 == null)
                {
                    // 이 페이지에는 매칭이 없다. 다음 페이지로 건너뛴다.
                    i = (page + 1) << ComponentStore<T1>.PageShift;
                    continue;
                }
            }
            // 구간은 페이지를 넘지 않는다(페이지마다 따로 할당된 배열이라 Span 하나로 이을 수 없다).
            int stop = Math.Min((page + 1) << ComponentStore<T1>.PageShift, last);
            while (i < stop && !(p1[i] && p2[i] && p3[i] && (ex == null || !ex[i]))) i++;
            if (i == stop) continue;
            int start = i;
            while (i < stop && p1[i] && p2[i] && p3[i] && (ex == null || !ex[i])) i++;
            runStart = start;
            runLength = i - start;
            next = i;
            return true;
        }
        next = end;
        runLength = 0;
        return false;
    }
}

/// <summary>
/// 매칭 엔티티의 한 구간. 모든 ItemK는 길이가 Length로 같고 i번째 원소가 같은 엔티티(EntityAt(i))의 저장 슬롯이다(복사 없음).
/// Span은 다음 MoveNext 전까지만 쓴다. 같은 타입을 두 번 넣었으면 두 Span이 같은 메모리다.
/// </summary>
public readonly ref struct EachChunk<T1, T2, T3> where T1 : struct where T2 : struct where T3 : struct
{
    private readonly World world;
    private readonly int start;

    internal EachChunk(World world, int start, Span<T1> item1, Span<T2> item2, Span<T3> item3)
    {
        this.world = world;
        this.start = start;
        Item1 = item1;
        Item2 = item2;
        Item3 = item3;
    }

    /// <summary>구간의 엔티티 수(1 이상).</summary>
    public int Length => Item1.Length;

    /// <summary>i번째(0부터) 엔티티의 핸들. 범위를 벗어나면 ArgumentOutOfRangeException.</summary>
    public Entity EntityAt(int i)
    {
        if ((uint)i >= (uint)Item1.Length) throw new ArgumentOutOfRangeException(nameof(i));
        int slot = start + i;
        return new Entity(world.Id, slot, world.Generations[slot]);
    }

    /// <summary>T1 값들. 길이는 Length다.</summary>
    public Span<T1> Item1 { get; }

    /// <summary>T2 값들. 길이는 Length다.</summary>
    public Span<T2> Item2 { get; }

    /// <summary>T3 값들. 길이는 Length다.</summary>
    public Span<T3> Item3 { get; }
}

/// <summary>
/// 할당 없는 직접 순회 query. World.Each로 만든다. foreach로 엔티티 하나씩 돌거나(GetEnumerator), Chunks()로 정렬된 Span 구간을 돈다.
/// 저장소 해석과 구조 버전 기록은 열거를 시작할 때 하므로 이 값을 필드에 보관해 매 프레임 다시 써도 된다.
/// 순서는 계약이 아니다(지금은 슬롯 오름차순). 결과 엔티티 집합은 같은 조건의 Query/CopyQuery와 같다.
/// </summary>
public readonly struct EachQuery<T1, T2, T3, T4> where T1 : struct where T2 : struct where T3 : struct where T4 : struct
{
    private readonly World world;
    private readonly int exclude;

    internal EachQuery(World world, int exclude)
    {
        this.world = world;
        this.exclude = exclude;
    }

    /// <summary>엔티티 하나씩 도는 foreach용 열거자. 폐기된 월드면 ObjectDisposedException.</summary>
    public EachEnumerator<T1, T2, T3, T4> GetEnumerator() => new(world, exclude);

    /// <summary>
    /// 매칭 엔티티를 구간(chunk)으로 돈다. 한 구간 안에서는 모든 ItemK Span이 같은 길이로 정렬돼 있어 i번째 원소가 같은 엔티티다.
    /// 구간 길이는 저장 방식과 엔티티 배치에 따라 1 이상 임의다(계약 아님). 폐기된 월드면 ObjectDisposedException.
    /// </summary>
    public EachChunkEnumerator<T1, T2, T3, T4> Chunks() => new(world, exclude);
}

/// <summary>
/// EachQuery의 엔티티 단위 열거자. 매 MoveNext가 시작 때 기록한 구조 버전을 확인해, 순회 중 구조 변경이 있었으면 InvalidOperationException
/// (월드가 폐기됐으면 ObjectDisposedException)을 던진다. Current는 MoveNext가 true를 돌려준 뒤에만 쓰고, 그 ref는 다음 MoveNext 전까지만 쓴다.
/// </summary>
public ref struct EachEnumerator<T1, T2, T3, T4> where T1 : struct where T2 : struct where T3 : struct where T4 : struct
{
    private readonly World? world;
    private readonly int version;
    private readonly int end;
    private readonly T1[]?[]? pages1;
    private readonly bool[]? present1;
    private readonly T2[]?[]? pages2;
    private readonly bool[]? present2;
    private readonly T3[]?[]? pages3;
    private readonly bool[]? present3;
    private readonly T4[]?[]? pages4;
    private readonly bool[]? present4;
    private readonly bool[]? excluded;
    private T1[]? page1;
    private T2[]? page2;
    private T3[]? page3;
    private T4[]? page4;
    private int index;
    private int loadedPage;

    internal EachEnumerator(World world, int exclude)
    {
        this.world = world;
        excluded = null;
        index = -1;
        loadedPage = -1;
        page1 = null;
        page2 = null;
        page3 = null;
        page4 = null;
        if (world == null)
        {
            version = 0;
            end = 0;
            pages1 = null; present1 = null;
            pages2 = null; present2 = null;
            pages3 = null; present3 = null;
            pages4 = null; present4 = null;
            return;
        }
        world.EnsureUsable();
        version = world.StructureVersion;
        var store1 = world.StoreOf<T1>();
        var store2 = world.StoreOf<T2>();
        var store3 = world.StoreOf<T3>();
        var store4 = world.StoreOf<T4>();
        bool empty = store1 == null || store2 == null || store3 == null || store4 == null || exclude == World.ExcludeAll;
        end = empty ? 0 : world.SlotCount;
        pages1 = store1?.Pages; present1 = store1?.Present;
        pages2 = store2?.Pages; present2 = store2?.Present;
        pages3 = store3?.Pages; present3 = store3?.Present;
        pages4 = store4?.Pages; present4 = store4?.Present;
        if (!empty) excluded = world.PresentOf(exclude);
    }

    /// <summary>현재 매칭 엔티티의 핸들과 컴포넌트 ref. MoveNext가 true를 돌려준 뒤에만 쓴다.</summary>
    public readonly EachRow<T1, T2, T3, T4> Current => new(world!, index, index & ComponentStore<T1>.PageMask, page1!, page2!, page3!, page4!);

    /// <summary>다음 매칭 엔티티로 간다. 순회 중 구조 변경이 있었으면 InvalidOperationException.</summary>
    public bool MoveNext()
    {
        var w = world;
        if (w == null) return false;
        if (w.StructureVersion != version) World.ThrowStructureChanged(w);
        var p1 = present1!;
        var p2 = present2!;
        var p3 = present3!;
        var p4 = present4!;
        var ex = excluded;
        int last = end;
        int i = index;
        while (++i < last)
        {
            int page = i >> ComponentStore<T1>.PageShift;
            if (page != loadedPage)
            {
                loadedPage = page;
                page1 = pages1![page];
                page2 = pages2![page];
                page3 = pages3![page];
                page4 = pages4![page];
                if (page1 == null || page2 == null || page3 == null || page4 == null)
                {
                    // 이 페이지에는 매칭이 없다. 다음 페이지로 건너뛴다.
                    i = ((page + 1) << ComponentStore<T1>.PageShift) - 1;
                    continue;
                }
            }
            if (p1[i] && p2[i] && p3[i] && p4[i] && (ex == null || !ex[i]))
            {
                index = i;
                return true;
            }
        }
        index = end;
        return false;
    }
}

/// <summary>
/// EachEnumerator.Current. 컴포넌트 ref는 저장 슬롯을 직접 가리키며(복사 없음) 다음 MoveNext 전까지만 쓴다.
/// 같은 타입을 두 번 넣었으면 두 Item이 같은 슬롯을 가리킨다.
/// </summary>
public readonly ref struct EachRow<T1, T2, T3, T4> where T1 : struct where T2 : struct where T3 : struct where T4 : struct
{
    private readonly World world;
    private readonly int index;
    private readonly int offset;
    private readonly T1[] page1;
    private readonly T2[] page2;
    private readonly T3[] page3;
    private readonly T4[] page4;

    internal EachRow(World world, int index, int offset, T1[] page1, T2[] page2, T3[] page3, T4[] page4)
    {
        this.world = world;
        this.index = index;
        this.offset = offset;
        this.page1 = page1;
        this.page2 = page2;
        this.page3 = page3;
        this.page4 = page4;
    }

    /// <summary>이 엔티티의 핸들. CommandBuffer에 지연 변경을 기록할 때 쓴다.</summary>
    public Entity Entity => new(world.Id, index, world.Generations[index]);

    /// <summary>T1 값의 ref.</summary>
    public ref T1 Item1 => ref page1[offset];

    /// <summary>T2 값의 ref.</summary>
    public ref T2 Item2 => ref page2[offset];

    /// <summary>T3 값의 ref.</summary>
    public ref T3 Item3 => ref page3[offset];

    /// <summary>T4 값의 ref.</summary>
    public ref T4 Item4 => ref page4[offset];
}

/// <summary>
/// EachQuery.Chunks()의 구간 열거자. foreach에 바로 쓴다. 매 MoveNext가 구조 버전을 확인해 순회 중 구조 변경이 있었으면
/// InvalidOperationException(폐기면 ObjectDisposedException)을 던진다. 구간 안을 도는 동안의 구조 변경은 다음 MoveNext에서 잡힌다.
/// </summary>
public ref struct EachChunkEnumerator<T1, T2, T3, T4> where T1 : struct where T2 : struct where T3 : struct where T4 : struct
{
    private readonly World? world;
    private readonly int version;
    private readonly int end;
    private readonly T1[]?[]? pages1;
    private readonly bool[]? present1;
    private readonly T2[]?[]? pages2;
    private readonly bool[]? present2;
    private readonly T3[]?[]? pages3;
    private readonly bool[]? present3;
    private readonly T4[]?[]? pages4;
    private readonly bool[]? present4;
    private readonly bool[]? excluded;
    private T1[]? page1;
    private T2[]? page2;
    private T3[]? page3;
    private T4[]? page4;
    private int loadedPage;
    // 다음 탐색을 시작할 슬롯과 현재 구간(시작 슬롯, 길이).
    private int next;
    private int runStart;
    private int runLength;

    internal EachChunkEnumerator(World world, int exclude)
    {
        this.world = world;
        excluded = null;
        loadedPage = -1;
        next = 0;
        runStart = 0;
        runLength = 0;
        page1 = null;
        page2 = null;
        page3 = null;
        page4 = null;
        if (world == null)
        {
            version = 0;
            end = 0;
            pages1 = null; present1 = null;
            pages2 = null; present2 = null;
            pages3 = null; present3 = null;
            pages4 = null; present4 = null;
            return;
        }
        world.EnsureUsable();
        version = world.StructureVersion;
        var store1 = world.StoreOf<T1>();
        var store2 = world.StoreOf<T2>();
        var store3 = world.StoreOf<T3>();
        var store4 = world.StoreOf<T4>();
        bool empty = store1 == null || store2 == null || store3 == null || store4 == null || exclude == World.ExcludeAll;
        end = empty ? 0 : world.SlotCount;
        pages1 = store1?.Pages; present1 = store1?.Present;
        pages2 = store2?.Pages; present2 = store2?.Present;
        pages3 = store3?.Pages; present3 = store3?.Present;
        pages4 = store4?.Pages; present4 = store4?.Present;
        if (!empty) excluded = world.PresentOf(exclude);
    }

    /// <summary>foreach 패턴용. 자기 자신을 돌려준다.</summary>
    public readonly EachChunkEnumerator<T1, T2, T3, T4> GetEnumerator() => this;

    /// <summary>현재 구간. MoveNext가 true를 돌려준 뒤에만 쓰고, 그 Span은 다음 MoveNext 전까지만 쓴다.</summary>
    public readonly EachChunk<T1, T2, T3, T4> Current
    {
        get
        {
            int offset = runStart & ComponentStore<T1>.PageMask;
            return new EachChunk<T1, T2, T3, T4>(world!, runStart, new Span<T1>(page1, offset, runLength), new Span<T2>(page2, offset, runLength), new Span<T3>(page3, offset, runLength), new Span<T4>(page4, offset, runLength));
        }
    }

    /// <summary>다음 구간으로 간다. 순회 중 구조 변경이 있었으면 InvalidOperationException.</summary>
    public bool MoveNext()
    {
        var w = world;
        if (w == null) return false;
        if (w.StructureVersion != version) World.ThrowStructureChanged(w);
        var p1 = present1!;
        var p2 = present2!;
        var p3 = present3!;
        var p4 = present4!;
        var ex = excluded;
        int last = end;
        int i = next;
        while (i < last)
        {
            int page = i >> ComponentStore<T1>.PageShift;
            if (page != loadedPage)
            {
                loadedPage = page;
                page1 = pages1![page];
                page2 = pages2![page];
                page3 = pages3![page];
                page4 = pages4![page];
                if (page1 == null || page2 == null || page3 == null || page4 == null)
                {
                    // 이 페이지에는 매칭이 없다. 다음 페이지로 건너뛴다.
                    i = (page + 1) << ComponentStore<T1>.PageShift;
                    continue;
                }
            }
            // 구간은 페이지를 넘지 않는다(페이지마다 따로 할당된 배열이라 Span 하나로 이을 수 없다).
            int stop = Math.Min((page + 1) << ComponentStore<T1>.PageShift, last);
            while (i < stop && !(p1[i] && p2[i] && p3[i] && p4[i] && (ex == null || !ex[i]))) i++;
            if (i == stop) continue;
            int start = i;
            while (i < stop && p1[i] && p2[i] && p3[i] && p4[i] && (ex == null || !ex[i])) i++;
            runStart = start;
            runLength = i - start;
            next = i;
            return true;
        }
        next = end;
        runLength = 0;
        return false;
    }
}

/// <summary>
/// 매칭 엔티티의 한 구간. 모든 ItemK는 길이가 Length로 같고 i번째 원소가 같은 엔티티(EntityAt(i))의 저장 슬롯이다(복사 없음).
/// Span은 다음 MoveNext 전까지만 쓴다. 같은 타입을 두 번 넣었으면 두 Span이 같은 메모리다.
/// </summary>
public readonly ref struct EachChunk<T1, T2, T3, T4> where T1 : struct where T2 : struct where T3 : struct where T4 : struct
{
    private readonly World world;
    private readonly int start;

    internal EachChunk(World world, int start, Span<T1> item1, Span<T2> item2, Span<T3> item3, Span<T4> item4)
    {
        this.world = world;
        this.start = start;
        Item1 = item1;
        Item2 = item2;
        Item3 = item3;
        Item4 = item4;
    }

    /// <summary>구간의 엔티티 수(1 이상).</summary>
    public int Length => Item1.Length;

    /// <summary>i번째(0부터) 엔티티의 핸들. 범위를 벗어나면 ArgumentOutOfRangeException.</summary>
    public Entity EntityAt(int i)
    {
        if ((uint)i >= (uint)Item1.Length) throw new ArgumentOutOfRangeException(nameof(i));
        int slot = start + i;
        return new Entity(world.Id, slot, world.Generations[slot]);
    }

    /// <summary>T1 값들. 길이는 Length다.</summary>
    public Span<T1> Item1 { get; }

    /// <summary>T2 값들. 길이는 Length다.</summary>
    public Span<T2> Item2 { get; }

    /// <summary>T3 값들. 길이는 Length다.</summary>
    public Span<T3> Item3 { get; }

    /// <summary>T4 값들. 길이는 Length다.</summary>
    public Span<T4> Item4 { get; }
}
