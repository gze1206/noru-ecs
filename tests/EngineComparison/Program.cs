using System.Text;
using EngineComparison;

IEngine[] engines = [new PresentationEcsEngine(), new ArchEngine(), new GuardedEngine(new ArchEngine()), new FrifloEngine()];
var results = new Dictionary<string, List<ScenarioResult>>();
foreach (var engine in engines)
{
    var list = new List<ScenarioResult>();
    foreach (var scenario in Scenarios.All()) list.Add(scenario(engine));
    results[engine.Name] = list;
}

var sb = new StringBuilder();
var names = results.Values.First().Select(r => r.Name).ToArray();
sb.AppendLine("| 시나리오 | " + string.Join(" | ", results.Keys) + " |");
sb.AppendLine("|---|" + string.Concat(results.Keys.Select(_ => "---|")));
for (int i = 0; i < names.Length; i++)
    sb.AppendLine($"| {names[i]} | " + string.Join(" | ", results.Values.Select(l => l[i].Verdict.ToString().ToUpperInvariant())) + " |");
sb.AppendLine();
foreach (var (engine, list) in results)
{
    sb.AppendLine($"## {engine}");
    foreach (var r in list) sb.AppendLine($"- {r.Name} [{r.Verdict.ToString().ToUpperInvariant()}] {r.Notes}");
    sb.AppendLine();
}
Console.WriteLine(sb.ToString());

var outDir = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "artifacts", "engine-comparison");
Directory.CreateDirectory(outDir);
File.WriteAllText(Path.Combine(outDir, "results.md"), sb.ToString());

// 기준선(PresentationEcs)의 FAIL만 종료 코드로 알린다. 다른 엔진의 FAIL은 비교 결과이지 이 저장소의 결함이 아니다.
return results["PresentationEcs"].Any(r => r.Verdict == Verdict.Fail) ? 1 : 0;
