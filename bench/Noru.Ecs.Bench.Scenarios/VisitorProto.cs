// 두 백엔드용으로 두 번 컴파일된다(NoruScenarios.cs 머리말 참고).
#if LEGACY
using Noru.Ecs.Legacy;
namespace Noru.Ecs.Bench.Legacy;
#else
using Noru.Ecs;
namespace Noru.Ecs.Bench;
#endif

/// <summary>
/// 값 형식 방문자 순회(API 후보 A2)의 벤치 전용 프로토타입. 공개 API에서 뺐고(소유자 결정: A1+A4 공개, A2는 프로토타입 유지), 내부 저장소를
/// InternalsVisibleTo로 읽는다. 이전 백엔드는 타입별 페이지와 존재 배열을, 아키타입 백엔드는 일치 아키타입 청크를 돈다.
/// </summary>
public interface IProtoVisitor<T1, T2, T3> where T1 : struct where T2 : struct where T3 : struct
{
    void Visit(Entity entity, ref T1 c1, ref T2 c2, ref T3 c3);
}

public static class VisitorProto
{
#if LEGACY
    /// <summary>2단계 라이브러리에 있던 EachQuery.ForEach와 같은 루프(구조 버전 검사 포함).</summary>
    public static void ForEach<T1, T2, T3, TVisitor>(World world, ref TVisitor visitor)
        where T1 : struct where T2 : struct where T3 : struct where TVisitor : struct, IProtoVisitor<T1, T2, T3>
    {
        world.EnsureUsable();
        int version = world.StructureVersion;
        var s1 = world.StoreOf<T1>(); var s2 = world.StoreOf<T2>(); var s3 = world.StoreOf<T3>();
        if (s1 == null || s2 == null || s3 == null) return;
        var p1 = s1.Present; var p2 = s2.Present; var p3 = s3.Present;
        var generations = world.Generations;
        var id = world.Id;
        int end = world.SlotCount;
        int pageCount = ComponentStore<T1>.PageCount(end);
        for (int page = 0; page < pageCount; page++)
        {
            var a = s1.Pages[page]; var b = s2.Pages[page]; var c = s3.Pages[page];
            if (a == null || b == null || c == null) continue;
            int start = page << ComponentStore<T1>.PageShift;
            int stop = Math.Min(start + ComponentStore<T1>.PageSize, end);
            for (int i = start; i < stop; i++)
            {
                if (!p1[i] || !p2[i] || !p3[i]) continue;
                int o = i - start;
                visitor.Visit(new Entity(id, i, generations[i]), ref a[o], ref b[o], ref c[o]);
                if (world.StructureVersion != version) throw new InvalidOperationException("structure changed");
            }
        }
    }
#else
    /// <summary>아키타입 백엔드: 일치 아키타입 캐시의 청크마다 행을 돈다(구조 버전 검사 포함, 이전 프로토타입과 같은 모양).</summary>
    public static void ForEach<T1, T2, T3, TVisitor>(World world, ref TVisitor visitor)
        where T1 : struct where T2 : struct where T3 : struct where TVisitor : struct, IProtoVisitor<T1, T2, T3>
    {
        world.EnsureUsable();
        int version = world.StructureVersion;
        var cache = world.CacheOf<T1, T2, T3>();
        var id = world.Id;
        var matches = cache.Matches;
        var columns = cache.Columns;
        for (int m = 0; m < cache.Count; m++)
        {
            var archetype = matches[m];
            int c1 = columns[m * 3], c2 = columns[m * 3 + 1], c3 = columns[m * 3 + 2];
            for (int c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.Chunks[c]!;
                var a = (T1[])chunk.Columns[c1]; var b = (T2[])chunk.Columns[c2]; var d = (T3[])chunk.Columns[c3];
                var entities = chunk.Entities;
                int count = chunk.Count;
                for (int r = 0; r < count; r++)
                {
                    visitor.Visit(new Entity(id, entities[r].Index, entities[r].Generation), ref a[r], ref b[r], ref d[r]);
                    if (world.StructureVersion != version) throw new InvalidOperationException("structure changed");
                }
            }
        }
    }
#endif
}
