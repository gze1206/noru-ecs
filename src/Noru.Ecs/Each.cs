// 이 파일은 scripts/gen-each.py가 만든다. 포함 타입 수(1~4)별로 같은 모양을 반복한다. 고칠 때는 생성기를 고치고 다시 만든다.

namespace Noru.Ecs;

/// <summary>
/// 할당 없는 직접 순회 query. World.Each로 만든다. foreach로 엔티티 하나씩 돌거나(GetEnumerator), Chunks()로 정렬된 Span 구간을 돈다.
/// 일치 아키타입 목록은 월드가 조합마다 캐시하고, 새 아키타입 반영과 구조 버전 기록은 열거를 시작할 때 하므로 이 값을 필드에 보관해 매 프레임 다시 써도 된다.
/// 제외 조건은 World.EachWithout으로만 붙는다. 순서는 계약이 아니다(지금은 아키타입, 청크, 행 순서). 결과 엔티티 집합은 같은 조건의 Query/CopyQuery와 같다.
/// </summary>
public readonly struct EachQuery<T1> where T1 : struct
{
    private readonly World world;
    private readonly QueryCache cache;

    internal EachQuery(World world, QueryCache cache)
    {
        this.world = world;
        this.cache = cache;
    }

    /// <summary>엔티티 하나씩 도는 foreach용 열거자. 폐기된 월드면 ObjectDisposedException.</summary>
    public EachEnumerator<T1> GetEnumerator() => new(world, cache);

    /// <summary>
    /// 매칭 엔티티를 구간(chunk)으로 돈다. 한 구간 안에서는 모든 ItemK Span이 같은 길이로 정렬돼 있어 i번째 원소가 같은 엔티티다.
    /// 구간 길이는 저장 방식과 엔티티 배치에 따라 1 이상 임의다(계약 아님. 지금은 아키타입 청크 하나가 구간 하나다). 폐기된 월드면 ObjectDisposedException.
    /// </summary>
    public EachChunkEnumerator<T1> Chunks() => new(world, cache);
}

/// <summary>
/// EachQuery의 엔티티 단위 열거자. 매 MoveNext가 시작 때 기록한 구조 버전을 확인해, 순회 중 구조 변경이 있었으면 InvalidOperationException
/// (월드가 폐기됐으면 ObjectDisposedException)을 던진다. Current는 MoveNext가 true를 돌려준 뒤에만 쓰고, 그 ref는 다음 MoveNext 전까지만 쓴다.
/// </summary>
public ref struct EachEnumerator<T1> where T1 : struct
{
    private readonly World? world;
    private readonly int version;
    private readonly Archetype[]? matches;
    private readonly int[]? columns;
    private readonly int matchCount;
    private int match;
    private int chunkIndex;
    private EntityRef[]? entities;
    private T1[]? items1;
    private int row;
    private int rowCount;

    internal EachEnumerator(World world, QueryCache cache)
    {
        this.world = world;
        match = -1;
        chunkIndex = -1;
        entities = null;
        items1 = null;
        row = 0;
        rowCount = 0;
        if (world == null)
        {
            version = 0;
            matches = null;
            columns = null;
            matchCount = 0;
            return;
        }
        world.EnsureUsable();
        version = world.StructureVersion;
        cache.Refresh(world.Archetypes);
        matches = cache.Matches;
        columns = cache.Columns;
        matchCount = cache.Count;
    }

    /// <summary>현재 매칭 엔티티의 핸들과 컴포넌트 ref. MoveNext가 true를 돌려준 뒤에만 쓴다.</summary>
    public readonly EachRow<T1> Current => new(world!, entities!, row, items1!);

    /// <summary>다음 매칭 엔티티로 간다. 순회 중 구조 변경이 있었으면 InvalidOperationException.</summary>
    public bool MoveNext()
    {
        var w = world;
        if (w == null) return false;
        if (w.StructureVersion != version) World.ThrowStructureChanged(w);
        if (++row < rowCount) return true;
        return NextChunk();
    }

    private bool NextChunk()
    {
        while (true)
        {
            if ((uint)match < (uint)matchCount)
            {
                var archetype = matches![match];
                if (++chunkIndex < archetype.ChunkCount)
                {
                    var chunk = archetype.Chunks[chunkIndex]!;
                    var cols = chunk.Columns;
                    int at = match * 1;
                    items1 = (T1[])cols[columns![at + 0]];
                    entities = chunk.Entities;
                    row = 0;
                    rowCount = chunk.Count;
                    return true;
                }
            }
            if (++match >= matchCount)
            {
                match = matchCount;
                row = 0;
                rowCount = 0;
                return false;
            }
            chunkIndex = -1;
        }
    }
}

