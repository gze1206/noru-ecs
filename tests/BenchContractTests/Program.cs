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

// GH-23 AC-5
var array = Catalog.Create(Catalog.Archetype, "move/array");
var chunks = Catalog.Create(Catalog.Archetype, "move/chunks");
array.Setup(32); chunks.Setup(32);
try
{
    for (int i = 0; i < 4; i++)
    {
        double a = array.Run(), b = chunks.Run();
        if (Math.Abs(a - b) > 1e-5) throw new Exception($"array/chunks mismatch: {a} != {b}");
    }
}
finally { array.Cleanup(); chunks.Cleanup(); }
Console.WriteLine("PASS array-chunks-equivalence");

// GH-23 AC-5
var compareType = typeof(AddRemove10).Assembly.GetType("Noru.Ecs.Bench.CommandSetComparison");
if (compareType is null) throw new Exception("command Set comparison is missing");
if (compareType.IsSealed) throw new Exception("benchmark comparison type must not be sealed");
dynamic compare = Activator.CreateInstance(compareType)!;
compare.Setup();
try
{
    compare.Reset(); compare.Direct(); int direct = compare.Sum();
    compare.Reset(); compare.Buffered(); int buffered = compare.Sum();
    if (direct != buffered || direct != 10000) throw new Exception($"command Set mismatch: {direct}, {buffered}");
}
finally { compare.Cleanup(); }
Console.WriteLine("PASS command-set-equivalence");
