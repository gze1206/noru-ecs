// 이전 백엔드(값 페이지 + 존재 배열) 전용 프로토타입이다. Noru.Ecs.Bench.Scenarios.Legacy에서만 컴파일한다(2단계 ChunkDiag 근거).
using Noru.Ecs.Legacy;
namespace Noru.Ecs.Bench.Legacy;

/// <summary>
/// 공개 API가 아닌 청크 순회 프로토타입(내부 저장소 직접 접근, InternalsVisibleTo). 직접 순회 API 형태를 고를 때
/// 네이티브·NativeAOT·WASM에서 같은 코드로 비교하려고 둔다. chunk = 페이지 Span + 존재 마스크, runs = 모든 타입을 가진 연속 구간의 정렬된 Span.
/// </summary>
public sealed class MoveProto(bool runs) : NoruScenario
{
    public override string Name => runs ? "move/proto-runs" : "move/proto-chunk";
    protected override void SetupCore(int n) => Populate(n, n, false);

    public override double Run()
    {
        var s1 = World.StoreOf<Position>()!; var s2 = World.StoreOf<Velocity>()!; var s3 = World.StoreOf<Faction>()!;
        var m1 = s1.Present; var m2 = s2.Present; var m3 = s3.Present;
        int end = World.SlotCount;
        double sum = 0;
        for (int page = 0, start = 0; start < end; page++, start += 256)
        {
            var a = s1.Pages[page]; var b = s2.Pages[page]; var c = s3.Pages[page];
            if (a == null || b == null || c == null) continue;
            int stop = Math.Min(start + 256, end);
            if (!runs)
            {
                int len = stop - start;
                Span<Position> ps = a.AsSpan(0, len); ReadOnlySpan<Velocity> vs = b.AsSpan(0, len); ReadOnlySpan<Faction> fs = c.AsSpan(0, len);
                ReadOnlySpan<bool> k1 = m1.AsSpan(start, len), k2 = m2.AsSpan(start, len), k3 = m3.AsSpan(start, len);
                for (int o = 0; o < ps.Length; o++)
                {
                    if (!k1[o] || !k2[o] || !k3[o]) continue;
                    ref var p = ref ps[o];
                    float s = fs[o].Id == 0 ? 0.5f : 1f;
                    p.X += vs[o].X * Dt * s; p.Y += vs[o].Y * Dt * s;
                    sum += p.X;
                }
                continue;
            }
            int i = start;
            while (i < stop)
            {
                while (i < stop && !(m1[i] && m2[i] && m3[i])) i++;
                int runStart = i;
                while (i < stop && m1[i] && m2[i] && m3[i]) i++;
                int n = i - runStart;
                if (n == 0) continue;
                var ps = a.AsSpan(runStart - start, n); ReadOnlySpan<Velocity> vs = b.AsSpan(runStart - start, n); ReadOnlySpan<Faction> fs = c.AsSpan(runStart - start, n);
                for (int o = 0; o < ps.Length; o++)
                {
                    ref var p = ref ps[o];
                    float s = fs[o].Id == 0 ? 0.5f : 1f;
                    p.X += vs[o].X * Dt * s; p.Y += vs[o].Y * Dt * s;
                    sum += p.X;
                }
            }
        }
        return sum;
    }
}