/// <summary>
/// EachEnumerator.Current. 컴포넌트 ref는 저장 칸을 직접 가리키며(복사 없음) 다음 MoveNext 전까지만 쓴다.
/// 같은 타입을 두 번 넣었으면 두 Item이 같은 칸을 가리킨다.
/// </summary>
public readonly ref struct EachRow<T1> where T1 : struct
{
    private readonly World world;
    private readonly EntityRef[] entities;
    private readonly int row;
    private readonly T1[] items1;

    internal EachRow(World world, EntityRef[] entities, int row, T1[] items1)
    {
        this.world = world;
        this.entities = entities;
        this.row = row;
        this.items1 = items1;
    }

    /// <summary>이 엔티티의 핸들. CommandBuffer에 지연 변경을 기록할 때 쓴다.</summary>
    public Entity Entity
    {
        get
        {
            var e = entities[row];
            return new(world.Id, e.Index, e.Generation);
        }
    }

    /// <summary>T1 값의 ref.</summary>
    public ref T1 Item1 => ref items1[row];
}

/// <summary>
/// EachQuery.Chunks()의 구간 열거자. foreach에 바로 쓴다. 매 MoveNext가 구조 버전을 확인해 순회 중 구조 변경이 있었으면
/// InvalidOperationException(폐기면 ObjectDisposedException)을 던진다. 구간 안을 도는 동안의 구조 변경은 다음 MoveNext에서 잡힌다.
/// </summary>
public ref struct EachChunkEnumerator<T1> where T1 : struct
{
    private readonly World? world;
    private readonly int version;
    private readonly Archetype[]? matches;
    private readonly int[]? columns;
    private readonly int matchCount;
    private int match;
    private int chunkIndex;
    private EntityRef[]? entities;
    private T1[]? items1;
    private int length;

    internal EachChunkEnumerator(World world, QueryCache cache)
    {
        this.world = world;
        match = -1;
        chunkIndex = -1;
        entities = null;
        items1 = null;
        length = 0;
        if (world == null)
        {
            version = 0;
            matches = null;
            columns = null;
            matchCount = 0;
            return;
        }
        world.EnsureUsable();
        version = world.StructureVersion;
        cache.Refresh(world.Archetypes);
        matches = cache.Matches;
        columns = cache.Columns;
        matchCount = cache.Count;
    }

    /// <summary>foreach 패턴용. 자기 자신을 돌려준다.</summary>
    public readonly EachChunkEnumerator<T1> GetEnumerator() => this;

    /// <summary>현재 구간. MoveNext가 true를 돌려준 뒤에만 쓰고, 그 Span은 다음 MoveNext 전까지만 쓴다.</summary>
    public readonly EachChunk<T1> Current =>
        new(world!, entities!, new Span<T1>(items1, 0, length));

    /// <summary>다음 구간으로 간다. 순회 중 구조 변경이 있었으면 InvalidOperationException.</summary>
    public bool MoveNext()
    {
        var w = world;
        if (w == null) return false;
        if (w.StructureVersion != version) World.ThrowStructureChanged(w);
        while (true)
        {
            if ((uint)match < (uint)matchCount)
            {
                var archetype = matches![match];
                if (++chunkIndex < archetype.ChunkCount)
                {
                    // 활성 청크는 모두 1행 이상이다(마지막 청크가 비면 활성 청크 수를 줄인다).
                    var chunk = archetype.Chunks[chunkIndex]!;
                    var cols = chunk.Columns;
                    int at = match * 1;
                    items1 = (T1[])cols[columns![at + 0]];
                    entities = chunk.Entities;
                    length = chunk.Count;
                    return true;
                }
            }
            if (++match >= matchCount)
            {
                match = matchCount;
                length = 0;
                return false;
            }
            chunkIndex = -1;
        }
    }
}

/// <summary>
/// 매칭 엔티티의 한 구간. 모든 ItemK는 길이가 Length로 같고 i번째 원소가 같은 엔티티(EntityAt(i))의 저장 칸이다(복사 없음).
/// Span은 다음 MoveNext 전까지만 쓴다. 같은 타입을 두 번 넣었으면 두 Span이 같은 메모리다.
/// </summary>
public readonly ref struct EachChunk<T1> where T1 : struct
{
    private readonly World world;
    private readonly EntityRef[] entities;

    internal EachChunk(World world, EntityRef[] entities, Span<T1> item1)
    {
        this.world = world;
        this.entities = entities;
        Item1 = item1;
    }

    /// <summary>구간의 엔티티 수(1 이상).</summary>
    public int Length => Item1.Length;

    /// <summary>i번째(0부터) 엔티티의 핸들. 범위를 벗어나면 ArgumentOutOfRangeException.</summary>
    public Entity EntityAt(int i)
    {
        if ((uint)i >= (uint)Item1.Length) throw new ArgumentOutOfRangeException(nameof(i));
        var e = entities[i];
        return new Entity(world.Id, e.Index, e.Generation);
    }

    /// <summary>T1 값들. 길이는 Length다.</summary>
    public Span<T1> Item1 { get; }
}

