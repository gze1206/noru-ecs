namespace Noru.Ecs;

// 아키타입 저장 백엔드.
// - 아키타입은 컴포넌트 집합 하나다. 같은 집합을 가진 엔티티는 그 아키타입의 청크에 빽빽하게 모인다.
// - 청크는 컴포넌트 타입별 배열(열)과 엔티티 핸들(슬롯 번호, 세대) 배열을 가진다. 행 i는 모든 열에서 같은 엔티티다.
// - 청크 배열은 만든 뒤 옮기거나 다시 할당하지 않는다. 그래서 다른 엔티티 추가(Create, Spawn, 용량 성장)는 기존 행을 옮기지 않는다.
// - 행 제거는 아키타입의 마지막 행을 빈자리로 옮긴다(swap-remove). 마지막 청크만 덜 찬 상태가 되어 구간이 길게 유지된다.
// - 마지막 청크가 비면 활성 청크 수만 줄이고 배열은 다음에 다시 쓴다(추가·제거 반복에서 할당을 피한다). 아키타입은 지우지 않는다.

/// <summary>청크에 저장하는 엔티티 핸들(월드 ID 제외).</summary>
internal readonly struct EntityRef
{
    internal readonly int Index;
    internal readonly uint Generation;

    internal EntityRef(int index, uint generation)
    {
        Index = index;
        Generation = generation;
    }
}

/// <summary>
/// 슬롯 번호에서 (청크, 행)으로 가는 간접 참조와 그 슬롯의 현재 세대. Chunk가 null이면 빈 슬롯이다(세대는 다음 발급 값). 아키타입은 Chunk.Archetype이다.
/// 세대를 같은 칸(16바이트, 참조 8 + 행 4 + 세대 4)에 둬서 핸들 검사와 위치 조회가 캐시 줄 하나에서 끝난다.
/// </summary>
internal struct EntityLocation
{
    internal Chunk? Chunk;
    internal int Row;
    internal uint Generation;
}

internal sealed class Chunk
{
#if NORU_ECS_TEST_HOOKS
    [ThreadStatic]
    internal static Action? BeforeAllocationForTest;
#endif
    internal readonly Archetype Archetype;
    /// <summary>Archetype.ColumnOf와 같은 배열. 핸들 조회(Get/Set/Has/TryGet)가 아키타입을 거치지 않고 열 번호를 찾게 둔다(종속 읽기 하나 절약).</summary>
    internal readonly int[] ColumnOf;
    internal readonly Array[] Columns;
    internal readonly EntityRef[] Entities;
    internal readonly int Capacity;
    internal int Count;

    internal Chunk(Archetype archetype, int capacity)
    {
#if NORU_ECS_TEST_HOOKS
        BeforeAllocationForTest?.Invoke();
#endif
        Archetype = archetype;
        ColumnOf = archetype.ColumnOf;
        Capacity = capacity;
        Entities = new EntityRef[capacity];
        var types = archetype.Types;
        Columns = new Array[types.Length];
        for (int k = 0; k < types.Length; k++) Columns[k] = types[k].NewColumn(capacity);
    }
}

internal static class ColumnLookup
{
    internal static int Of(int[] columnOf, int componentId) => (uint)componentId < (uint)columnOf.Length ? columnOf[componentId] : -1;
}

/// <summary>아키타입 사이 이동 경로. Map[k]는 출발 아키타입 열 k가 도착 아키타입에서 놓일 열 번호(없으면 -1)다.</summary>
internal sealed class Transition
{
    internal readonly Archetype Target;
    internal readonly int[] Map;

    internal Transition(Archetype target, int[] map)
    {
        Target = target;
        Map = map;
    }
}

internal sealed class Archetype
{
    internal int Index;
    /// <summary>오름차순 컴포넌트 번호. 중복 없음.</summary>
    internal readonly int[] Ids;
    internal readonly ColumnType[] Types;
    /// <summary>컴포넌트 번호 → 열 번호. 길이 밖이거나 -1이면 그 컴포넌트가 없다.</summary>
    internal readonly int[] ColumnOf;
    internal readonly int FullChunkRows;
    internal readonly int FirstChunkRows;
    /// <summary>[0, ChunkCount)가 활성 청크(모두 1행 이상, 마지막만 덜 찰 수 있음). 그 뒤는 다시 쓸 빈 청크이거나 null.</summary>
    internal Chunk?[] Chunks = Array.Empty<Chunk?>();
    internal int ChunkCount;
    internal int Count;
    internal Transition?[] AddEdges = Array.Empty<Transition?>();
    internal Transition?[] RemoveEdges = Array.Empty<Transition?>();

    internal Archetype(int index, ColumnType[] sortedTypes, int chunkBytes, int firstChunkRows)
    {
        Index = index;
        Types = sortedTypes;
        Ids = new int[sortedTypes.Length];
        int maxId = -1, rowBytes = EntityRefBytes;
        for (int k = 0; k < sortedTypes.Length; k++)
        {
            Ids[k] = sortedTypes[k].Id;
            maxId = Math.Max(maxId, Ids[k]);
            rowBytes += sortedTypes[k].Size;
        }
        ColumnOf = new int[maxId + 1];
        ColumnOf.AsSpan().Fill(-1);
        for (int k = 0; k < Ids.Length; k++) ColumnOf[Ids[k]] = k;
        FullChunkRows = Math.Max(1, chunkBytes / rowBytes);
        FirstChunkRows = firstChunkRows <= 0 ? FullChunkRows : Math.Min(FullChunkRows, firstChunkRows);
    }

    internal const int EntityRefBytes = 8;

    internal int Column(int componentId) => (uint)componentId < (uint)ColumnOf.Length ? ColumnOf[componentId] : -1;

    internal bool Has(int componentId) => Column(componentId) >= 0;

