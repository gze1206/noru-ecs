using Noru.Ecs;

// GH-23 AC-7
// GH-23 AC-8
// GH-23 AC-9
// GH-23 AC-10
static class AllocationCases
{
    const int Warmup = 100;
    const int Iterations = 1000;

    public static (string, Action)[] All() => new (string, Action)[]
    {
        ("allocation-budget-world", WorldOperations),
        ("allocation-budget-commands", CommandOperations),
        ("allocation-budget-scheduler", SchedulerOperations),
        ("allocation-budget-future", () => Console.WriteLine("  미구현: 구조 고정 병렬 순회, 월드 이미지 저장")),
    };

    static void Measure(string name, Action operation, Action? before = null, Action? after = null, long budget = 0)
    {
        for (int i = 0; i < Warmup; i++) { before?.Invoke(); operation(); after?.Invoke(); }
        long total = 0;
        for (int i = 0; i < Iterations; i++)
        {
            before?.Invoke();
            long start = GC.GetAllocatedBytesForCurrentThread();
            operation();
            total += GC.GetAllocatedBytesForCurrentThread() - start;
            after?.Invoke();
        }
        AllocationBudgets.Check(name, total, budget);
    }

    static void WorldOperations()
    {
        using var w = new World(8);
        Entity entity = w.Spawn(1);
        w.Set(entity, 1f); w.Set(entity, 1d); w.Set(entity, 1L);
        var scratch = new Entity[8];
        w.SetResource(1);
        Measure("each", () => { foreach (var row in w.Each<int>()) _ = row.Item1; });
        Measure("chunks", () => { foreach (var chunk in w.Each<int>().Chunks()) _ = chunk.Length; });
        Measure("copy-query", () => w.CopyQuery<int>(scratch));
        Measure("copy-query-2", () => w.CopyQuery<int, float>(scratch));
        Measure("copy-query-3", () => w.CopyQuery<int, float, double>(scratch));
        Measure("copy-query-4", () => w.CopyQuery<int, float, double, long>(scratch));
        Measure("copy-query-without", () => w.CopyQueryWithout<int, long>(scratch));
        Measure("copy-query-without-2", () => w.CopyQueryWithout<int, float, short>(scratch));
        Measure("copy-entities", () => w.CopyEntities(scratch));
        Measure("is-alive", () => w.IsAlive(entity));
        Measure("has", () => w.Has<int>(entity));
        Measure("try-get", () => w.TryGet<int>(entity, out _));
        Measure("get", () => { _ = w.Get<int>(entity); });
        Measure("set-existing", () => w.Set(entity, 1));
        Measure("try-get-resource", () => w.TryGetResource<int>(out _));
        long arrayBytes = 0;
        for (int i = 0; i < Warmup; i++) GC.KeepAlive(new Entity[1]);
        for (int i = 0; i < Iterations; i++)
        {
            long start = GC.GetAllocatedBytesForCurrentThread();
            GC.KeepAlive(new Entity[1]);
            arrayBytes += GC.GetAllocatedBytesForCurrentThread() - start;
        }
        Measure("query", () => { if (w.Query<int>().Length != 1) throw new Exception("query result count"); }, budget: arrayBytes);
        Measure("query-2", () => { if (w.Query<int, float>().Length != 1) throw new Exception("query result count"); }, budget: arrayBytes);
        Measure("query-3", () => { if (w.Query<int, float, double>().Length != 1) throw new Exception("query result count"); }, budget: arrayBytes);
        Measure("query-4", () => { if (w.Query<int, float, double, long>().Length != 1) throw new Exception("query result count"); }, budget: arrayBytes);
        Measure("query-without", () => { if (w.QueryWithout<int, short>().Length != 1) throw new Exception("query result count"); }, budget: arrayBytes);
        Measure("query-without-2", () => { if (w.QueryWithout<int, float, short>().Length != 1) throw new Exception("query result count"); }, budget: arrayBytes);
        Measure("query-entities", () => { if (w.QueryEntities().Length != 1) throw new Exception("query result count"); }, budget: arrayBytes);
        w.Destroy(entity);
        Measure("create", () => entity = w.Create(), after: () => w.Destroy(entity));
        Measure("spawn", () => entity = w.Spawn(1), after: () => w.Destroy(entity));
        Measure("destroy", () => w.Destroy(entity), before: () => entity = w.Create());
        entity = w.Create();
        Measure("set-add", () => w.Set(entity, 1), after: () => w.Remove<int>(entity));
        Measure("remove", () => w.Remove<int>(entity), before: () => w.Set(entity, 1));
        Measure("send-event", () => w.SendEvent(1), after: () => w.AdvanceEvents());
        Measure("read-events", () => { int count = 0; foreach (var value in w.ReadEvents<int>()) count++; if (count != 1) throw new Exception($"expected one event, got {count}"); });
        Measure("advance-events", () => w.AdvanceEvents(), before: () => w.SendEvent(1), after: () => { int count = 0; foreach (var value in w.ReadEvents<int>()) count++; if (count != 1) throw new Exception($"expected one advanced event, got {count}"); });

    }

    static void CommandOperations()
    {
        using var w = new World(8);
        Entity entity = w.Spawn(1);
        using var b = w.CreateCommandBuffer();
        Measure("command-create", () => b.Create(), after: b.Clear);
        PendingEntity pending = default;
        Measure("command-pending-set", () => b.Set(pending, 1), before: () => pending = b.Create(), after: b.Clear);
        Measure("command-spawn", () => b.Spawn(1), after: b.Clear);
        Measure("command-remove", () => b.Remove<int>(entity), after: b.Clear);
        Measure("command-destroy", () => b.Destroy(entity), after: b.Clear);
        Measure("command-flush", () => b.Flush(), before: () => b.Set(entity, 1));
    }

    static void SchedulerOperations()
    {
        using var w = new World(8);
        Entity entity = w.Spawn(1);
        using var scheduler = new Scheduler(w);
        scheduler.Add(ctx => { for (int i = 0; i < 100; i++) ctx.Commands.Set(entity, 1); });
        Measure("scheduler-update", () => scheduler.Update(0));
    }
}