/// <summary>
/// 할당 없는 직접 순회 query. World.Each로 만든다. foreach로 엔티티 하나씩 돌거나(GetEnumerator), Chunks()로 정렬된 Span 구간을 돈다.
/// 일치 아키타입 목록은 월드가 조합마다 캐시하고, 새 아키타입 반영과 구조 버전 기록은 열거를 시작할 때 하므로 이 값을 필드에 보관해 매 프레임 다시 써도 된다.
/// 제외 조건은 World.EachWithout으로만 붙는다. 순서는 계약이 아니다(지금은 아키타입, 청크, 행 순서). 결과 엔티티 집합은 같은 조건의 Query/CopyQuery와 같다.
/// </summary>
public readonly struct EachQuery<T1, T2> where T1 : struct where T2 : struct
{
    private readonly World world;
    private readonly QueryCache cache;

    internal EachQuery(World world, QueryCache cache)
    {
        this.world = world;
        this.cache = cache;
    }

    /// <summary>엔티티 하나씩 도는 foreach용 열거자. 폐기된 월드면 ObjectDisposedException.</summary>
    public EachEnumerator<T1, T2> GetEnumerator() => new(world, cache);

    /// <summary>
    /// 매칭 엔티티를 구간(chunk)으로 돈다. 한 구간 안에서는 모든 ItemK Span이 같은 길이로 정렬돼 있어 i번째 원소가 같은 엔티티다.
    /// 구간 길이는 저장 방식과 엔티티 배치에 따라 1 이상 임의다(계약 아님. 지금은 아키타입 청크 하나가 구간 하나다). 폐기된 월드면 ObjectDisposedException.
    /// </summary>
    public EachChunkEnumerator<T1, T2> Chunks() => new(world, cache);
}

/// <summary>
/// EachQuery의 엔티티 단위 열거자. 매 MoveNext가 시작 때 기록한 구조 버전을 확인해, 순회 중 구조 변경이 있었으면 InvalidOperationException
/// (월드가 폐기됐으면 ObjectDisposedException)을 던진다. Current는 MoveNext가 true를 돌려준 뒤에만 쓰고, 그 ref는 다음 MoveNext 전까지만 쓴다.
/// </summary>
public ref struct EachEnumerator<T1, T2> where T1 : struct where T2 : struct
{
    private readonly World? world;
    private readonly int version;
    private readonly Archetype[]? matches;
    private readonly int[]? columns;
    private readonly int matchCount;
    private int match;
    private int chunkIndex;
    private EntityRef[]? entities;
    private T1[]? items1;
    private T2[]? items2;
    private int row;
    private int rowCount;

    internal EachEnumerator(World world, QueryCache cache)
    {
        this.world = world;
        match = -1;
        chunkIndex = -1;
        entities = null;
        items1 = null;
        items2 = null;
        row = 0;
        rowCount = 0;
        if (world == null)
        {
            version = 0;
            matches = null;
            columns = null;
            matchCount = 0;
            return;
        }
        world.EnsureUsable();
        version = world.StructureVersion;
        cache.Refresh(world.Archetypes);
        matches = cache.Matches;
        columns = cache.Columns;
        matchCount = cache.Count;
    }

    /// <summary>현재 매칭 엔티티의 핸들과 컴포넌트 ref. MoveNext가 true를 돌려준 뒤에만 쓴다.</summary>
    public readonly EachRow<T1, T2> Current => new(world!, entities!, row, items1!, items2!);

    /// <summary>다음 매칭 엔티티로 간다. 순회 중 구조 변경이 있었으면 InvalidOperationException.</summary>
    public bool MoveNext()
    {
        var w = world;
        if (w == null) return false;
        if (w.StructureVersion != version) World.ThrowStructureChanged(w);
        if (++row < rowCount) return true;
        return NextChunk();
    }

    private bool NextChunk()
    {
        while (true)
        {
            if ((uint)match < (uint)matchCount)
            {
                var archetype = matches![match];
                if (++chunkIndex < archetype.ChunkCount)
                {
                    var chunk = archetype.Chunks[chunkIndex]!;
                    var cols = chunk.Columns;
                    int at = match * 2;
                    items1 = (T1[])cols[columns![at + 0]];
                    items2 = (T2[])cols[columns![at + 1]];
                    entities = chunk.Entities;
                    row = 0;
                    rowCount = chunk.Count;
                    return true;
                }
            }
            if (++match >= matchCount)
            {
                match = matchCount;
                row = 0;
                rowCount = 0;
                return false;
            }
            chunkIndex = -1;
        }
    }
}

/// <summary>
/// EachEnumerator.Current. 컴포넌트 ref는 저장 칸을 직접 가리키며(복사 없음) 다음 MoveNext 전까지만 쓴다.
/// 같은 타입을 두 번 넣었으면 두 Item이 같은 칸을 가리킨다.
/// </summary>
public readonly ref struct EachRow<T1, T2> where T1 : struct where T2 : struct
{
    private readonly World world;
    private readonly EntityRef[] entities;
    private readonly int row;
    private readonly T1[] items1;
    private readonly T2[] items2;

    internal EachRow(World world, EntityRef[] entities, int row, T1[] items1, T2[] items2)
    {
        this.world = world;
        this.entities = entities;
        this.row = row;
        this.items1 = items1;
        this.items2 = items2;
    }

    /// <summary>이 엔티티의 핸들. CommandBuffer에 지연 변경을 기록할 때 쓴다.</summary>
    public Entity Entity
    {
        get
        {
            var e = entities[row];
            return new(world.Id, e.Index, e.Generation);
        }
    }

    /// <summary>T1 값의 ref.</summary>
    public ref T1 Item1 => ref items1[row];

    /// <summary>T2 값의 ref.</summary>
    public ref T2 Item2 => ref items2[row];
}

