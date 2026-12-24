using System.Text.Json;
using Noru.Ecs;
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
        if (Math.Abs(a - b) > 1e-5) throw new Exception($"array/chunks sum mismatch: {a} != {b}");
    }
}
finally { array.Cleanup(); chunks.Cleanup(); }
Console.WriteLine("PASS array-chunks-equivalence");

// GH-23 AC-5
// 공개 API로 별도 입력의 배열과 청크 연산을 대조한다. 벤치 객체 내부 값의 대조는 #33에서 다룬다.
const int entityCount = 32;
using (var world = new World(entityCount))
{
    var positions = new Position[entityCount];
    var velocities = new Velocity[entityCount];
    var factions = new Faction[entityCount];
    var entities = new Entity[entityCount];
    var rng = new Rng(42);
    for (int i = 0; i < entityCount; i++)
    {
        positions[i] = new Position { X = rng.NextFloat() * 2 - 1, Y = rng.NextFloat() * 2 - 1 };
        velocities[i] = new Velocity { X = rng.NextFloat() * .4f - .2f, Y = rng.NextFloat() * .4f - .2f };
        factions[i] = new Faction { Id = rng.Next(4) };
        entities[i] = world.Spawn(positions[i], velocities[i], factions[i]);
    }
    for (int round = 0; round < 4; round++)
    {
        for (int i = 0; i < entityCount; i++)
        {
            float scale = factions[i].Id == 0 ? 0.5f : 1f;
            positions[i].X += velocities[i].X * NoruScenario.Dt * scale;
            positions[i].Y += velocities[i].Y * NoruScenario.Dt * scale;
        }
        foreach (var chunk in world.Each<Position, Velocity, Faction>().Chunks())
        {
            var ps = chunk.Item1; var vs = chunk.Item2; var fs = chunk.Item3;
            for (int i = 0; i < chunk.Length; i++)
            {
                float scale = fs[i].Id == 0 ? 0.5f : 1f;
                ps[i].X += vs[i].X * NoruScenario.Dt * scale;
                ps[i].Y += vs[i].Y * NoruScenario.Dt * scale;
            }
        }
        for (int i = 0; i < entityCount; i++)
        {
            var actual = world.Get<Position>(entities[i]);
            if (positions[i].X != actual.X || positions[i].Y != actual.Y)
                throw new Exception($"position {i} differs: ({positions[i].X}, {positions[i].Y}) != ({actual.X}, {actual.Y})");
        }
    }
}
Console.WriteLine("PASS public-api-array-chunks-per-entity");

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
    if (direct != buffered || direct != 10000) throw new Exception($"command Set sum mismatch: {direct}, {buffered}");
}
finally { compare.Cleanup(); }
Console.WriteLine("PASS command-set-equivalence");

// GH-23 AC-5
using (var directWorld = new World(entityCount))
using (var bufferedWorld = new World(entityCount))
using (var commands = bufferedWorld.CreateCommandBuffer())
{
    var directEntities = new Entity[entityCount];
    var bufferedEntities = new Entity[entityCount];
    for (int i = 0; i < entityCount; i++)
    {
        directEntities[i] = directWorld.Create();
        bufferedEntities[i] = bufferedWorld.Create();
        directWorld.Set(directEntities[i], i);
        commands.Set(bufferedEntities[i], i);
    }
    commands.Flush();
    for (int i = 0; i < entityCount; i++)
    {
        int direct = directWorld.Get<int>(directEntities[i]);
        int buffered = bufferedWorld.Get<int>(bufferedEntities[i]);
        if (direct != i || buffered != direct) throw new Exception($"command Set mismatch at {i}: {direct}, {buffered}");
    }
}
Console.WriteLine("PASS public-api-command-set-per-entity");

