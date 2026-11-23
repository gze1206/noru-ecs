using BenchmarkDotNet.Attributes;

namespace Noru.Ecs.Bench;

/// <summary>
/// POH(Pinned Object Heap) 득실 확인. 값 페이지(256슬롯)를 보통 배열과 GC.AllocateArray(pinned: true)로 만들 때의
/// 할당 비용과 순회 비용을 비교한다. 라이브러리는 바꾸지 않고 같은 모양의 배열로만 잰다.
/// </summary>
public class PohProbe
{
    private const int PageSize = 256;
    [Params(400)] public int Pages;   // 102,400슬롯
    private Position[][] normal = [];
    private Position[][] pinned = [];

    [GlobalSetup]
    public void Setup()
    {
        normal = new Position[Pages][];
        pinned = new Position[Pages][];
        for (int i = 0; i < Pages; i++)
        {
            normal[i] = new Position[PageSize];
            pinned[i] = GC.AllocateArray<Position>(PageSize, pinned: true);
            for (int j = 0; j < PageSize; j++) { normal[i][j].X = j; pinned[i][j].X = j; }
        }
    }

    [Benchmark(Baseline = true)]
    public object AllocPage_Normal() => new Position[PageSize];

    [Benchmark]
    public object AllocPage_Pinned() => GC.AllocateArray<Position>(PageSize, pinned: true);

    [Benchmark]
    public double Iterate_Normal()
    {
        double sum = 0;
        foreach (var page in normal) foreach (ref var p in page.AsSpan()) { p.X += 1; sum += p.X; }
        return sum;
    }

    [Benchmark]
    public double Iterate_Pinned()
    {
        double sum = 0;
        foreach (var page in pinned) foreach (ref var p in page.AsSpan()) { p.X += 1; sum += p.X; }
        return sum;
    }
}