/// <summary>
/// EachQuery.Chunks()의 구간 열거자. foreach에 바로 쓴다. 매 MoveNext가 구조 버전을 확인해 순회 중 구조 변경이 있었으면
/// InvalidOperationException(폐기면 ObjectDisposedException)을 던진다. 구간 안을 도는 동안의 구조 변경은 다음 MoveNext에서 잡힌다.
/// </summary>
public ref struct EachChunkEnumerator<T1, T2> where T1 : struct where T2 : struct
{
    private readonly World? world;
    private readonly int version;
    private readonly Archetype[]? matches;
    private readonly int[]? columns;
    private readonly int matchCount;
    private int match;
    private int chunkIndex;
    private EntityRef[]? entities;
    private T1[]? items1;
    private T2[]? items2;
    private int length;

    internal EachChunkEnumerator(World world, QueryCache cache)
    {
        this.world = world;
        match = -1;
        chunkIndex = -1;
        entities = null;
        items1 = null;
        items2 = null;
        length = 0;
        if (world == null)
        {
            version = 0;
            matches = null;
            columns = null;
            matchCount = 0;
            return;
        }
        world.EnsureUsable();
        version = world.StructureVersion;
        cache.Refresh(world.Archetypes);
        matches = cache.Matches;
        columns = cache.Columns;
        matchCount = cache.Count;
    }

    /// <summary>foreach 패턴용. 자기 자신을 돌려준다.</summary>
    public readonly EachChunkEnumerator<T1, T2> GetEnumerator() => this;

    /// <summary>현재 구간. MoveNext가 true를 돌려준 뒤에만 쓰고, 그 Span은 다음 MoveNext 전까지만 쓴다.</summary>
    public readonly EachChunk<T1, T2> Current =>
        new(world!, entities!, new Span<T1>(items1, 0, length), new Span<T2>(items2, 0, length));

    /// <summary>다음 구간으로 간다. 순회 중 구조 변경이 있었으면 InvalidOperationException.</summary>
    public bool MoveNext()
    {
        var w = world;
        if (w == null) return false;
        if (w.StructureVersion != version) World.ThrowStructureChanged(w);
        while (true)
        {
            if ((uint)match < (uint)matchCount)
            {
                var archetype = matches![match];
                if (++chunkIndex < archetype.ChunkCount)
                {
                    // 활성 청크는 모두 1행 이상이다(마지막 청크가 비면 활성 청크 수를 줄인다).
                    var chunk = archetype.Chunks[chunkIndex]!;
                    var cols = chunk.Columns;
                    int at = match * 2;
                    items1 = (T1[])cols[columns![at + 0]];
                    items2 = (T2[])cols[columns![at + 1]];
                    entities = chunk.Entities;
                    length = chunk.Count;
                    return true;
                }
            }
            if (++match >= matchCount)
            {
                match = matchCount;
                length = 0;
                return false;
            }
            chunkIndex = -1;
        }
    }
}

/// <summary>
/// 매칭 엔티티의 한 구간. 모든 ItemK는 길이가 Length로 같고 i번째 원소가 같은 엔티티(EntityAt(i))의 저장 칸이다(복사 없음).
/// Span은 다음 MoveNext 전까지만 쓴다. 같은 타입을 두 번 넣었으면 두 Span이 같은 메모리다.
/// </summary>
public readonly ref struct EachChunk<T1, T2> where T1 : struct where T2 : struct
{
    private readonly World world;
    private readonly EntityRef[] entities;

    internal EachChunk(World world, EntityRef[] entities, Span<T1> item1, Span<T2> item2)
    {
        this.world = world;
        this.entities = entities;
        Item1 = item1;
        Item2 = item2;
    }

    /// <summary>구간의 엔티티 수(1 이상).</summary>
    public int Length => Item1.Length;

    /// <summary>i번째(0부터) 엔티티의 핸들. 범위를 벗어나면 ArgumentOutOfRangeException.</summary>
    public Entity EntityAt(int i)
    {
        if ((uint)i >= (uint)Item1.Length) throw new ArgumentOutOfRangeException(nameof(i));
        var e = entities[i];
        return new Entity(world.Id, e.Index, e.Generation);
    }

    /// <summary>T1 값들. 길이는 Length다.</summary>
    public Span<T1> Item1 { get; }

    /// <summary>T2 값들. 길이는 Length다.</summary>
    public Span<T2> Item2 { get; }
}

