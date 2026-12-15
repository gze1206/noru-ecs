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
        var scratch = new Entity[8];
        w.SetResource(1);
        Measure("each", () => { foreach (var row in w.Each<int>()) _ = row.Item1; });
        Measure("chunks", () => { foreach (var chunk in w.Each<int>().Chunks()) _ = chunk.Length; });
        Measure("copy-query", () => w.CopyQuery<int>(scratch));
        Measure("copy-query-without", () => w.CopyQueryWithout<int, long>(scratch));
        Measure("copy-entities", () => w.CopyEntities(scratch));
        Measure("is-alive", () => w.IsAlive(entity));
        Measure("has", () => w.Has<int>(entity));
        Measure("try-get", () => w.TryGet<int>(entity, out _));
        Measure("get", () => { _ = w.Get<int>(entity); });
        Measure("set-existing", () => w.Set(entity, 1));
        Measure("try-get-resource", () => w.TryGetResource<int>(out _));
        w.Destroy(entity);
        Measure("create", () => entity = w.Create(), after: () => w.Destroy(entity));
        Measure("spawn", () => entity = w.Spawn(1), after: () => w.Destroy(entity));
        Measure("destroy", () => w.Destroy(entity), before: () => entity = w.Create());
        entity = w.Create();
        Measure("set-add", () => w.Set(entity, 1), after: () => w.Remove<int>(entity));
        Measure("remove", () => w.Remove<int>(entity), before: () => w.Set(entity, 1));
        Measure("send-event", () => w.SendEvent(1), after: () => w.AdvanceEvents());
        Measure("read-events", () => { foreach (var value in w.ReadEvents<int>()) _ = value; });
        Measure("advance-events", () => w.AdvanceEvents());

        entity = w.Spawn(1);
        long arrayBytes = 0;
        for (int i = 0; i < Warmup; i++) GC.KeepAlive(new Entity[1]);
        for (int i = 0; i < Iterations; i++)
        {
            long start = GC.GetAllocatedBytesForCurrentThread();
            GC.KeepAlive(new Entity[1]);
            arrayBytes += GC.GetAllocatedBytesForCurrentThread() - start;
        }
        Measure("query", () => { if (w.Query<int>().Length != 1) throw new Exception("query result count"); }, budget: arrayBytes);
    }

    static void CommandOperations()
    {
        using var w = new World(8);
        Entity entity = w.Spawn(1);
        using var b = w.CreateCommandBuffer();
        Measure("command-create", () => b.Create(), after: b.Clear);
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
