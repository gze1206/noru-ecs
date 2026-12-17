import sys, os
root = sys.argv[1]

def tps(n): return ", ".join(f"T{k}" for k in range(1, n + 1))
def cons(n): return " ".join(f"where T{k} : struct" for k in range(1, n + 1))

out = []
w = out.append
w("// 이 파일은 scripts/gen-each.py가 만든다. 포함 타입 수(1~4)별로 같은 모양을 반복한다. 고칠 때는 생성기를 고치고 다시 만든다.")
w("")
w("namespace Noru.Ecs;")
w("")
for n in range(1, 5):
    T = tps(n); C = cons(n); ks = range(1, n + 1)
    w(f"""/// <summary>
/// 할당 없는 직접 순회 query. World.Each로 만든다. foreach로 엔티티 하나씩 돌거나(GetEnumerator), Chunks()로 정렬된 Span 구간을 돈다.
/// 일치 아키타입 목록은 월드가 조합마다 캐시하고, 새 아키타입 반영과 구조 버전 기록은 열거를 시작할 때 하므로 이 값을 필드에 보관해 매 프레임 다시 써도 된다.
/// 제외 조건은 World.EachWithout으로만 붙는다. 순서는 계약이 아니다(지금은 아키타입, 청크, 행 순서). 결과 엔티티 집합은 같은 조건의 Query/CopyQuery와 같다.
/// </summary>
public readonly struct EachQuery<{T}> {C}
{{
    private readonly World world;
    private readonly QueryCache cache;

    internal EachQuery(World world, QueryCache cache)
    {{
        this.world = world;
        this.cache = cache;
    }}

    /// <summary>엔티티 하나씩 도는 foreach용 열거자. 폐기된 월드면 ObjectDisposedException.</summary>
    public EachEnumerator<{T}> GetEnumerator() => new(world, cache);

    /// <summary>
    /// 매칭 엔티티를 구간(chunk)으로 돈다. 한 구간 안에서는 모든 ItemK Span이 같은 길이로 정렬돼 있어 i번째 원소가 같은 엔티티다.
    /// 구간 길이는 저장 방식과 엔티티 배치에 따라 1 이상 임의다(계약 아님. 지금은 아키타입 청크 하나가 구간 하나다). 폐기된 월드면 ObjectDisposedException.
    /// </summary>
    public EachChunkEnumerator<{T}> Chunks() => new(world, cache);
}}

/// <summary>
/// EachQuery의 엔티티 단위 열거자. 매 MoveNext가 시작 때 기록한 구조 버전을 확인해, 순회 중 구조 변경이 있었으면 InvalidOperationException
/// (월드가 폐기됐으면 ObjectDisposedException)을 던진다. Current는 MoveNext가 true를 돌려준 뒤에만 쓰고, 그 ref는 다음 MoveNext 전까지만 쓴다.
/// </summary>
public ref struct EachEnumerator<{T}> {C}
{{
    private readonly World? world;
    private readonly int version;
    private readonly Archetype[]? matches;
    private readonly int[]? columns;
    private readonly int matchCount;
    private int match;
    private int chunkIndex;
    private EntityRef[]? entities;""")
    for k in ks: w(f"    private T{k}[]? items{k};")
    w(f"""    private int row;
    private int rowCount;

    internal EachEnumerator(World world, QueryCache cache)
    {{
        this.world = world;
        match = -1;
        chunkIndex = -1;
        entities = null;""")
    for k in ks: w(f"        items{k} = null;")
    w(f"""        row = 0;
        rowCount = 0;
        if (world == null)
        {{
            version = 0;
            matches = null;
            columns = null;
            matchCount = 0;
            return;
        }}
        world.EnsureUsable();
        version = world.StructureVersion;
        cache.Refresh(world.Archetypes);
        matches = cache.Matches;
        columns = cache.Columns;
        matchCount = cache.Count;
    }}

    /// <summary>현재 매칭 엔티티의 핸들과 컴포넌트 ref. MoveNext가 true를 돌려준 뒤에만 쓴다.</summary>
    public readonly EachRow<{T}> Current => new(world!, entities!, row, {", ".join(f"items{k}!" for k in ks)});

    /// <summary>다음 매칭 엔티티로 간다. 순회 중 구조 변경이 있었으면 InvalidOperationException.</summary>
    public bool MoveNext()
    {{
        var w = world;
        if (w == null) return false;
        if (w.StructureVersion != version) World.ThrowStructureChanged(w);
        if (++row < rowCount) return true;
        return NextChunk();
    }}

    private bool NextChunk()
    {{
        while (true)
        {{
            if ((uint)match < (uint)matchCount)
            {{
                var archetype = matches![match];
                if (++chunkIndex < archetype.ChunkCount)
                {{
                    var chunk = archetype.Chunks[chunkIndex]!;
                    var cols = chunk.Columns;
                    int at = match * {n};""")
    for k in ks: w(f"                    items{k} = (T{k}[])cols[columns![at + {k - 1}]];")
    w(f"""                    entities = chunk.Entities;
                    row = 0;
                    rowCount = chunk.Count;
                    return true;
                }}
            }}
            if (++match >= matchCount)
            {{
                match = matchCount;
                row = 0;
                rowCount = 0;
                return false;
            }}
            chunkIndex = -1;
        }}
    }}
}}

/// <summary>
/// EachEnumerator.Current. 컴포넌트 ref는 저장 칸을 직접 가리키며(복사 없음) 다음 MoveNext 전까지만 쓴다.
/// 같은 타입을 두 번 넣었으면 두 Item이 같은 칸을 가리킨다.
/// </summary>
public readonly ref struct EachRow<{T}> {C}
{{
    private readonly World world;
    private readonly EntityRef[] entities;
    private readonly int row;""")
    for k in ks: w(f"    private readonly T{k}[] items{k};")
    w(f"""
    internal EachRow(World world, EntityRef[] entities, int row, {", ".join(f"T{k}[] items{k}" for k in ks)})
    {{
        this.world = world;
        this.entities = entities;
        this.row = row;""")
    for k in ks: w(f"        this.items{k} = items{k};")
    w(f"""    }}

    /// <summary>이 엔티티의 핸들. CommandBuffer에 지연 변경을 기록할 때 쓴다.</summary>
    public Entity Entity
    {{
        get
        {{
            var e = entities[row];
            return new(world.Id, e.Index, e.Generation);
        }}
    }}
""")
    for k in ks:
        w(f"""    /// <summary>T{k} 값의 ref.</summary>
    public ref T{k} Item{k} => ref items{k}[row];
""")
    out[-1] = out[-1].rstrip("\n")
    w(f"""}}

/// <summary>
/// EachQuery.Chunks()의 구간 열거자. foreach에 바로 쓴다. 매 MoveNext가 구조 버전을 확인해 순회 중 구조 변경이 있었으면
/// InvalidOperationException(폐기면 ObjectDisposedException)을 던진다. 구간 안을 도는 동안의 구조 변경은 다음 MoveNext에서 잡힌다.
/// </summary>
public ref struct EachChunkEnumerator<{T}> {C}
{{
    private readonly World? world;
    private readonly int version;
    private readonly Archetype[]? matches;
    private readonly int[]? columns;
    private readonly int matchCount;
    private int match;
    private int chunkIndex;
    private EntityRef[]? entities;""")
    for k in ks: w(f"    private T{k}[]? items{k};")
    w(f"""    private int length;

    internal EachChunkEnumerator(World world, QueryCache cache)
    {{
        this.world = world;
        match = -1;
        chunkIndex = -1;
        entities = null;""")
    for k in ks: w(f"        items{k} = null;")
    w(f"""        length = 0;
        if (world == null)
        {{
            version = 0;
            matches = null;
            columns = null;
            matchCount = 0;
            return;
        }}
        world.EnsureUsable();
        version = world.StructureVersion;
        cache.Refresh(world.Archetypes);
        matches = cache.Matches;
        columns = cache.Columns;
        matchCount = cache.Count;
    }}

    /// <summary>foreach 패턴용. 자기 자신을 돌려준다.</summary>
    public readonly EachChunkEnumerator<{T}> GetEnumerator() => this;

    /// <summary>현재 구간. MoveNext가 true를 돌려준 뒤에만 쓰고, 그 Span은 다음 MoveNext 전까지만 쓴다.</summary>
    public readonly EachChunk<{T}> Current =>
        new(world!, entities!, {", ".join(f"new Span<T{k}>(items{k}, 0, length)" for k in ks)});

    /// <summary>다음 구간으로 간다. 순회 중 구조 변경이 있었으면 InvalidOperationException.</summary>
    public bool MoveNext()
    {{
        var w = world;
        if (w == null) return false;
        if (w.StructureVersion != version) World.ThrowStructureChanged(w);
        while (true)
        {{
            if ((uint)match < (uint)matchCount)
            {{
                var archetype = matches![match];
                if (++chunkIndex < archetype.ChunkCount)
                {{
                    // 활성 청크는 모두 1행 이상이다(마지막 청크가 비면 활성 청크 수를 줄인다).
                    var chunk = archetype.Chunks[chunkIndex]!;
                    var cols = chunk.Columns;
                    int at = match * {n};""")
    for k in ks: w(f"                    items{k} = (T{k}[])cols[columns![at + {k - 1}]];")
    w(f"""                    entities = chunk.Entities;
                    length = chunk.Count;
                    return true;
                }}
            }}
            if (++match >= matchCount)
            {{
                match = matchCount;
                length = 0;
                return false;
            }}
            chunkIndex = -1;
        }}
    }}
}}

/// <summary>
/// 매칭 엔티티의 한 구간. 모든 ItemK는 길이가 Length로 같고 i번째 원소가 같은 엔티티(EntityAt(i))의 저장 칸이다(복사 없음).
/// Span은 다음 MoveNext 전까지만 쓴다. 같은 타입을 두 번 넣었으면 두 Span이 같은 메모리다.
/// </summary>
public readonly ref struct EachChunk<{T}> {C}
{{
    private readonly World world;
    private readonly EntityRef[] entities;

    internal EachChunk(World world, EntityRef[] entities, {", ".join(f"Span<T{k}> item{k}" for k in ks)})
    {{
        this.world = world;
        this.entities = entities;""")
    for k in ks: w(f"        Item{k} = item{k};")
    w(f"""    }}

    /// <summary>구간의 엔티티 수(1 이상).</summary>
    public int Length => Item1.Length;

    /// <summary>i번째(0부터) 엔티티의 핸들. 범위를 벗어나면 ArgumentOutOfRangeException.</summary>
    public Entity EntityAt(int i)
    {{
        if ((uint)i >= (uint)Item1.Length) throw new ArgumentOutOfRangeException(nameof(i));
        var e = entities[i];
        return new Entity(world.Id, e.Index, e.Generation);
    }}
""")
    for k in ks:
        w(f"""    /// <summary>T{k} 값들. 길이는 Length다.</summary>
    public Span<T{k}> Item{k} {{ get; }}
""")
    out[-1] = out[-1].rstrip("\n")
    w("}")
    if n < 4: w("")

