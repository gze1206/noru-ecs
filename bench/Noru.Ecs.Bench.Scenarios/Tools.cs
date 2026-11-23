using System.Globalization;
using System.Runtime.InteropServices;

namespace Noru.Ecs.Bench;

/// <summary>
/// 3단계 측정 도구. chunksweep = 청크 크기·첫 청크 행 수를 바꿔 같은 시나리오를 같은 프로세스에서 잰다(청크 크기 결정 근거).
/// memstats = 엔티티 수와 아키타입 수에 따른 메모리(GC.GetTotalMemory(true) 차이, 이전·새 백엔드 나란히).
/// </summary>
public static class Tools
{
    /// <summary>(청크 바이트, 첫 청크 행 수). 첫 청크 0은 처음부터 전체 크기다.</summary>
    public static readonly (int Bytes, int FirstRows)[] ChunkConfigs =
    {
        (2 * 1024, 32), (4 * 1024, 32), (8 * 1024, 32), (16 * 1024, 32), (32 * 1024, 32), (64 * 1024, 32),
        (16 * 1024, 0), (16 * 1024, 8), (16 * 1024, 128),
    };

    public static readonly (string Scenario, int N)[] SweepScenarios =
    {
        ("move/chunks", 10_000), ("move/chunks", 100_000), ("move/each", 10_000), ("move/each", 100_000),
        ("move-frag50/chunks", 100_000), ("move-mixed8/chunks", 100_000), ("query4/each", 100_000),
        ("addremove/10pct", 10_000), ("churn/10pct-spawn", 10_000), ("lifecycle/spawn", 10_000),
        ("access/get3-shuffled", 100_000),
    };

    public static void ChunkSweep(string? outPath, string mode)
    {
        Console.WriteLine($"# chunksweep mode={mode} runtime={RuntimeInformation.FrameworkDescription}");
        var lines = new List<string>();
        ScenarioRunner.Measure(Catalog.Create(Catalog.Archetype, "move/chunks"), 10_000, minWarmupMs: 1000);
        var filter = Environment.GetEnvironmentVariable("BENCH_FILTER");
        // 바깥 루프가 시나리오라 같은 시나리오의 청크 크기 변형들이 시간상 붙어 있다.
        foreach (var (name, n) in SweepScenarios)
        {
            if (!string.IsNullOrEmpty(filter) && !System.Text.RegularExpressions.Regex.IsMatch(name, filter)) continue;
            foreach (var (bytes, first) in ChunkConfigs)
            {
                NoruScenario.ChunkBytes = bytes;
                NoruScenario.FirstChunkRows = first;
                try
                {
                    var r = ScenarioRunner.Measure(Catalog.Create(Catalog.Archetype, name), n);
                    string json = ScenarioRunner.ToJson(r).Insert(1, $"\"chunkBytes\":{bytes},\"firstChunkRows\":{first},");
                    Console.WriteLine(json);
                    lines.Add(json);
                }
                finally
                {
                    NoruScenario.ChunkBytes = 0;
                    NoruScenario.FirstChunkRows = -1;
                }
            }
        }
        Write(outPath, mode, lines);
    }

    public static void MemStats(string? outPath)
    {
        Console.WriteLine($"# memstats runtime={RuntimeInformation.FrameworkDescription}");
        var lines = new List<string>();
        foreach (int n in new[] { 1_000, 10_000, 100_000 })
        {
            lines.Add(Measure("dense", Catalog.Legacy, "createset", n, 1, () => DenseLegacy(n)));
            lines.Add(Measure("dense", Catalog.Archetype, "createset", n, 1, () => DenseArchetype(n, spawn: false)));
            lines.Add(Measure("dense", Catalog.Archetype, "spawn", n, 1, () => DenseArchetype(n, spawn: true)));
        }
        foreach (int kinds in new[] { 1, 16, 128, 1024 })
            foreach (int perKind in new[] { 1, 10, 100 })
            {
                lines.Add(Measure("combos", Catalog.Legacy, "createset", kinds * perKind, kinds, () => CombosLegacy(kinds, perKind)));
                lines.Add(Measure("combos", Catalog.Archetype, "createset", kinds * perKind, kinds, () => CombosArchetype(kinds, perKind, firstRows: -1)));
                lines.Add(Measure("combos", Catalog.Archetype, "createset-fullchunk", kinds * perKind, kinds, () => CombosArchetype(kinds, perKind, firstRows: 0)));
                lines.Add(Measure("combos", Catalog.Archetype, "createset-first8", kinds * perKind, kinds, () => CombosArchetype(kinds, perKind, firstRows: 8)));
            }
        Write(outPath, "memstats", lines);
    }