/// <summary>
/// 할당 없는 직접 순회 query. World.Each로 만든다. foreach로 엔티티 하나씩 돌거나(GetEnumerator), Chunks()로 정렬된 Span 구간을 돈다.
/// 일치 아키타입 목록은 월드가 조합마다 캐시하고, 새 아키타입 반영과 구조 버전 기록은 열거를 시작할 때 하므로 이 값을 필드에 보관해 매 프레임 다시 써도 된다.
/// 제외 조건은 World.EachWithout으로만 붙는다. 순서는 계약이 아니다(지금은 아키타입, 청크, 행 순서). 결과 엔티티 집합은 같은 조건의 Query/CopyQuery와 같다.
/// </summary>
public readonly struct EachQuery<T1, T2, T3> where T1 : struct where T2 : struct where T3 : struct
{
    private readonly World world;
    private readonly QueryCache cache;

    internal EachQuery(World world, QueryCache cache)
    {
        this.world = world;
        this.cache = cache;
    }

    /// <summary>엔티티 하나씩 도는 foreach용 열거자. 폐기된 월드면 ObjectDisposedException.</summary>
    public EachEnumerator<T1, T2, T3> GetEnumerator() => new(world, cache);

    /// <summary>
    /// 매칭 엔티티를 구간(chunk)으로 돈다. 한 구간 안에서는 모든 ItemK Span이 같은 길이로 정렬돼 있어 i번째 원소가 같은 엔티티다.
    /// 구간 길이는 저장 방식과 엔티티 배치에 따라 1 이상 임의다(계약 아님. 지금은 아키타입 청크 하나가 구간 하나다). 폐기된 월드면 ObjectDisposedException.
    /// </summary>
    public EachChunkEnumerator<T1, T2, T3> Chunks() => new(world, cache);
}

/// <summary>
/// EachQuery의 엔티티 단위 열거자. 매 MoveNext가 시작 때 기록한 구조 버전을 확인해, 순회 중 구조 변경이 있었으면 InvalidOperationException
/// (월드가 폐기됐으면 ObjectDisposedException)을 던진다. Current는 MoveNext가 true를 돌려준 뒤에만 쓰고, 그 ref는 다음 MoveNext 전까지만 쓴다.
/// </summary>
public ref struct EachEnumerator<T1, T2, T3> where T1 : struct where T2 : struct where T3 : struct
{
    private readonly World? world;
    private readonly int version;
    private readonly Archetype[]? matches;
    private readonly int[]? columns;
    private readonly int matchCount;
    private int match;
    private int chunkIndex;
    private EntityRef[]? entities;
    private T1[]? items1;
    private T2[]? items2;
    private T3[]? items3;
    private int row;
    private int rowCount;

    internal EachEnumerator(World world, QueryCache cache)
    {
        this.world = world;
        match = -1;
        chunkIndex = -1;
        entities = null;
        items1 = null;
        items2 = null;
        items3 = null;
        row = 0;
        rowCount = 0;
        if (world == null)
        {
            version = 0;
            matches = null;
            columns = null;
            matchCount = 0;
            return;
        }
        world.EnsureUsable();
        version = world.StructureVersion;
        cache.Refresh(world.Archetypes);
        matches = cache.Matches;
        columns = cache.Columns;
        matchCount = cache.Count;
    }

    /// <summary>현재 매칭 엔티티의 핸들과 컴포넌트 ref. MoveNext가 true를 돌려준 뒤에만 쓴다.</summary>
    public readonly EachRow<T1, T2, T3> Current => new(world!, entities!, row, items1!, items2!, items3!);

    /// <summary>다음 매칭 엔티티로 간다. 순회 중 구조 변경이 있었으면 InvalidOperationException.</summary>
    public bool MoveNext()
    {
        var w = world;
        if (w == null) return false;
        if (w.StructureVersion != version) World.ThrowStructureChanged(w);
        if (++row < rowCount) return true;
        return NextChunk();
    }

    private bool NextChunk()
    {
        while (true)
        {
            if ((uint)match < (uint)matchCount)
            {
                var archetype = matches![match];
                if (++chunkIndex < archetype.ChunkCount)
                {
                    var chunk = archetype.Chunks[chunkIndex]!;
                    var cols = chunk.Columns;
                    int at = match * 3;
                    items1 = (T1[])cols[columns![at + 0]];
                    items2 = (T2[])cols[columns![at + 1]];
                    items3 = (T3[])cols[columns![at + 2]];
                    entities = chunk.Entities;
                    row = 0;
                    rowCount = chunk.Count;
                    return true;
                }
            }
            if (++match >= matchCount)
            {
                match = matchCount;
                row = 0;
                rowCount = 0;
                return false;
            }
            chunkIndex = -1;
        }
    }
}

