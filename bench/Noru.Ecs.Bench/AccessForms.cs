using BenchmarkDotNet.Attributes;

namespace Noru.Ecs.Bench;

/// <summary>
/// 직접 순회 API 형태 비교(2단계에서 시작, 3단계에서 백엔드 비교를 더함). 같은 이동 1프레임을 형태별로 돈다.
/// 월드 모양(Shape)은 dense(모든 엔티티가 세 컴포넌트), frag10/frag50/frag90(진영이 무작위 10%/50%/90% 빠짐), runL(진영 빠짐 간격 L),
/// holes10(무작위 10% 파괴), churned(10% churn 10회 직후), mixed8(무관한 컴포넌트 셋을 무작위로 가져 아키타입이 8개로 나뉨)이다.
/// Backend는 legacy(이전 타입별 저장소) 또는 archetype(3단계). Proto_Visitor는 공개 API가 아닌 방문자 프로토타입(A2)이다.
/// </summary>
public class AccessForms
{
    [Params(10_000, 100_000)] public int N;
    [ParamsSource(nameof(AllShapes))] public string Shape = "dense";
    [Params(Catalog.Legacy, Catalog.Archetype)] public string Backend = Catalog.Archetype;
    public static IEnumerable<string> AllShapes => new[] { "dense" }.Concat(NoruScenarios.Shapes);
    private BenchScenario copy = null!, each = null!, chunks = null!, visitor = null!;

    private BenchScenario Make(string form) =>
        Bench.Make.Scenario(Backend, Shape == "dense" ? $"move/{form}" : $"move-{Shape}/{form}", N);

    [GlobalSetup]
    public void Setup()
    {
        copy = Make("copyquery");
        each = Make("each");
        chunks = Make("chunks");
        visitor = Make("proto-visitor");
    }

    [GlobalCleanup] public void Cleanup() { copy.Cleanup(); each.Cleanup(); chunks.Cleanup(); visitor.Cleanup(); }

    [Benchmark(Baseline = true)] public double CopyQuery_Get() => copy.Run();
    [Benchmark] public double Each_Enumerator() => each.Run();
    [Benchmark] public double Each_Chunks() => chunks.Run();
    [Benchmark] public double Proto_Visitor() => visitor.Run();
}
