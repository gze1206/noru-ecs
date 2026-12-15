using System.Text.Json;
using Noru.Ecs.Bench;

// GH-23 AC-12
double[] raw = [1.5, 99, 2.5];
var result = ScenarioRunner.Summarize("archetype", "sample", 10, 1, raw, 0, 0);
using var json = JsonDocument.Parse(ScenarioRunner.ToJson(result));
if (!json.RootElement.TryGetProperty("sampleTimesMs", out var samples))
    throw new Exception("측정 JSON에 원시 시간 표본이 없다");
if (!samples.EnumerateArray().Select(x => x.GetDouble()).SequenceEqual(raw))
    throw new Exception("측정 JSON의 원시 시간 표본이 원본과 다르다");
Console.WriteLine("PASS raw-samples");
