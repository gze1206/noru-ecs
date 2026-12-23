using Noru.Ecs;

static class ParallelTests
{
    public static (string, Action)[] All() => new (string, Action)[] {
        ("parallel-each-deterministic-merge", DeterministicMerge),
        ("parallel-each-world-access-rejected", GuardedAccess),
        ("parallel-each-included-read-rejected", IncludedRead),
        ("parallel-each-failure-discard", FailureDiscard),
        ("parallel-each-invalid-executor", InvalidExecutor),
        ("parallel-each-executor-boundaries", ExecutorBoundaries),
        ("parallel-each-row-boundaries", RowBoundaries),
        ("parallel-each-sequential-zero-allocation", ZeroAllocation),
    };
    sealed class ThreadExecutor(int threads) : IParallelExecutor
    {
        public void Execute(int count, Action<int> work) => Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = threads }, work);
    }
    sealed class BoundaryExecutor(int index, bool duplicate = false) : IParallelExecutor
    {
        public void Execute(int count, Action<int> work)
        {
            work(index < 0 ? index : index == int.MaxValue ? count : index);
            if (duplicate) work(index);
        }
    }
    sealed class EmptyExecutor : IParallelExecutor
    {
        public bool Called;
        public void Execute(int count, Action<int> work) { Check(count == 0); Called = true; }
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
    // GH-28 AC-1: 실행기별 월드 이미지 해시를 비교한다.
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
    // GH-28 AC-2: 순회 중 공개 연산을 거부한다.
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
    // GH-28 AC-5: 포함 타입의 읽기 조회를 거부한다.
    static void IncludedRead()
    {
        using var world = new World(16); var e = world.Spawn(1); world.Set(e, 5L);
        world.ParallelEach<int>(chunk => {
            bool rejected = false;
            try { chunk.TryGet(e, out int _); } catch (InvalidOperationException) { rejected = true; }
            Check(rejected && chunk.TryGet(e, out long value) && value == 5);
        });
    }
    // GH-28 AC-7: 기록은 버리고 직접 수정한 값은 유지한다.
    static void FailureDiscard()
    {
        using var world = new World(16); var e = world.Spawn(1);
        try { world.ParallelEach<int>(chunk => { chunk.Items[0] = 3; chunk.Set(e, 7L); throw new Exception("expected"); }); throw new Exception("failure not propagated"); }
        catch (Exception ex) when (ex.Message == "expected") { }
        Check(!world.Has<long>(e) && world.Get<int>(e) == 3);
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
    // GH-28 AC-6: 잘못된 실행기 호출은 명령을 남기지 않으며 이후 순회가 가능하다.
    static void ExecutorBoundaries()
    {
        foreach (var executor in new IParallelExecutor[] { new BoundaryExecutor(-1), new BoundaryExecutor(int.MaxValue), new BoundaryExecutor(0, true) })
        {
            using var world = new World(16); var e = world.Spawn(1);
            bool rejected = false;
            try { world.ParallelEach<int>(chunk => chunk.Set(e, 7L), executor); }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected && !world.Has<long>(e));
            world.ParallelEach<int>(chunk => chunk.Set(e, 9L));
            Check(world.Get<long>(e) == 9);
        }
        using var empty = new World(16);
        var emptyExecutor = new EmptyExecutor();
        empty.ParallelEach<int>(chunk => throw new Exception("unexpected job"), emptyExecutor);
        Check(emptyExecutor.Called);
    }
    // GH-28 AC-8: 첫 행과 마지막 행은 유효하고 경계 밖은 거부한다.
    static void RowBoundaries()
    {
        using var world = new World(16); var first = world.Spawn(1); var last = world.Spawn(2);
        int calls = 0;
        world.ParallelEach<int>(chunk => {
            calls++;
            Check(chunk.EntityAt(0) == first && chunk.EntityAt(chunk.Items.Length - 1) == last);
            bool negative = false, pastEnd = false;
            try { chunk.EntityAt(-1); } catch (ArgumentOutOfRangeException) { negative = true; }
            try { chunk.EntityAt(chunk.Items.Length); } catch (ArgumentOutOfRangeException) { pastEnd = true; }
            Check(negative && pastEnd);
        });
        Check(calls == 1);
    }
    static void NoOp(ParallelChunk<int> chunk) { if (chunk.Items.Length > 0) chunk.Items[0]++; }
    // GH-28 AC-4: 예열한 순차 순회의 할당을 확인한다.
    static void ZeroAllocation()
    {
        using var world = new World(16); world.Spawn(1);
        for (int i = 0; i < 100; i++) world.ParallelEach<int>(NoOp);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) world.ParallelEach<int>(NoOp);
        Check(GC.GetAllocatedBytesForCurrentThread() == before);
    }
}
