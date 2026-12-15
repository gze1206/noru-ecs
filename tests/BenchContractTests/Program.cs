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
    var arraySnapshot = array.GetType().GetMethod("SnapshotPositions")
        ?? throw new Exception("array position snapshot is missing");
    var chunkSnapshot = chunks.GetType().GetMethod("SnapshotPositions")
        ?? throw new Exception("chunk position snapshot is missing");
    Position[] ReadPositions(object instance, System.Reflection.MethodInfo method) =>
        (Position[])method.Invoke(instance, null)!;
    void ComparePositions(Position[] a, Position[] b)
    {
        if (a.Length != b.Length) throw new InvalidOperationException("position count differs");
        for (int j = 0; j < a.Length; j++)
            if (a[j].X != b[j].X || a[j].Y != b[j].Y)
                throw new InvalidOperationException($"position {j} differs: ({a[j].X}, {a[j].Y}) != ({b[j].X}, {b[j].Y})");
    }
    ComparePositions(ReadPositions(array, arraySnapshot), ReadPositions(chunks, chunkSnapshot));
    for (int i = 0; i < 4; i++)
    {
        array.Run(); chunks.Run();
        var a = ReadPositions(array, arraySnapshot);
        var b = ReadPositions(chunks, chunkSnapshot);
        ComparePositions(a, b);
        b[0].Y += 1;
        bool rejected = false;
        try { ComparePositions(a, b); } catch (InvalidOperationException) { rejected = true; }
        if (!rejected) throw new Exception("Y mismatch was not detected");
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
    var valuesMethod = compareType.GetMethod("SnapshotValues")
        ?? throw new Exception("command value snapshot is missing");
    compare.Reset(); compare.Direct();
    var direct = (int[])valuesMethod.Invoke(compare, null)!;
    compare.Reset(); compare.Buffered();
    var buffered = (int[])valuesMethod.Invoke(compare, null)!;
    if (direct.Length != 10000 || buffered.Length != direct.Length) throw new Exception("command Set count differs");
    for (int i = 0; i < direct.Length; i++)
        if (direct[i] != 1 || buffered[i] != direct[i]) throw new Exception($"command Set mismatch at {i}: {direct[i]}, {buffered[i]}");
}
finally { compare.Cleanup(); }
Console.WriteLine("PASS command-set-equivalence");
