using BenchmarkDotNet.Attributes;

namespace Noru.Ecs.Bench;

/// <summary>
/// 직접 순회 API 형태 비교(2단계). 같은 이동 1프레임을 형태별로 돈다. 월드 모양(Shape)은 dense(모든 엔티티가 세 컴포넌트),
/// frag10/frag50/frag90(진영이 무작위 10%/50%/90% 빠짐), runL(구간 길이를 L로 고정), holes10(무작위 10% 파괴), churned(10% churn 10회 직후)다.
/// Proto_Visitor는 공개 API가 아닌 방문자 프로토타입이다(내부 저장소 직접 접근). 페이지 청크(마스크) 프로토타입은 러너의 move/proto-chunk에 있다.
/// </summary>
public class AccessForms
{
    [Params(10_000, 100_000)] public int N;
    [ParamsSource(nameof(AllShapes))] public string Shape = "dense";
    public static IEnumerable<string> AllShapes => new[] { "dense" }.Concat(NoruScenarios.Shapes);
    private NoruScenario copy = null!, each = null!, chunks = null!, visitor = null!;

    private NoruScenario Make(MoveForm form) => Shape == "dense" ? new MoveEach(form) : new MoveShaped(Shape, form);

    [GlobalSetup]
    public void Setup()
    {
        copy = Shape == "dense" ? new MoveCopyQuery() : new MoveShaped(Shape, MoveForm.CopyQuery);
        each = Make(MoveForm.Each);
        chunks = Make(MoveForm.Chunks);
        visitor = Make(MoveForm.Visitor);
        foreach (var s in new[] { copy, each, chunks, visitor }) s.Setup(N);
    }

    [GlobalCleanup] public void Cleanup() { copy.Cleanup(); each.Cleanup(); chunks.Cleanup(); visitor.Cleanup(); }

    [Benchmark(Baseline = true)] public double CopyQuery_Get() => copy.Run();
    [Benchmark] public double Each_Enumerator() => each.Run();
    [Benchmark] public double Each_Chunks() => chunks.Run();
    [Benchmark] public double Proto_Visitor() => visitor.Run();
}