// GH-33: 실제 측정 객체의 각 엔티티 값을 비교한다.
var arrayScenario = new MoveArray();
var chunkScenario = new MoveEach(MoveForm.Chunks);
arrayScenario.Setup(entityCount); chunkScenario.Setup(entityCount);
try
{
    var positionsField = typeof(MoveArray).GetField("positions", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
    var worldField = typeof(NoruScenario).GetField("World", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
    var actualWorld = (World)worldField.GetValue(chunkScenario)!;
    var handles = new Entity[entityCount];
    if (actualWorld.CopyQuery<Position, Velocity, Faction>(handles) != entityCount) throw new Exception("chunk entity count differs");
    for (int round = 0; round < 4; round++)
    {
        arrayScenario.Run(); chunkScenario.Run();
        var actualPositions = (Position[])positionsField.GetValue(arrayScenario)!;
        for (int i = 0; i < entityCount; i++)
        {
            var p = actualWorld.Get<Position>(handles[i]);
            if (p.X != actualPositions[i].X || p.Y != actualPositions[i].Y) throw new Exception($"benchmark position differs at {i}");
        }
    }
}
finally { arrayScenario.Cleanup(); chunkScenario.Cleanup(); }
Console.WriteLine("PASS benchmark-array-chunks-per-entity");

var commandScenario = new CommandSetComparison();
commandScenario.Setup();
try
{
    var flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    var commandWorld = (World)typeof(CommandSetComparison).GetField("world", flags)!.GetValue(commandScenario)!;
    var commandEntities = (Entity[])typeof(CommandSetComparison).GetField("entities", flags)!.GetValue(commandScenario)!;
    commandScenario.Reset(); commandScenario.Direct();
    var directValues = commandEntities.Select(e => commandWorld.Get<int>(e)).ToArray();
    commandScenario.Reset(); commandScenario.Buffered();
    for (int i = 0; i < commandEntities.Length; i++)
        if (directValues[i] != 1 || commandWorld.Get<int>(commandEntities[i]) != directValues[i])
            throw new Exception($"benchmark command Set differs at {i}");
}
finally { commandScenario.Cleanup(); }
Console.WriteLine("PASS benchmark-command-set-per-entity");

// GH-33: InProcessEmit이 실제 비교를 실행할 수 있어야 한다.
if (typeof(SpawnBaselineComparison).IsSealed)
    throw new Exception("Spawn benchmark comparison type must not be sealed");
SpawnBaselineComparison.Verify();
Console.WriteLine("PASS spawn-baseline-per-entity");

// GH-25 AC-3, AC-4: 비교판은 소유 스레드 검사만 달라야 한다.
var root = new DirectoryInfo(AppContext.BaseDirectory);
while (root != null && !File.Exists(Path.Combine(root.FullName, "global.json"))) root = root.Parent;
if (root == null) throw new Exception("repository root not found");
string originalWorld = File.ReadAllText(Path.Combine(root.FullName, "src/Noru.Ecs/World.cs")).Replace("\r\n", "\n");
string benchmarkWorld = File.ReadAllText(Path.Combine(root.FullName, "bench/Noru.Ecs.Bench.NoOwner/World.cs")).Replace("\r\n", "\n");
const string ownerGuard = "        if (Environment.CurrentManagedThreadId != ownerThreadId)\n            throw new InvalidOperationException(\"World can only be accessed from its owner thread.\");";
int guardPosition = originalWorld.IndexOf(ownerGuard, StringComparison.Ordinal);
if (guardPosition < 0 || originalWorld.IndexOf(ownerGuard, guardPosition + ownerGuard.Length, StringComparison.Ordinal) >= 0 ||
    originalWorld.Remove(guardPosition, ownerGuard.Length) != benchmarkWorld)
    throw new Exception("owner benchmark source differs beyond the owner guard");
OwnerGuardComparison.Verify();
Console.WriteLine("PASS owner-guard-source-and-values");

// GH-28 AC-9: 두 실행기의 각 엔티티 결과를 검사한다.
ParallelThroughput.Verify();
Console.WriteLine("PASS parallel-throughput-per-entity");
