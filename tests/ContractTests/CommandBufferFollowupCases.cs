using Noru.Ecs;

static class CommandBufferFollowupCases
{
    public static (string, Action)[] All() => new (string, Action)[]
    {
        ("command-buffer-10000-additions-allocation", AdditionsAllocateNothing),
        ("command-buffer-failed-flush-reuse", FailedFlushReuse),
    };

    // GH-26 AC-1, GH-26 AC-2
    static void AdditionsAllocateNothing()
    {
        const int count = 10_000;
        using var world = new World(count, maxCapacity: count);
        using var buffer = world.CreateCommandBuffer();
        var entities = new Entity[count];
        for (int i = 0; i < count; i++) entities[i] = world.Create();
        void RecordAndFlush()
        {
            for (int i = 0; i < count; i++) buffer.Set(entities[i], i);
            var report = buffer.Flush();
            if (report.Applied != count || report.Skipped != 0) throw new Exception("Incorrect flush report");
        }
        void Remove()
        {
            for (int i = 0; i < count; i++) if (!world.Remove<int>(entities[i])) throw new Exception("Missing component");
        }
        for (int i = 0; i < 5; i++) { RecordAndFlush(); Remove(); }
        long before = GC.GetAllocatedBytesForCurrentThread();
        RecordAndFlush();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        if (allocated != 0) throw new Exception($"Expected 0 bytes, got {allocated}");
        for (int i = 0; i < count; i++) if (world.Get<int>(entities[i]) != i) throw new Exception("Incorrect component value");
    }

    // GH-26 AC-3, GH-26 AC-4
    static void FailedFlushReuse()
    {
        using var world = new World(2, maxCapacity: 2);
        using var buffer = world.CreateCommandBuffer();
        var existing = world.Create();
        buffer.Set(existing, 42);
        var created = buffer.Create();
        var failed = buffer.Create();
        buffer.Set(existing, 99);
        try { buffer.Flush(); throw new Exception("Expected capacity exception"); }
        catch (InvalidOperationException) { }
        if (world.Get<int>(existing) != 42 || buffer.Count != 0 || buffer.Resolve(created) is null || buffer.Resolve(failed) is not null)
            throw new Exception("Failed flush did not preserve partial results");
        try { buffer.Set(created, 1); throw new Exception("Expected stale token rejection"); }
        catch (ArgumentException) { }
        buffer.Set(existing, 7);
        var report = buffer.Flush();
        if (report.Applied != 1 || report.Skipped != 0 || world.Get<int>(existing) != 7)
            throw new Exception("Buffer could not be reused after failure");
        buffer.Set(existing, 99);
        buffer.Clear();
        if (buffer.Count != 0 || buffer.Resolve(created) is not null || world.Get<int>(existing) != 7)
            throw new Exception("Clear did not discard pending state");
        buffer.Set(existing, 8);
        report = buffer.Flush();
        if (report.Applied != 1 || report.Skipped != 0 || world.Get<int>(existing) != 8)
            throw new Exception("Buffer could not be reused after clear");
    }
}
