using Noru.Ecs;

static class MoveThroughputTests
{
    public static (string, Action)[] All() => new (string, Action)[]
    {
        ("gh29-move-values-and-invalid-handles", MoveValues),
        ("gh29-chunks-empty-and-boundaries", ChunkBoundaries),
        ("gh29-warm-move-and-chunks-allocation", Allocation),
    };

    // GH-29 AC-7
    static void MoveValues()
    {
        using var w = new World(32, uint.MaxValue, 100, chunkBytes: 40, firstChunkRows: 1);
        var entities = new Entity[17];
        for (int i = 0; i < entities.Length; i++) entities[i] = w.Spawn(i, (long)(1000 + i));
        var added = new bool[entities.Length];
        foreach (int i in new[] { 0, 8, 16, 1, 15, 7 })
        {
            w.Set(entities[i], (short)(i + 10));
            added[i] = true;
            for (int j = 0; j < entities.Length; j++)
            {
                Check(w.Get<int>(entities[j]) == j && w.Get<long>(entities[j]) == 1000 + j);
                Check(w.TryGet<short>(entities[j], out var value) == added[j]);
                if (added[j]) Check(value == j + 10);
            }
        }
        foreach (int i in new[] { 8, 0, 15, 16, 7, 1 })
        {
            Check(w.Get<short>(entities[i]) == i + 10);
            Check(w.Remove<short>(entities[i]));
            Check(!w.Remove<short>(entities[i]));
        }
        for (int i = 0; i < entities.Length; i++)
            Check(w.Get<int>(entities[i]) == i && w.Get<long>(entities[i]) == 1000 + i && !w.Has<short>(entities[i]));
        var stale = entities[0];
        Check(w.Destroy(stale));
        var replacement = w.Spawn(99, 199L);
        Check(!w.Remove<short>(stale));
        try { w.Set(stale, (short)1); throw new Exception("stale Set accepted"); }
        catch (ArgumentException) { }
        Check(w.Get<int>(replacement) == 99 && w.Get<long>(replacement) == 199);
    }

    // GH-29 AC-8
    static void ChunkBoundaries()
    {
        using var w = new World(32, uint.MaxValue, 100, chunkBytes: 40, firstChunkRows: 1);
        var query = w.Each<int, long>();
        int count = 0;
        foreach (var chunk in query.Chunks()) count += chunk.Length;
        Check(count == 0);
        var entities = new Entity[17];
        var expected = new Dictionary<Entity, (int First, long Second)>();
        for (int i = 0; i < entities.Length; i++)
        {
            entities[i] = w.Spawn(i, (long)(1000 + i));
            expected.Add(entities[i], (i, 1000L + i));
        }
        w.Set(entities[8], (short)1);
        var seen = new HashSet<Entity>();
        foreach (var chunk in query.Chunks())
            for (int i = 0; i < chunk.Length; i++)
            {
                var entity = chunk.EntityAt(i);
                Check(seen.Add(entity));
                Check(expected.TryGetValue(entity, out var values));
                Check(chunk.Item1[i] == values.First && chunk.Item2[i] == values.Second);
            }
        Check(seen.Count == entities.Length && entities.All(seen.Contains));
    }

    // GH-29 AC-9
    static void Allocation()
    {
        using var w = new World(32, uint.MaxValue, 100, chunkBytes: 40, firstChunkRows: 1);
        var entities = new Entity[17];
        for (int i = 0; i < entities.Length; i++) entities[i] = w.Spawn(i, (long)i);
        var query = w.Each<int, long>();
        int total = 0;
        void Cycle()
        {
            foreach (var entity in entities) w.Set(entity, (short)1);
            foreach (var entity in entities) if (!w.Remove<short>(entity)) throw new Exception("remove failed");
            foreach (var chunk in query.Chunks()) total += chunk.Length;
        }
        for (int i = 0; i < 100; i++) Cycle();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) Cycle();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Check(total == 1100 * entities.Length);
        if (bytes != 0) throw new Exception($"expected zero bytes, got {bytes}");
    }

    static void Check(bool condition) { if (!condition) throw new Exception("GH-29 assertion failed"); }
}