open(os.path.join(root, "src/Noru.Ecs/Each.cs"), "w", encoding="utf-8", newline="\n").write("\n".join(out) + "\n")

# Spawn
M = 8
s = []
a = s.append
a("// 이 파일은 scripts/gen-each.py가 만든다. 컴포넌트 수(1~8)별로 같은 모양을 반복한다.")
a("")
a("namespace Noru.Ecs;")
a("")
a("public sealed partial class World")
a("{")
for n in range(1, M + 1):
    T = tps(n); C = cons(n); ks = range(1, n + 1)
    params = ", ".join(f"in T{k} component{k}" for k in ks)
    types = ", ".join(f"ComponentId<T{k}>.Type" for k in ks)
    a(f"""    /// <summary>
    /// 컴포넌트 {n}개를 가진 엔티티를 한 번에 만든다(선언형 생성). 아키타입이 한 번에 정해져 Create 뒤 Set을 반복할 때 생기는 아키타입 이동(행 복사)이 없다.
    /// 결과는 Create 뒤 Set(component1), Set(component2)...를 차례로 부른 것과 같다(같은 타입을 두 번 주면 뒤 값). 용량·성장 규칙과 예외는 Create와 같다.
    /// </summary>
    public Entity Spawn<{T}>({params}) {C}
    {{
        EnsureUsable();
        var plan = LookupSpawn(SpawnKey<{T}>.Value) ?? AddSpawn(SpawnKey<{T}>.Value, new[] {{ {types} }});
        var chunk = BeginSpawn(plan, out int index, out int row);
        var columns = chunk.Columns;
        var at = plan.Columns;""")
    for k in ks: a(f"        ((T{k}[])columns[at[{k - 1}]])[row] = component{k};")
    a("""        return Commit(index, chunk, row);
    }
""")
s[-1] = s[-1].rstrip("\n")
a("}")
a("")
for n in range(1, M + 1):
    a(f"internal static class SpawnKey<{tps(n)}> {cons(n)}")
    a("{ internal static readonly int Value = SpawnRegistry.Register(); }")