/// <summary>
/// EachEnumerator.Current. 컴포넌트 ref는 저장 칸을 직접 가리키며(복사 없음) 다음 MoveNext 전까지만 쓴다.
/// 같은 타입을 두 번 넣었으면 두 Item이 같은 칸을 가리킨다.
/// </summary>
public readonly ref struct EachRow<T1, T2, T3> where T1 : struct where T2 : struct where T3 : struct
{
    private readonly World world;
    private readonly EntityRef[] entities;
    private readonly int row;
    private readonly T1[] items1;
    private readonly T2[] items2;
    private readonly T3[] items3;

    internal EachRow(World world, EntityRef[] entities, int row, T1[] items1, T2[] items2, T3[] items3)
    {
        this.world = world;
        this.entities = entities;
        this.row = row;
        this.items1 = items1;
        this.items2 = items2;
        this.items3 = items3;
    }

    /// <summary>이 엔티티의 핸들. CommandBuffer에 지연 변경을 기록할 때 쓴다.</summary>
    public Entity Entity
    {
        get
        {
            var e = entities[row];
            return new(world.Id, e.Index, e.Generation);
        }
    }

    /// <summary>T1 값의 ref.</summary>
    public ref T1 Item1 => ref items1[row];

    /// <summary>T2 값의 ref.</summary>
    public ref T2 Item2 => ref items2[row];

    /// <summary>T3 값의 ref.</summary>
    public ref T3 Item3 => ref items3[row];
}

/// <summary>
/// EachQuery.Chunks()의 구간 열거자. foreach에 바로 쓴다. 매 MoveNext가 구조 버전을 확인해 순회 중 구조 변경이 있었으면
/// InvalidOperationException(폐기면 ObjectDisposedException)을 던진다. 구간 안을 도는 동안의 구조 변경은 다음 MoveNext에서 잡힌다.
/// </summary>
public ref struct EachChunkEnumerator<T1, T2, T3> where T1 : struct where T2 : struct where T3 : struct
{
    private readonly World? world;
    private readonly int version;
    private readonly Archetype[]? matches;
    private readonly int[]? columns;
    private readonly int matchCount;
    private int match;
    private int chunkIndex;
    private EntityRef[]? entities;
    private T1[]? items1;
    private T2[]? items2;
    private T3[]? items3;
    private int length;

    internal EachChunkEnumerator(World world, QueryCache cache)
    {
        this.world = world;
        match = -1;
        chunkIndex = -1;
        entities = null;
        items1 = null;
        items2 = null;
        items3 = null;
        length = 0;
        if (world == null)
        {
            version = 0;
            matches = null;
            columns = null;
            matchCount = 0;
            return;
        }
        world.EnsureUsable();
        version = world.StructureVersion;
        cache.Refresh(world.Archetypes);
        matches = cache.Matches;
        columns = cache.Columns;
        matchCount = cache.Count;
    }

    /// <summary>foreach 패턴용. 자기 자신을 돌려준다.</summary>
    public readonly EachChunkEnumerator<T1, T2, T3> GetEnumerator() => this;

    /// <summary>현재 구간. MoveNext가 true를 돌려준 뒤에만 쓰고, 그 Span은 다음 MoveNext 전까지만 쓴다.</summary>
    public readonly EachChunk<T1, T2, T3> Current =>
        new(world!, entities!, new Span<T1>(items1, 0, length), new Span<T2>(items2, 0, length), new Span<T3>(items3, 0, length));

    /// <summary>다음 구간으로 간다. 순회 중 구조 변경이 있었으면 InvalidOperationException.</summary>
    public bool MoveNext()
    {
        var w = world;
        if (w == null) return false;
        if (w.StructureVersion != version) World.ThrowStructureChanged(w);
        while (true)
        {
            if ((uint)match < (uint)matchCount)
            {
                var archetype = matches![match];
                if (++chunkIndex < archetype.ChunkCount)
                {
                    // 활성 청크는 모두 1행 이상이다(마지막 청크가 비면 활성 청크 수를 줄인다).
                    var chunk = archetype.Chunks[chunkIndex]!;
                    var cols = chunk.Columns;
                    int at = match * 3;
                    items1 = (T1[])cols[columns![at + 0]];
                    items2 = (T2[])cols[columns![at + 1]];
                    items3 = (T3[])cols[columns![at + 2]];
                    entities = chunk.Entities;
                    length = chunk.Count;
                    return true;
                }
            }
            if (++match >= matchCount)
            {
                match = matchCount;
                length = 0;
                return false;
            }
            chunkIndex = -1;
        }
    }
}

