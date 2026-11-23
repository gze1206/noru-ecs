namespace Noru.Ecs.Bench;

/// <summary>
/// 값 형식 방문자 순회(API 후보 A2)의 벤치 전용 프로토타입. 공개 API에서 뺐고(코디네이터 결정 대기), 내부 저장소를
/// InternalsVisibleTo로 읽는다. 선택되면 라이브러리 Each.cs로 옮긴다(옮길 때는 포함 타입 수별 4벌과 제외 조건을 같이 만든다).
/// </summary>
public interface IProtoVisitor<T1, T2, T3> where T1 : struct where T2 : struct where T3 : struct
{
    void Visit(Entity entity, ref T1 c1, ref T2 c2, ref T3 c3);
}

public static class VisitorProto
{
    /// <summary>이전에 라이브러리에 있던 EachQuery.ForEach와 같은 루프(구조 버전 검사 포함).</summary>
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
}