a("")
a("internal static class SpawnRegistry")
a("{")
a("    private static int next = -1;")
a("    internal static int Register() => Interlocked.Increment(ref next);")
a("}")
a("")
a("public sealed partial class CommandBuffer")
a("{")
for n in range(1, M + 1):
    T = tps(n); C = cons(n); ks = range(1, n + 1)
    params = ", ".join(f"in T{k} component{k}" for k in ks)
    stores = ", ".join(f"I{k - 1} = Store(component{k})" for k in ks)
    a(f"""    /// <summary>
    /// 컴포넌트 {n}개를 가진 엔티티의 선언형 생성을 기록하고 토큰을 돌려준다. Flush 때 FIFO 위치에서 World.Spawn을 호출하며 Applied 1건으로 센다.
    /// 값은 기록 시점에 복사한다. 토큰과 용량 규칙은 Create와 같다.
    /// </summary>
    public PendingEntity Spawn<{T}>({params}) {C}
    {{
        EnsureUsable();
        var token = new PendingEntity(epoch, id, pending.Count);
        pending.Add(default);
        commands.Add(new Command(SpawnHandler<{T}>.Instance, default, token.Index) {{ {stores} }});
        return token;
    }}
""")
for n in range(1, M + 1):
    T = tps(n); C = cons(n); ks = range(1, n + 1)
    args = ", ".join(f"owner.Value<T{k}>(command.I{k - 1})" for k in ks)
    a(f"""    private sealed class SpawnHandler<{T}> : IHandler {C}
    {{
        internal static readonly SpawnHandler<{T}> Instance = new();
        public bool Apply(CommandBuffer owner, in Command command)
        {{
            owner.pending[command.PendingIndex] = owner.world.Spawn({args});
            return true;
        }}
    }}
""")
s[-1] = s[-1].rstrip("\n")
a("}")
open(os.path.join(root, "src/Noru.Ecs/Spawn.cs"), "w", encoding="utf-8", newline="\n").write("\n".join(s) + "\n")
print("ok")