/// <summary>
/// 매칭 엔티티의 한 구간. 모든 ItemK는 길이가 Length로 같고 i번째 원소가 같은 엔티티(EntityAt(i))의 저장 칸이다(복사 없음).
/// Span은 다음 MoveNext 전까지만 쓴다. 같은 타입을 두 번 넣었으면 두 Span이 같은 메모리다.
/// </summary>
public readonly ref struct EachChunk<T1, T2, T3> where T1 : struct where T2 : struct where T3 : struct
{
    private readonly World world;
    private readonly EntityRef[] entities;

    internal EachChunk(World world, EntityRef[] entities, Span<T1> item1, Span<T2> item2, Span<T3> item3)
    {
        this.world = world;
        this.entities = entities;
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
        var e = entities[i];
        return new Entity(world.Id, e.Index, e.Generation);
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
/// 일치 아키타입 목록은 월드가 조합마다 캐시하고, 새 아키타입 반영과 구조 버전 기록은 열거를 시작할 때 하므로 이 값을 필드에 보관해 매 프레임 다시 써도 된다.
/// 제외 조건은 World.EachWithout으로만 붙는다. 순서는 계약이 아니다(지금은 아키타입, 청크, 행 순서). 결과 엔티티 집합은 같은 조건의 Query/CopyQuery와 같다.
/// </summary>
public readonly struct EachQuery<T1, T2, T3, T4> where T1 : struct where T2 : struct where T3 : struct where T4 : struct
{
    private readonly World world;
    private readonly QueryCache cache;

    internal EachQuery(World world, QueryCache cache)
    {
        this.world = world;
        this.cache = cache;
    }

    /// <summary>엔티티 하나씩 도는 foreach용 열거자. 폐기된 월드면 ObjectDisposedException.</summary>
    public EachEnumerator<T1, T2, T3, T4> GetEnumerator() => new(world, cache);

    /// <summary>
    /// 매칭 엔티티를 구간(chunk)으로 돈다. 한 구간 안에서는 모든 ItemK Span이 같은 길이로 정렬돼 있어 i번째 원소가 같은 엔티티다.
    /// 구간 길이는 저장 방식과 엔티티 배치에 따라 1 이상 임의다(계약 아님. 지금은 아키타입 청크 하나가 구간 하나다). 폐기된 월드면 ObjectDisposedException.
    /// </summary>
    public EachChunkEnumerator<T1, T2, T3, T4> Chunks() => new(world, cache);
}

/// <summary>
/// EachQuery의 엔티티 단위 열거자. 매 MoveNext가 시작 때 기록한 구조 버전을 확인해, 순회 중 구조 변경이 있었으면 InvalidOperationException
/// (월드가 폐기됐으면 ObjectDisposedException)을 던진다. Current는 MoveNext가 true를 돌려준 뒤에만 쓰고, 그 ref는 다음 MoveNext 전까지만 쓴다.
/// </summary>
public ref struct EachEnumerator<T1, T2, T3, T4> where T1 : struct where T2 : struct where T3 : struct where T4 : struct
{
    private readonly World? world;
    private readonly int version;
    private readonly Archetype[]? matches;
    private readonly int[]? columns;
    private readonly int matchCount;
    private int match;
    private int chunkIndex;
    private EntityRef[]? entities;
    private T1[]? items1;
    private T2[]? items2;
    private T3[]? items3;
    private T4[]? items4;
    private int row;
    private int rowCount;

    internal EachEnumerator(World world, QueryCache cache)
    {
        this.world = world;
        match = -1;
        chunkIndex = -1;
        entities = null;
        items1 = null;
        items2 = null;
        items3 = null;
        items4 = null;
        row = 0;
        rowCount = 0;
        if (world == null)
        {
            version = 0;
            matches = null;
            columns = null;
            matchCount = 0;
            return;
        }
        world.EnsureUsable();
        version = world.StructureVersion;
        cache.Refresh(world.Archetypes);
        matches = cache.Matches;
        columns = cache.Columns;
        matchCount = cache.Count;
    }

    /// <summary>현재 매칭 엔티티의 핸들과 컴포넌트 ref. MoveNext가 true를 돌려준 뒤에만 쓴다.</summary>
    public readonly EachRow<T1, T2, T3, T4> Current => new(world!, entities!, row, items1!, items2!, items3!, items4!);

    /// <summary>다음 매칭 엔티티로 간다. 순회 중 구조 변경이 있었으면 InvalidOperationException.</summary>
    public bool MoveNext()
    {
        var w = world;
        if (w == null) return false;
        if (w.StructureVersion != version) World.ThrowStructureChanged(w);
        if (++row < rowCount) return true;
        return NextChunk();
    }

    private bool NextChunk()
    {
        while (true)
        {
            if ((uint)match < (uint)matchCount)
            {
                var archetype = matches![match];
                if (++chunkIndex < archetype.ChunkCount)
                {
                    var chunk = archetype.Chunks[chunkIndex]!;
                    var cols = chunk.Columns;
                    int at = match * 4;
                    items1 = (T1[])cols[columns![at + 0]];
                    items2 = (T2[])cols[columns![at + 1]];
                    items3 = (T3[])cols[columns![at + 2]];
                    items4 = (T4[])cols[columns![at + 3]];
                    entities = chunk.Entities;
                    row = 0;
                    rowCount = chunk.Count;
                    return true;
                }
            }
            if (++match >= matchCount)
            {
                match = matchCount;
                row = 0;
                rowCount = 0;
                return false;
            }
            chunkIndex = -1;
        }
    }
}

/// <summary>
/// EachEnumerator.Current. 컴포넌트 ref는 저장 칸을 직접 가리키며(복사 없음) 다음 MoveNext 전까지만 쓴다.
/// 같은 타입을 두 번 넣었으면 두 Item이 같은 칸을 가리킨다.
/// </summary>
public readonly ref struct EachRow<T1, T2, T3, T4> where T1 : struct where T2 : struct where T3 : struct where T4 : struct
{
    private readonly World world;
    private readonly EntityRef[] entities;
    private readonly int row;
    private readonly T1[] items1;
    private readonly T2[] items2;
    private readonly T3[] items3;
    private readonly T4[] items4;

    internal EachRow(World world, EntityRef[] entities, int row, T1[] items1, T2[] items2, T3[] items3, T4[] items4)
    {
        this.world = world;
        this.entities = entities;
        this.row = row;
        this.items1 = items1;
        this.items2 = items2;
        this.items3 = items3;
        this.items4 = items4;
    }

    /// <summary>이 엔티티의 핸들. CommandBuffer에 지연 변경을 기록할 때 쓴다.</summary>
    public Entity Entity
    {
        get
        {
            var e = entities[row];
            return new(world.Id, e.Index, e.Generation);
        }
    }

    /// <summary>T1 값의 ref.</summary>
    public ref T1 Item1 => ref items1[row];

    /// <summary>T2 값의 ref.</summary>
    public ref T2 Item2 => ref items2[row];

    /// <summary>T3 값의 ref.</summary>
    public ref T3 Item3 => ref items3[row];

    /// <summary>T4 값의 ref.</summary>
    public ref T4 Item4 => ref items4[row];
}

/// <summary>
/// EachQuery.Chunks()의 구간 열거자. foreach에 바로 쓴다. 매 MoveNext가 구조 버전을 확인해 순회 중 구조 변경이 있었으면
/// InvalidOperationException(폐기면 ObjectDisposedException)을 던진다. 구간 안을 도는 동안의 구조 변경은 다음 MoveNext에서 잡힌다.
/// </summary>
public ref struct EachChunkEnumerator<T1, T2, T3, T4> where T1 : struct where T2 : struct where T3 : struct where T4 : struct
{
    private readonly World? world;
    private readonly int version;
    private readonly Archetype[]? matches;
    private readonly int[]? columns;
    private readonly int matchCount;
    private int match;
    private int chunkIndex;
    private EntityRef[]? entities;
    private T1[]? items1;
    private T2[]? items2;
    private T3[]? items3;
    private T4[]? items4;
    private int length;

    internal EachChunkEnumerator(World world, QueryCache cache)
    {
        this.world = world;
        match = -1;
        chunkIndex = -1;
        entities = null;
        items1 = null;
        items2 = null;
        items3 = null;
        items4 = null;
        length = 0;
        if (world == null)
        {
            version = 0;
            matches = null;
            columns = null;
            matchCount = 0;
            return;
        }
        world.EnsureUsable();
        version = world.StructureVersion;
        cache.Refresh(world.Archetypes);
        matches = cache.Matches;
        columns = cache.Columns;
        matchCount = cache.Count;
    }

    /// <summary>foreach 패턴용. 자기 자신을 돌려준다.</summary>
    public readonly EachChunkEnumerator<T1, T2, T3, T4> GetEnumerator() => this;

    /// <summary>현재 구간. MoveNext가 true를 돌려준 뒤에만 쓰고, 그 Span은 다음 MoveNext 전까지만 쓴다.</summary>
    public readonly EachChunk<T1, T2, T3, T4> Current =>
        new(world!, entities!, new Span<T1>(items1, 0, length), new Span<T2>(items2, 0, length), new Span<T3>(items3, 0, length), new Span<T4>(items4, 0, length));

    /// <summary>다음 구간으로 간다. 순회 중 구조 변경이 있었으면 InvalidOperationException.</summary>
    public bool MoveNext()
    {
        var w = world;
        if (w == null) return false;
        if (w.StructureVersion != version) World.ThrowStructureChanged(w);
        while (true)
        {
            if ((uint)match < (uint)matchCount)
            {
                var archetype = matches![match];
                if (++chunkIndex < archetype.ChunkCount)
                {
                    // 활성 청크는 모두 1행 이상이다(마지막 청크가 비면 활성 청크 수를 줄인다).
                    var chunk = archetype.Chunks[chunkIndex]!;
                    var cols = chunk.Columns;
                    int at = match * 4;
                    items1 = (T1[])cols[columns![at + 0]];
                    items2 = (T2[])cols[columns![at + 1]];
                    items3 = (T3[])cols[columns![at + 2]];
                    items4 = (T4[])cols[columns![at + 3]];
                    entities = chunk.Entities;
                    length = chunk.Count;
                    return true;
                }
            }
            if (++match >= matchCount)
            {
                match = matchCount;
                length = 0;
                return false;
            }
            chunkIndex = -1;
        }
    }
}

/// <summary>
/// 매칭 엔티티의 한 구간. 모든 ItemK는 길이가 Length로 같고 i번째 원소가 같은 엔티티(EntityAt(i))의 저장 칸이다(복사 없음).
/// Span은 다음 MoveNext 전까지만 쓴다. 같은 타입을 두 번 넣었으면 두 Span이 같은 메모리다.
/// </summary>
public readonly ref struct EachChunk<T1, T2, T3, T4> where T1 : struct where T2 : struct where T3 : struct where T4 : struct
{
    private readonly World world;
    private readonly EntityRef[] entities;

    internal EachChunk(World world, EntityRef[] entities, Span<T1> item1, Span<T2> item2, Span<T3> item3, Span<T4> item4)
    {
        this.world = world;
        this.entities = entities;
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
        var e = entities[i];
        return new Entity(world.Id, e.Index, e.Generation);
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
