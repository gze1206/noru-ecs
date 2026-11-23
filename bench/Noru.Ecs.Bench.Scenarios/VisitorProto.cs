using Noru.Ecs;
namespace Noru.Ecs.Bench;

/// <summary>
/// 값 형식 방문자 순회(API 후보 A2)의 벤치 전용 프로토타입. 공개 API에서 뺐고(소유자 결정: A1+A4 공개, A2는 프로토타입 유지), 내부 저장소를
/// InternalsVisibleTo로 읽는다. 일치 아키타입 청크를 돈다.
/// </summary>
public interface IProtoVisitor<T1, T2, T3> where T1 : struct where T2 : struct where T3 : struct
{
    void Visit(Entity entity, ref T1 c1, ref T2 c2, ref T3 c3);
}

public static class VisitorProto
{
    /// <summary>일치 아키타입 캐시의 청크마다 행을 돈다(구조 버전 검사 포함).</summary>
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
}
