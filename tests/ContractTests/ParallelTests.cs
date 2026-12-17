using Noru.Ecs;

static class ParallelTests
{
    public static (string, Action)[] All() => new (string, Action)[] {
        ("parallel-each-deterministic-merge", DeterministicMerge),
        ("parallel-each-world-access-rejected", GuardedAccess),
        ("parallel-each-included-read-rejected", IncludedRead),
        ("parallel-each-failure-discard", FailureDiscard),
        ("parallel-each-invalid-executor", InvalidExecutor),
        ("parallel-each-sequential-zero-allocation", ZeroAllocation),
    };
    sealed class ThreadExecutor(int threads) : IParallelExecutor
    {
        public void Execute(int count, Action<int> work) => Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = threads }, work);
    }
    sealed class MissingExecutor : IParallelExecutor { public void Execute(int count, Action<int> work) { } }
    sealed class WorkerExecutor : IParallelExecutor
    {
        public void Execute(int count, Action<int> work)
        {
            Check(count > 1);
            var tasks = new Task[count];
            for (int i = 0; i < count; i++) { int index = i; tasks[i] = Task.Run(() => work(index)); }
            Task.WaitAll(tasks);
        }
    }
    static void Check(bool condition) { if (!condition) throw new Exception("parallel assertion failed"); }
    static byte[] Snapshot(World world, WorldImageTypes types) { byte[] bytes = new byte[world.WorldImageSize(types)]; world.SaveWorldImage(types, bytes); return bytes; }
    static void Job(ParallelChunk<int> chunk)
    {
        for (int i = 0; i < chunk.Items.Length; i++)
        {
            var e = chunk.EntityAt(i);
            Check(chunk.IsAlive(e) && chunk.Has<int>(e));
            chunk.Items[i] += 7;
            chunk.Set(e, (long)chunk.Items[i]);
        }
        var pending = chunk.Create();
        chunk.Set(pending, 42);
    }
    // GH-21 AC-36, AC-40: compare final images except for process-local world identity.
    static void DeterministicMerge()
    {
        var types = new WorldImageTypes(WorldImageType.Create<int>("int"), WorldImageType.Create<long>("long"));
        IParallelExecutor[] executors = { SequentialParallelExecutor.Instance, new ThreadExecutor(2), new ThreadExecutor(4), new ThreadExecutor(8) };
        byte[]? expected = null;
        foreach (var executor in executors)
            for (int repetition = 0; repetition < 1000; repetition++)
            {
                using var world = new World(128, maxCapacity: 128);
                for (int i = 0; i < 64; i++) world.Spawn(i);
                world.ParallelEach<int>(Job, executor);
                var image = Snapshot(world, types);
                image.AsSpan(8, 4).Clear();
                var hash = System.Security.Cryptography.SHA256.HashData(image);
                if (expected == null) expected = hash;
                else Check(hash.AsSpan().SequenceEqual(expected));
            }
    }
    static void GuardedAccess()
    {
        using var world = new World(64); using var commands = world.CreateCommandBuffer(); using var scheduler = new Scheduler(world);
        for (int i = 0; i < 32; i++) world.Spawn(i);
        int owner = Environment.CurrentManagedThreadId;
        foreach (IParallelExecutor executor in new IParallelExecutor[] { SequentialParallelExecutor.Instance, new WorkerExecutor() })
            for (int repetition = 0; repetition < 1000; repetition++)
                world.ParallelEach<int>(chunk => {
                    if (executor is WorkerExecutor) Check(Environment.CurrentManagedThreadId != owner);
                    bool a = false, b = false, c = false, d = false;
                    try { _ = world.Count; } catch (InvalidOperationException) { a = true; }
                    try { _ = world.IsDisposed; } catch (InvalidOperationException) { b = true; }
                    try { commands.Create(); } catch (InvalidOperationException) { c = true; }
                    try { _ = scheduler.Count; } catch (InvalidOperationException) { d = true; }
                    Check(a && b && c && d);
                }, executor);
    }
    static void IncludedRead()
    {
        using var world = new World(16); var e = world.Spawn(1); world.Set(e, 5L);
        world.ParallelEach<int>(chunk => {
            bool rejected = false;
            try { chunk.TryGet(e, out int _); } catch (InvalidOperationException) { rejected = true; }
            Check(rejected && chunk.TryGet(e, out long value) && value == 5);
        });
    }
    static void FailureDiscard()
    {
        using var world = new World(16); var e = world.Spawn(1);
        try { world.ParallelEach<int>(chunk => { chunk.Set(e, 7L); throw new Exception("expected"); }); throw new Exception("failure not propagated"); }
        catch (Exception ex) when (ex.Message == "expected") { }
        Check(!world.Has<long>(e));
        world.ParallelEach<int>(chunk => chunk.Set(e, 9L));
        Check(world.Get<long>(e) == 9);
    }
    static void InvalidExecutor()
    {
        using var world = new World(16); world.Spawn(1);
        try { world.ParallelEach<int>(Job, new MissingExecutor()); throw new Exception("missing work accepted"); }
        catch (InvalidOperationException) { }
        Check(world.Count == 1);
    }
    static void NoOp(ParallelChunk<int> chunk) { if (chunk.Items.Length > 0) chunk.Items[0]++; }
    static void ZeroAllocation()
    {
        using var world = new World(16); world.Spawn(1);
        for (int i = 0; i < 100; i++) world.ParallelEach<int>(NoOp);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) world.ParallelEach<int>(NoOp);
        Check(GC.GetAllocatedBytesForCurrentThread() == before);
    }
}