    private static string Measure(string shape, string backend, string mode, int entities, int kinds, Func<IDisposable> build)
    {
        build().Dispose();   // JIT·정적 초기화를 측정 밖으로
        long before = GC.GetTotalMemory(true);
        var world = build();
        long after = GC.GetTotalMemory(true);
        string extra = world is World w ? StorageStats(w) : "";
        GC.KeepAlive(world);
        world.Dispose();
        long bytes = after - before;
        string json = "{" + $"\"shape\":\"{shape}\",\"backend\":\"{backend}\",\"mode\":\"{mode}\",\"entities\":{entities},\"kinds\":{kinds}," +
            $"\"bytes\":{bytes},\"bytesPerEntity\":{(bytes / (double)Math.Max(1, entities)).ToString("0.0", CultureInfo.InvariantCulture)}{extra}" + "}";
        Console.WriteLine(json);
        return json;
    }

    /// <summary>아키타입 백엔드 내부 통계: 아키타입 수, 활성·예비 청크 수, 할당 행 대비 사용 행.</summary>
    private static string StorageStats(World w)
    {
        int archetypes = w.Archetypes.Count, active = 0, spare = 0;
        long rows = 0, used = 0;
        foreach (var a in w.Archetypes)
        {
            used += a.Count;
            for (int c = 0; c < a.Chunks.Length; c++)
            {
                var chunk = a.Chunks[c];
                if (chunk == null) continue;
                if (c < a.ChunkCount) active++; else spare++;
                rows += chunk.Capacity;
            }
        }
        return $",\"archetypes\":{archetypes},\"activeChunks\":{active},\"spareChunks\":{spare},\"allocatedRows\":{rows},\"usedRows\":{used}";
    }

    private static IDisposable DenseLegacy(int n)
    {
        var w = new Noru.Ecs.Legacy.World(n);
        for (int i = 0; i < n; i++)
        {
            var e = w.Create();
            w.Set(e, new Position { X = i }); w.Set(e, new Velocity { X = i }); w.Set(e, new Faction { Id = i & 3 });
        }
        return w;
    }

    private static IDisposable DenseArchetype(int n, bool spawn)
    {
        var w = new World(n);
        for (int i = 0; i < n; i++)
        {
            if (spawn) { w.Spawn(new Position { X = i }, new Velocity { X = i }, new Faction { Id = i & 3 }); continue; }
            var e = w.Create();
            w.Set(e, new Position { X = i }); w.Set(e, new Velocity { X = i }); w.Set(e, new Faction { Id = i & 3 });
        }
        return w;
    }

    // 조합 k(1..kinds, 10비트 부분집합)마다 perKind개. 엔티티는 조합 순서대로 섞어 만든다(슬롯 공간에서 조합이 섞임).
    private static IDisposable CombosLegacy(int kinds, int perKind)
    {
        var w = new Noru.Ecs.Legacy.World(kinds * perKind);
        for (int j = 0; j < perKind; j++)
            for (int k = 1; k <= kinds; k++) SetBits(w, w.Create(), k);
        return w;
    }

    private static IDisposable CombosArchetype(int kinds, int perKind, int firstRows)
    {
        var w = firstRows < 0 ? new World(kinds * perKind)
            : new World(kinds * perKind, uint.MaxValue, 1_000_000, World.DefaultChunkBytes, firstRows);
        for (int j = 0; j < perKind; j++)
            for (int k = 1; k <= kinds; k++) SetBits(w, w.Create(), k);
        return w;
    }

    private static void SetBits(Noru.Ecs.Legacy.World w, Noru.Ecs.Legacy.Entity e, int k)
    {
        if ((k & 1) != 0) w.Set(e, new M0()); if ((k & 2) != 0) w.Set(e, new M1()); if ((k & 4) != 0) w.Set(e, new M2());
        if ((k & 8) != 0) w.Set(e, new M3()); if ((k & 16) != 0) w.Set(e, new M4()); if ((k & 32) != 0) w.Set(e, new M5());
        if ((k & 64) != 0) w.Set(e, new M6()); if ((k & 128) != 0) w.Set(e, new M7()); if ((k & 256) != 0) w.Set(e, new M8());
        if ((k & 512) != 0) w.Set(e, new M9());
    }

    private static void SetBits(World w, Entity e, int k)
    {
        if ((k & 1) != 0) w.Set(e, new M0()); if ((k & 2) != 0) w.Set(e, new M1()); if ((k & 4) != 0) w.Set(e, new M2());
        if ((k & 8) != 0) w.Set(e, new M3()); if ((k & 16) != 0) w.Set(e, new M4()); if ((k & 32) != 0) w.Set(e, new M5());
        if ((k & 64) != 0) w.Set(e, new M6()); if ((k & 128) != 0) w.Set(e, new M7()); if ((k & 256) != 0) w.Set(e, new M8());
        if ((k & 512) != 0) w.Set(e, new M9());
    }

    private static void Write(string? outPath, string mode, List<string> lines)
    {
        if (outPath == null) return;
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outPath))!);
        File.WriteAllText(outPath, "{\"mode\":\"" + mode + "\",\"runtime\":\"" + RuntimeInformation.FrameworkDescription + "\",\"results\":[\n" + string.Join(",\n", lines) + "\n]}\n");
    }
}