    /// <summary>청크 k의 행 수. 첫 청크는 FirstChunkRows이고 청크마다 두 배로 늘어 FullChunkRows에서 멈춘다.</summary>
    internal int RowsOfChunk(int k)
    {
        long rows = (long)FirstChunkRows << Math.Min(k, 30);
        return (int)Math.Min(rows, FullChunkRows);
    }

    /// <summary>마지막 청크 끝에 행을 하나 붙인다. 엔티티 핸들만 쓰고 열 값은 호출자가 채운다.</summary>
    internal Chunk Append(EntityRef entity, out int row)
    {
        Chunk? chunk = ChunkCount == 0 ? null : Chunks[ChunkCount - 1];
        if (chunk == null || chunk.Count == chunk.Capacity) chunk = OpenChunk();
        row = chunk.Count++;
        chunk.Entities[row] = entity;
        Count++;
        return chunk;
    }

    private Chunk OpenChunk()
    {
        if (ChunkCount == Chunks.Length) Array.Resize(ref Chunks, Math.Max(4, Chunks.Length * 2));
        var chunk = Chunks[ChunkCount] ??= new Chunk(this, RowsOfChunk(ChunkCount));
        ChunkCount++;
        return chunk;
    }
}

/// <summary>아키타입 사전 키. 정렬된 컴포넌트 번호 배열의 내용으로 비교한다.</summary>
internal readonly struct ArchetypeKey : IEquatable<ArchetypeKey>
{
    private readonly int[] ids;
    private readonly int hash;

    internal ArchetypeKey(int[] sortedIds)
    {
        ids = sortedIds;
        int h = 17;
        foreach (int id in sortedIds) h = h * 31 + id;
        hash = h;
    }

    public bool Equals(ArchetypeKey other) => hash == other.hash && ids.AsSpan().SequenceEqual(other.ids);
    public override bool Equals(object? obj) => obj is ArchetypeKey other && Equals(other);
    public override int GetHashCode() => hash;
}

/// <summary>
/// 컴포넌트 조합 하나의 일치 아키타입 목록. 포함 타입이 모두 있고 제외 타입이 없는 아키타입을 모은다.
/// 아키타입은 지워지지 않으므로 목록은 늘기만 한다. Refresh가 마지막으로 본 뒤 새로 생긴 아키타입만 검사한다.
/// Columns[m * Arity + k]는 Matches[m]에서 포함 타입 k의 열 번호다.
/// </summary>
internal sealed class QueryCache
{
    internal readonly int[] Include;
    internal readonly int Exclude;
    internal Archetype[] Matches = Array.Empty<Archetype>();
    internal int[] Columns = Array.Empty<int>();
    internal int Count;
    private int seen;

    internal QueryCache(int[] include, int exclude)
    {
        Include = include;
        Exclude = exclude;
    }

    internal int Arity => Include.Length;

    internal void Reset()
    {
        Array.Clear(Matches, 0, Count);
        Count = 0;
        seen = 0;
    }

    internal void Refresh(List<Archetype> archetypes)
    {
        if (seen == archetypes.Count) return;
        for (; seen < archetypes.Count; seen++)
        {
            var a = archetypes[seen];
            if (Exclude >= 0 && a.Has(Exclude)) continue;
            bool all = true;
            foreach (int id in Include) if (!a.Has(id)) { all = false; break; }
            if (!all) continue;
            if (Count == Matches.Length)
            {
                Array.Resize(ref Matches, Math.Max(4, Count * 2));
                Array.Resize(ref Columns, Matches.Length * Include.Length);
            }
            Matches[Count] = a;
            for (int k = 0; k < Include.Length; k++) Columns[Count * Include.Length + k] = a.Column(Include[k]);
            Count++;
        }
    }

    /// <summary>일치 엔티티 총수.</summary>
    internal int EntityCount()
    {
        int total = 0;
        for (int m = 0; m < Count; m++) total += Matches[m].Count;
        return total;
    }
}

/// <summary>Spawn 경로 캐시. 아키타입 하나와 타입 인자 순서대로의 열 번호.</summary>
internal sealed class SpawnPlan
{
    internal readonly Archetype Archetype;
    internal readonly int[] Columns;

    internal SpawnPlan(Archetype archetype, int[] columns)
    {
        Archetype = archetype;
        Columns = columns;
    }
}

// 쿼리·Spawn 조합마다 프로세스에서 한 번 부여되는 번호. 월드는 이 번호로 캐시 배열을 직접 인덱싱한다(사전 조회 없음).
// 타입 인자는 모두 struct라 공유 제네릭이 아니며, 정적 필드 읽기는 NativeAOT·Mono에서도 직접 접근이다.
internal static class CacheRegistry
{
    private static int next = -1;
    internal static int Register() => Interlocked.Increment(ref next);
}

internal static class QueryKey<T1> where T1 : struct
{ internal static readonly int Value = CacheRegistry.Register(); }
internal static class QueryKey<T1, T2> where T1 : struct where T2 : struct
{ internal static readonly int Value = CacheRegistry.Register(); }
internal static class QueryKey<T1, T2, T3> where T1 : struct where T2 : struct where T3 : struct
{ internal static readonly int Value = CacheRegistry.Register(); }
internal static class QueryKey<T1, T2, T3, T4> where T1 : struct where T2 : struct where T3 : struct where T4 : struct
{ internal static readonly int Value = CacheRegistry.Register(); }
internal static class QueryWithoutKey<T1, TExclude> where T1 : struct where TExclude : struct
{ internal static readonly int Value = CacheRegistry.Register(); }
internal static class QueryWithoutKey<T1, T2, TExclude> where T1 : struct where T2 : struct where TExclude : struct
{ internal static readonly int Value = CacheRegistry.Register(); }
