using Noru.Ecs;
if (args.Length == 1 && args[0] == "--world-image-hash")
{
    Console.WriteLine(WorldImageTests.Hash());
    return 0;
}
var tests = new (string, Action)[] {
    // GH-21 AC-39
    ("parallel-each-context-cannot-escape", () =>
    {
        var context = typeof(World).Assembly.GetType("Noru.Ecs.ParallelChunk`1");
        if (context == null || !context.IsByRefLike) throw new Exception("ParallelChunk<T> must be a ref struct");
    }),
    // GH-27 AC-1, GH-27 AC-2
    ("entity-layout-and-foreign-identical-slot", () =>
    {
        Check(System.Runtime.CompilerServices.Unsafe.SizeOf<Entity>() == 12);
        Check(System.Runtime.InteropServices.Marshal.OffsetOf<Entity>("<WorldId>k__BackingField").ToInt32() == 0);
        Check(System.Runtime.InteropServices.Marshal.OffsetOf<Entity>("<Index>k__BackingField").ToInt32() == 4);
        Check(System.Runtime.InteropServices.Marshal.OffsetOf<Entity>("<Generation>k__BackingField").ToInt32() == 8);
        using var first = new World(1);
        using var second = new World(1);
        var local = first.Create();
        var foreign = second.Create();
        Check(local.Index == foreign.Index && local.Generation == foreign.Generation);
        Check(first.IsAlive(local) && second.IsAlive(foreign));
        Check(!first.IsAlive(foreign) && !second.IsAlive(local));
        Check(!first.IsAlive(default));
        Check(first.Destroy(local));
        Check(!first.IsAlive(local));
    }),
    // GH-21 AC-21, GH-21 AC-22
    ("entity-size-and-handle-isolation", () =>
    {
        int size = System.Runtime.CompilerServices.Unsafe.SizeOf<Entity>();
        if (size != 12) throw new Exception($"Expected Entity size 12, got {size}");
        using var world = new World(2);
        using var other = new World(2);
        var stale = world.Create();
        Check(world.Destroy(stale));
        var fresh = world.Create();
        Check(!world.IsAlive(default) && !world.IsAlive(stale) && !world.IsAlive(other.Create()) && world.IsAlive(fresh));
    }),
    // GH-21 AC-21, GH-21 AC-22; GH-27 AC-3, GH-27 AC-4, GH-27 AC-5
    ("handle-identity-allocation", () =>
    {
        int tokenSize = System.Runtime.CompilerServices.Unsafe.SizeOf<PendingEntity>();
        if (tokenSize != 16) throw new Exception($"Expected PendingEntity size 16, got {tokenSize}");
        long counter = 0;
        var ids = new int[1000];
        Parallel.For(0, ids.Length, i => ids[i] = World.AllocateIdentity(ref counter));
        Check(ids.All(id => id != 0) && ids.Distinct().Count() == ids.Length);
        counter = uint.MaxValue - 1L;
        Check(World.AllocateIdentity(ref counter) == -1);
        Throws<InvalidOperationException>(() => World.AllocateIdentity(ref counter));
        using var world = new World(1);
        using var first = world.CreateCommandBuffer();
        using var second = world.CreateCommandBuffer();
        var a = first.Create(); var b = second.Create();
        Check(a.BufferId != 0 && b.BufferId != 0 && a.BufferId != b.BufferId);
        Throws<ArgumentException>(() => second.Set(a, 1));
    }),
    // GH-21 AC-15, GH-21 AC-16
    ("command-buffer-value-references-released", () =>
    {
        using var world = new World(1);
        using var buffer = world.CreateCommandBuffer();
        var clear = PlantDeferred(buffer, default);
        buffer.Clear();
        Check(Collected(clear));
        var flush = PlantDeferred(buffer, default);
        Check(buffer.Flush().Skipped == 1);
        Check(Collected(flush));
        var dispose = PlantDeferred(buffer, default);
        buffer.Dispose();
        Check(Collected(dispose));
    }),
    // GH-21 AC-7, GH-21 AC-8
    ("slot-restored-after-oom-spawn", () =>
    {
        foreach (bool deferred in new[] { false, true })
        {
            using var world = new World(16, maxCapacity:16);
            using var buffer = world.CreateCommandBuffer();
            if (deferred) buffer.Spawn(1);
            Chunk.BeforeAllocationForTest = () => throw new OutOfMemoryException("injected");
            try { Throws<OutOfMemoryException>(() => { if (deferred) buffer.Flush(); else world.Spawn(1); }); }
            finally { Chunk.BeforeAllocationForTest = null; }
            Check(world.Count == 0);
            for (int i = 0; i < world.Capacity; i++) world.Create();
            Check(world.Count == world.Capacity);
        }
    }),
    // GH-21 AC-15, GH-21 AC-16
    ("allocation-budget-command-buffer-all-zero", () =>
    {
        using var world = new World(8, maxCapacity:8);
        using var buffer = world.CreateCommandBuffer();
        var entity = world.Create();
        void Cycle()
        {
            var a = buffer.Create();
            var b = buffer.Spawn(1, 2f);
            buffer.Set(entity, 3);
            buffer.Set(a, 4);
            buffer.Remove<int>(entity);
            buffer.Remove<int>(a);
            buffer.Destroy(a);
            buffer.Destroy(b);
            buffer.Flush();
        }
        for (int i = 0; i < 100; i++) Cycle();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) Cycle();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        if (allocated != 0) throw new Exception($"Expected 0 bytes, got {allocated} bytes");
    }),
    // GH-21 AC-17
    ("allocation-budget-scheduler-commands-zero", () =>
    {
        using var world = new World(1);
        using var scheduler = new Scheduler(world);
        var entity = world.Create();
        world.Set(entity, 0);
        scheduler.Add(context => { for (int i = 0; i < 100; i++) context.Commands.Set(entity, i); });
        for (int i = 0; i < 100; i++) scheduler.Update(0);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) scheduler.Update(0);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        if (allocated != 0) throw new Exception($"Expected 0 bytes, got {allocated} bytes");
    }),
    // GH-21 AC-15
    ("allocation-budget-command-buffer-set-zero", () =>
    {
        using var world = new World(1);
        using var buffer = world.CreateCommandBuffer();
        var entity = world.Create();
        for (int i = 0; i < 100; i++) { buffer.Set(entity, i); buffer.Clear(); }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) { buffer.Set(entity, i); buffer.Clear(); }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        if (allocated != 0) throw new Exception($"Expected 0 bytes, got {allocated} bytes");
    }),
    // GH-21 AC-11, GH-21 AC-12
    ("owner-thread-transfer", () =>
    {
        using var world = new World();
        using var buffer = world.CreateCommandBuffer();
        using var scheduler = new Scheduler(world);
        var transfer = typeof(World).GetMethod("TransferOwnership", new[] { typeof(int) });
        Check(transfer != null);
        int owner = Environment.CurrentManagedThreadId, target = 0;
        Exception? failure = null;
        using var ready = new ManualResetEventSlim();
        using var start = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            target = Environment.CurrentManagedThreadId;
            ready.Set(); start.Wait();
            try { _ = world.Count; _ = buffer.Count; _ = scheduler.Count; transfer!.Invoke(world, new object[] { owner }); }
            catch (Exception ex) { failure = ex; }
        });
        thread.Start(); ready.Wait();
        transfer!.Invoke(world, new object[] { target });
        Throws<InvalidOperationException>(() => _ = world.Count);
        start.Set(); thread.Join();
        Check(failure == null && world.Count == 0);
    }),
    // GH-21 AC-11, GH-21 AC-12, GH-25 AC-1, GH-25 AC-2
    ("owner-thread-rejects-foreign-readers", () =>
    {
        using var world = new World(4);
        using var buffer = world.CreateCommandBuffer();
        using var scheduler = new Scheduler(world);
        var entity = world.Create();
        world.Set(entity, 1);
        world.SetResource("preserved");
        world.SetResource(19);
        world.SendEvent(17);
        world.AdvanceEvents();
        world.SendEvent(23);
        var pending = buffer.Create();
        buffer.Set(pending, 91);
        var each1 = world.Each<int>();
        var each2 = world.Each<int, float>();
        var each3 = world.Each<int, float, long>();
        var each4 = world.Each<int, float, long, double>();
        var system = new Recorder("owner-check", null, _ => { });
        var imageTypes = new WorldImageTypes(WorldImageType.Create<int>("int"));
        var image = new byte[world.WorldImageSize(imageTypes)];
        world.SaveWorldImage(imageTypes, image);
        var destination = new Entity[4];
        int ownerThread = Environment.CurrentManagedThreadId;
        int count = world.Count;
        int commandCount = buffer.Count, systemCount = scheduler.Count;
        var version = typeof(World).GetField("structureVersion", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        int beforeVersion = (int)version.GetValue(world)!;
        int rejected = 0;
        Action[] operations = {
            () => _ = world.Count, () => _ = world.Capacity, () => _ = world.IsDisposed, () => _ = world.IsAlive(default),
            () => world.TransferOwnership(ownerThread), () => world.CreateCommandBuffer(),
            () => world.Create(), () => world.Spawn(1), () => world.Destroy(entity), () => world.Set(entity, 2),
            () => world.Spawn(1, 2), () => world.Spawn(1, 2, 3), () => world.Spawn(1, 2, 3, 4),
            () => world.Spawn(1, 2, 3, 4, 5), () => world.Spawn(1, 2, 3, 4, 5, 6),
            () => world.Spawn(1, 2, 3, 4, 5, 6, 7), () => world.Spawn(1, 2, 3, 4, 5, 6, 7, 8),
            () => _ = world.Get<int>(entity), () => _ = world.TryGet<int>(entity, out _), () => _ = world.Has<int>(entity),
            () => world.Remove<int>(entity), () => world.Query<int>(), () => world.CopyQuery<int>(new Entity[4]),
            () => world.Query<int, float>(), () => world.Query<int, float, long>(), () => world.Query<int, float, long, double>(),
            () => world.QueryWithout<int, float>(), () => world.QueryWithout<int, float, long>(), () => world.QueryEntities(),
            () => world.CopyQuery<int, float>(destination), () => world.CopyQuery<int, float, long>(destination),
            () => world.CopyQuery<int, float, long, double>(destination), () => world.CopyQueryWithout<int, float>(destination),
            () => world.CopyQueryWithout<int, float, long>(destination), () => world.CopyEntities(destination),
            () => world.Each<int, float>(), () => world.Each<int, float, long>(), () => world.Each<int, float, long, double>(),
            () => world.EachWithout<int, float>(), () => world.EachWithout<int, float, long>(),
            () => world.Each<int>(),
            () => each1.GetEnumerator(), () => each1.Chunks(), () => each2.GetEnumerator(), () => each2.Chunks(),
            () => each3.GetEnumerator(), () => each3.Chunks(), () => each4.GetEnumerator(), () => each4.Chunks(),
            () => world.SendEvent(1), () => world.AdvanceEvents(),
            () => _ = world.ReadEvents<int>().Length,
            () => world.SetResource(1), () => _ = world.TryGetResource<int>(out _), () => world.RemoveResource<int>(),
            () => world.WorldImageSize(imageTypes), () => world.SaveWorldImage(imageTypes, image),
            () => world.SaveWorldImage(imageTypes, image.AsSpan()), () => world.RestoreWorldImage(imageTypes, image),
            () => world.RestoreWorldImage(imageTypes, image.AsSpan()), () => world.ConvertWorldImageEntity(entity),
            () => world.ParallelEach<int>(_ => { }),
            () => world.Dispose(),
            () => _ = buffer.Count, () => buffer.Create(), () => buffer.Clear(), () => buffer.Dispose(),
            () => buffer.Resolve(pending), () => buffer.Remove<int>(entity), () => buffer.Destroy(entity),
            () => buffer.Spawn(1), () => buffer.Spawn(1, 2), () => buffer.Spawn(1, 2, 3), () => buffer.Spawn(1, 2, 3, 4),
            () => buffer.Spawn(1, 2, 3, 4, 5), () => buffer.Spawn(1, 2, 3, 4, 5, 6),
            () => buffer.Spawn(1, 2, 3, 4, 5, 6, 7), () => buffer.Spawn(1, 2, 3, 4, 5, 6, 7, 8),
            () => buffer.Set(entity, 1), () => buffer.Set(pending, 1), () => buffer.Remove<int>(pending),
            () => buffer.Destroy(pending), () => buffer.Flush(),
            () => _ = scheduler.Count, () => scheduler.Update(0), () => scheduler.Add(_ => { }), () => scheduler.Add(system),
            () => new Scheduler(world), () => scheduler.Dispose()
        };
        var commandsField = typeof(CommandBuffer).GetField("commands", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var valueMethod = typeof(CommandBuffer).GetMethod("Value", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.MakeGenericMethod(typeof(int));
        var eventsField = typeof(World).GetField("events", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        int[] PendingEvents()
        {
            var queues = (System.Collections.IDictionary)eventsField.GetValue(world)!;
            var queue = queues[typeof(int)]!;
            var write = queue.GetType().GetField("Write", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
            return ((EventBuffer<int>)write.GetValue(queue)!).AsSpan().ToArray();
        }
        object[] Commands() => ((System.Collections.IEnumerable)commandsField.GetValue(buffer)!).Cast<object>().ToArray();
        byte[] Snapshot()
        {
            var bytes = new byte[world.WorldImageSize(imageTypes)];
            world.SaveWorldImage(imageTypes, bytes);
            return bytes;
        }
        // 각 호출을 별도로 관찰해 서로 상쇄되는 상태 변경을 놓치지 않는다.
        foreach (var operation in operations)
        {
            var beforeImage = Snapshot();
            var beforeCommands = Commands();
            var beforeDestination = (Entity[])destination.Clone();
            var beforeInput = (byte[])image.Clone();
            int beforeCount = world.Count, beforeStructure = (int)version.GetValue(world)!;
            int beforeBuffer = buffer.Count, beforeSystems = scheduler.Count;
            var beforeToken = buffer.Resolve(pending);
            var beforeValue = valueMethod.Invoke(buffer, new object[] { 0 });
            var beforeEvents = world.ReadEvents<int>().ToArray();
            var beforePendingEvents = PendingEvents();
            Check(world.TryGetResource<string>(out var beforeResource));
            Check(world.TryGetResource<int>(out var beforeIntResource));
            Exception? error = null;
            var observer = new Thread(() => { try { operation(); } catch (Exception ex) { error = ex; } });
            observer.Start(); observer.Join();
            Check(error is InvalidOperationException);
            Check(world.Count == beforeCount && (int)version.GetValue(world)! == beforeStructure);
            Check(buffer.Count == beforeBuffer && scheduler.Count == beforeSystems && buffer.Resolve(pending) == beforeToken);
            Check(Equals(valueMethod.Invoke(buffer, new object[] { 0 }), beforeValue));
            Check(Commands().SequenceEqual(beforeCommands) && Snapshot().SequenceEqual(beforeImage));
            Check(destination.SequenceEqual(beforeDestination) && image.SequenceEqual(beforeInput));
            Check(world.ReadEvents<int>().SequenceEqual(beforeEvents));
            Check(PendingEvents().SequenceEqual(beforePendingEvents));
            Check(world.TryGetResource<string>(out var afterResource) && afterResource == beforeResource);
            Check(world.TryGetResource<int>(out var afterIntResource) && afterIntResource == beforeIntResource);
        }
        using var start = new Barrier(8);
        var threads = Enumerable.Range(0, 8).Select(_ => new Thread(() =>
        {
            start.SignalAndWait();
            for (int i = 0; i < 1000; i++)
                foreach (var operation in operations)
                    try { operation(); } catch (InvalidOperationException) { Interlocked.Increment(ref rejected); }
        })).ToArray();
        foreach (var thread in threads) thread.Start();
        foreach (var thread in threads) thread.Join();
        Check(rejected == 8 * 1000 * operations.Length);
        Check(world.Count == count && (int)version.GetValue(world)! == beforeVersion);
        Check(buffer.Count == commandCount && scheduler.Count == systemCount && world.Get<int>(entity) == 1);
        Check(destination.All(e => e == default));
        Check(buffer.Flush().Applied == 2 && world.Get<int>(buffer.Resolve(pending)!.Value) == 91);
    }),
    // GH-21 AC-9
    ("readme-package-targets-match-project",() =>
    {
        var root = RepositoryRoot();
        var project = System.Xml.Linq.XDocument.Load(Path.Combine(root, "src/Noru.Ecs/Noru.Ecs.csproj"));
        var targets = project.Descendants("TargetFrameworks").First(e => e.Attribute("Condition") == null).Value.Split(';');
        var readme = File.ReadAllText(Path.Combine(root, "README.md"));
        Check(readme.Contains("패키지 대상 프레임워크: " + string.Join(", ", targets.Select(t => $"`{t}`")) + "."));
    }),
    // GH-21 AC-10
    ("readme-unity-distribution",() =>
    {
        var readme = File.ReadAllText(Path.Combine(RepositoryRoot(), "README.md"));
        Check(readme.Contains("Unity에서는 패키지 또는 DLL 참조만 지원한다."));
        Check(readme.Contains("C# 9 제한으로 소스 포함은 지원하지 않는다."));
    }),
    // GH-21 AC-7, GH-21 AC-8
    ("slot-restored-after-oom-create",() =>
    {
        using var world = new World(16, maxCapacity:16);
        int before = world.Count;
        Chunk.BeforeAllocationForTest = () => throw new OutOfMemoryException("injected");
        try { Throws<OutOfMemoryException>(() => world.Create()); }
        finally { Chunk.BeforeAllocationForTest = null; }
        Check(world.Count == before);
        int remaining = world.Capacity - world.Count;
        for (int i = 0; i < remaining; i++) world.Create();
        Check(world.Count == world.Capacity);
    }),
    // GH-21 AC-6
    ("reject-message-distinguishes-handles",() =>
    {
        using var world = new World(4);
        using var other = new World(1);
        var stale = world.Create();
        Check(world.Destroy(stale));
        var current = world.Create();
        Entity[] invalid = { other.Create(), stale, new(current.WorldId, 99, current.Generation), default };
        string Message(Entity e, bool set)
        {
            try { if (set) world.Set(e, 1); else _ = world.Get<int>(e); }
            catch (ArgumentException ex) { return ex.Message; }
            throw new Exception("Expected ArgumentException");
        }
        Check(invalid.Select(e => Message(e, true)).Distinct().Count() == 4);
        Check(invalid.Select(e => Message(e, false)).Distinct().Count() == 4);
    }),
    // GH-21 AC-5
    ("world-disposed-flag",() =>
    {
        var property = typeof(World).GetProperty("IsDisposed");
        Check(property != null && property.PropertyType == typeof(bool));
        var world = new World();
        Check((bool)property!.GetValue(world)! == false);
        world.Dispose();
        Check((bool)property.GetValue(world)! == true);
    }),
    // GH-23 AC-7
    // GH-23 AC-8
    // GH-23 AC-9
    ("allocation-budget-set-resource", () =>
    {
        using var world = new World(1);
        world.SetResource(1);
        for (int i = 0; i < 100; i++) world.SetResource(i);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) world.SetResource(i);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        AllocationBudgets.Check("set-resource-struct", allocated, 0);
    }),
    // GH-23 AC-8
    ("allocation-budget-rejects-excess", () =>
    {
        AllocationBudgets.Check("test-within-budget", 0, 0);
        Throws<InvalidOperationException>(() => AllocationBudgets.Check("test-over-budget", 1, 0));
        Throws<InvalidOperationException>(() => AllocationBudgets.Check("set-resource-struct", 24001, 0));
        Throws<InvalidOperationException>(() => AllocationBudgets.Check("set-resource-struct", 0, 0));
    }),
    // GH-23 AC-9
    ("allocation-budget-known-excess-matches-contract", () =>
    {
        string path = Path.Combine(RepositoryRoot(), "bench/measurement-contract.json");
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        var entries = json.RootElement.GetProperty("known_allocation_excess_caps_bytes_per_1000");
        Check(entries.EnumerateObject().Count() == AllocationBudgets.KnownExcess.Count);
        foreach (var entry in entries.EnumerateObject())
            Check(AllocationBudgets.KnownExcess.TryGetValue(entry.Name, out long cap) && cap == entry.Value.GetInt64());
    }),
    ("copy-query-and-intersection",() =>
    {
        using var w = new World(4);
        var a=w.Create(); var b=w.Create(); var c=w.Create();
        w.Set(a,1); w.Set(b,2); w.Set(c,3);
        w.Set(b,2f); w.Set(c,3f);
        Check(w.Query<int,float>().SequenceEqual(new[]{b,c}));
        Check(w.Query<int,int>().SequenceEqual(w.Query<int>()));
        Check(w.Query<int,double>().Length==0);
        Check(w.CopyQuery<int>(Span<Entity>.Empty)==3);
        var buffer=new Entity[4]; buffer[3]=a;
        Check(w.CopyQuery<int>(buffer.AsSpan(0,1))==3&&buffer[0]==a&&buffer[1]==default);
        Check(w.CopyQuery<int>(buffer)==3&&buffer[2]==c&&buffer[3]==a);
        Check(w.Remove<float>(b)&&w.Query<int,float>().SequenceEqual(new[]{c}));
        Check(w.Destroy(a)); var reused=w.Create(); w.Set(reused,9);
        Check(w.CopyQuery<int>(buffer)==3&&buffer[0]==reused&&!w.IsAlive(a));
        Check(w.CopyQuery<double>(buffer)==0&&buffer[0]==reused);
        for(int i=0;i<100;i++) w.CopyQuery<int>(buffer);
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<1000;i++) w.CopyQuery<int>(buffer);
        Check(GC.GetAllocatedBytesForCurrentThread()==before);
        w.Dispose();
        Throws<ObjectDisposedException>(()=>w.CopyQuery<int>(buffer));
        Throws<ObjectDisposedException>(()=>w.Query<int,float>());
    }),
    ("capacity",() =>
    {
        Throws<ArgumentOutOfRangeException>(()=>new World(0));
        Throws<ArgumentOutOfRangeException>(()=>new World(-1));
        Throws<ArgumentOutOfRangeException>(()=>new World(int.MaxValue));
        Throws<ArgumentOutOfRangeException>(()=>new World(1,0));
        using var w=new World(1, maxCapacity:1);
        w.Create();
        Throws<InvalidOperationException>(()=>w.Create());
    }),
    ("capacity-growth",() =>
    {
        Throws<ArgumentOutOfRangeException>(()=>new World(4, maxCapacity:3));
        Throws<ArgumentOutOfRangeException>(()=>new World(1, maxCapacity:0));
        Throws<ArgumentOutOfRangeException>(()=>new World(1, maxCapacity:1_000_001));
        using(var defaults=new World()) Check(defaults.Capacity==1024);
        using(var biggest=new World(1_000_000, maxCapacity:1_000_000)) Check(biggest.Capacity==1_000_000);
        using var w=new World(2, maxCapacity:5);
        Check(w.Capacity==2);
        var a=w.Create(); var b=w.Create();
        w.Set(a,1); w.Set(b,2); w.Set(a,new Named{Name="a",Payload="keep"});
        ref int ra=ref w.Get<int>(a);
        // 빈 슬롯이 없을 때 Create가 두 배로 성장한다. 기존 핸들·값·ref는 그대로 유효하다.
        var c=w.Create();
        Check(w.Capacity==4&&w.IsAlive(a)&&w.IsAlive(b)&&w.IsAlive(c)&&c.Generation==1);
        ra=11;
        Check(w.Get<int>(a)==11&&w.Get<int>(b)==2&&!w.Has<int>(c)&&w.TryGet<Named>(a,out var n)&&n.Payload is "keep");
        w.Set(c,3); w.Set(c,3.0);
        Check(w.Query<int>().SequenceEqual(new[]{a,b,c})&&w.Query<double>().SequenceEqual(new[]{c}));
        var d=w.Create();
        Check(w.Capacity==4);
        var e=w.Create();
        Check(w.Capacity==5&&w.Count==5);     // 최대 한도에서 멈춘다
        w.Set(e,5);
        // 최대 한도에서 빈 슬롯이 없으면 InvalidOperationException이며 상태는 그대로다.
        Throws<InvalidOperationException>(()=>w.Create());
        Check(w.Capacity==5&&w.Count==5&&w.QueryEntities().SequenceEqual(new[]{a,b,c,d,e}));
        Check(w.Destroy(b));
        var reused=w.Create();
        Check(reused.Index==b.Index&&w.Capacity==5&&!w.Has<int>(reused));
        // CommandBuffer.Flush의 Create도 같은 규칙으로 성장한다.
        using var g=new World(1);
        using var q=g.CreateCommandBuffer();
        var first=g.Create(); g.Set(first,0);
        ref int r0=ref g.Get<int>(first);
        var tokens=new List<PendingEntity>();
        for(int i=0;i<3;i++){ var t=q.Create(); q.Set(t,i+1); tokens.Add(t); }
        Check(q.Flush()==new FlushReport(6,0)&&g.Count==4&&g.Capacity==4);
        r0=42;
        Check(g.Get<int>(first)==42&&tokens.Select(t=>g.Get<int>(q.Resolve(t)!.Value)).SequenceEqual(new[]{1,2,3}));
        // 여러 번 성장해도 첫 엔티티 ref가 유효하다.
        using var big=new World(1);
        var root=big.Create(); big.Set(root,new Named{Name="root",Hp=1});
        ref var rootRef=ref big.Get<Named>(root);
        var all=new List<Entity>{root};
        for(int i=1;i<3000;i++){ var x=big.Create(); big.Set(x,new Named{Hp=i}); all.Add(x); }
        rootRef.Hp=-7;
        Check(big.Capacity==4096&&big.Count==3000&&big.Get<Named>(root).Hp==-7&&big.Get<Named>(root).Name=="root");
        Check(all.Skip(1).All(x=>big.Get<Named>(x).Hp==all.IndexOf(x)));
        Check(big.Query<Named>().Length==3000);
        // 은퇴 슬롯은 재사용하지 않고, 남은 슬롯이 없으면 성장한다.
        using var r=new World(1,1,maxCapacity:2);
        Check(r.Destroy(r.Create()));
        var second=r.Create();
        Check(r.Capacity==2&&second.Generation==1&&r.Destroy(second));
        Throws<InvalidOperationException>(()=>r.Create());
        Check(r.Count==0&&r.Capacity==2);
        w.Dispose();
        Throws<ObjectDisposedException>(()=>{_=w.Capacity;});
    }),
    ("identity-reuse-cross-world",() =>
    {
        using var a=new World(2);
        using var b=new World(2);
        var e=a.Create();
        var survivor=a.Create();
        Check(a.Count==2 && a.IsAlive(e));
        Check(!b.IsAlive(e)&&!b.Destroy(e)&&!b.Remove<int>(e));
        Throws<ArgumentException>(()=>b.Set(e,1));
        Check(a.Destroy(e));
        var replacement=a.Create();
        Check(replacement.Index==e.Index&&replacement.Generation!=e.Generation);
        Check(!a.IsAlive(e)&&a.IsAlive(replacement)&&a.IsAlive(survivor));
        Check(!a.Destroy(e));
        Check(a.Count==2);
    }),
    ("retirement",() =>
    {
        using var w=new World(1,2,maxCapacity:1);
        var old=w.Create();
        Check(w.Destroy(old));
        var last=w.Create();
        Check(last.Generation==2);
        Check(w.Destroy(last));
        Check(w.Count==0&&!w.IsAlive(old)&&!w.IsAlive(last));
        Throws<InvalidOperationException>(()=>w.Create());
    }),
    ("components-snapshot-order",() =>
    {
        using var w=new World(3);
        var a=w.Create();
        var b=w.Create();
        var c=w.Create();
        w.Set(c,3);
        w.Set(a,1);
        w.Set(b,2);
        w.Set(a,10);
        Check(w.TryGet<int>(a,out var x)&&x==10);
        Check(!w.TryGet<float>(a,out _));
        var snapshot=w.Query<int>();
        Check(snapshot.SequenceEqual(new[]{a,b,c}));
        Check(w.Remove<int>(b)&&!w.Remove<int>(b));
        Check(w.Destroy(a));
        var fresh=w.Create();
        Check(!w.TryGet<int>(fresh,out _));
        w.Set(fresh,4);
        Check(snapshot.SequenceEqual(new[]{a,b,c})&&!w.IsAlive(snapshot[0]));
        Check(w.Query<int>().SequenceEqual(new[]{fresh,c}));
    }),
    ("invalid",() =>
    {
        using var w=new World();
        var valid=w.Create();
        foreach(var e in new[]{default(Entity),valid with {Index=-1},valid with {Index=int.MaxValue},valid with {Generation=0}}) { Check(!w.IsAlive(e)&&!w.Destroy(e)&&!w.Remove<int>(e)&&!w.TryGet<int>(e,out _));
        Throws<ArgumentException>(()=>w.Set(e,1));
        } } ),
    ("deferred-fifo",() =>
    {
        using var w=new World(2);
        using var foreign=new World();
        using var q=w.CreateCommandBuffer();
        var e=w.Create();
        var other=foreign.Create();
        q.Set(e,1);
        q.Remove<int>(e);
        q.Set(e,2);
        Check(q.Count==3&&!w.TryGet<int>(e,out _));
        Check(q.Flush()==new FlushReport(3,0));
        Check(w.TryGet<int>(e,out var x)&&x==2);
        q.Destroy(e);
        q.Set(e,3);
        q.Destroy(e);
        q.Set(other,4);
        q.Remove<int>(other);
        q.Destroy(other);
        Check(q.Flush()==new FlushReport(1,5));
        var replacement=w.Create();
        Check(!w.TryGet<int>(replacement,out _));
        Check(q.Count==0&&q.Flush()==new FlushReport(0,0));
    }),
    ("independent-clear",() =>
    {
        using var w=new World();
        using var a=w.CreateCommandBuffer();
        using var b=w.CreateCommandBuffer();
        var e=w.Create();
        a.Set(e,1);
        int value=2;
        b.Set(e,value);
        value=9;
        a.Clear();
        Check(a.Count==0&&b.Count==1);
        Check(a.Flush()==new FlushReport(0,0));
        Check(b.Flush()==new FlushReport(1,0));
        Check(w.TryGet<int>(e,out var x)&&x==2);
        a.Remove<float>(e);
        Check(a.Flush()==new FlushReport(0,1));
    }),
    ("stale-queued-reuse",() =>
    {
        using var w=new World(2);
        using var q=w.CreateCommandBuffer();
        var e=w.Create();
        var survivor=w.Create();
        q.Set(e,7);
        q.Remove<int>(e);
        q.Destroy(e);
        w.Destroy(e);
        var replacement=w.Create();
        w.Set(replacement,11);
        w.Set(survivor,22);
        Check(q.Flush()==new FlushReport(0,3));
        Check(w.TryGet<int>(replacement,out var a)&&a==11);
        Check(w.TryGet<int>(survivor,out var b)&&b==22);
        Check(w.Count==2);
    }),
    ("disposed",() =>
    {
        var w=new World();
        var e=w.Create();
        var q=w.CreateCommandBuffer();
        q.Dispose();
        q.Dispose();
        Throws<ObjectDisposedException>(()=>q.Set(e,1));
        Throws<ObjectDisposedException>(()=>q.Remove<int>(e));
        Throws<ObjectDisposedException>(()=>q.Destroy(e));
        Throws<ObjectDisposedException>(()=>q.Clear());
        Throws<ObjectDisposedException>(()=>q.Flush());
        Throws<ObjectDisposedException>(()=>{_=q.Count;});
        var live=w.CreateCommandBuffer();
        w.Dispose();
        w.Dispose();
        Throws<ObjectDisposedException>(()=>w.Create());
        Throws<ObjectDisposedException>(()=>w.IsAlive(e));
        Throws<ObjectDisposedException>(()=>w.Destroy(e));
        Throws<ObjectDisposedException>(()=>w.Set(e,1));
        Throws<ObjectDisposedException>(()=>w.Remove<int>(e));
        Throws<ObjectDisposedException>(()=>w.TryGet<int>(e,out _));
        Throws<ObjectDisposedException>(()=>w.Query<int>());
        Throws<ObjectDisposedException>(()=>w.CreateCommandBuffer());
        Throws<ObjectDisposedException>(()=>{_=w.Count;});
        Throws<ObjectDisposedException>(()=>live.Flush());
        Throws<ObjectDisposedException>(()=>live.Clear());
        Throws<ObjectDisposedException>(()=>live.Set(e,1));
        Throws<ObjectDisposedException>(()=>live.Remove<int>(e));
        Throws<ObjectDisposedException>(()=>live.Destroy(e));
        Throws<ObjectDisposedException>(()=>{_=live.Count;});
        live.Dispose();
    }),
    ("has",() =>
    {
        using var w=new World(2);
        using var foreign=new World(2);
        var e=w.Create();
        var other=foreign.Create();
        Check(!w.Has<int>(e));
        w.Set(e,1);
        foreign.Set(other,1);
        Check(w.Has<int>(e)&&!w.Has<float>(e));
        Check(!w.Has<int>(other)&&!foreign.Has<int>(e));
        foreach(var bad in new[]{default(Entity),e with {Index=-1},e with {Index=int.MaxValue},e with {Generation=0}}) Check(!w.Has<int>(bad));
        Check(w.Remove<int>(e)&&!w.Has<int>(e));
        w.Set(e,2);
        Check(w.Destroy(e)&&!w.Has<int>(e));
        var reused=w.Create();
        Check(reused.Index==e.Index&&!w.Has<int>(reused)&&!w.Has<int>(e));
        w.Dispose();
        Throws<ObjectDisposedException>(()=>w.Has<int>(reused));
    }),
    ("ref-get",() =>
    {
        using var w=new World(3);
        using var foreign=new World(3);
        var e=w.Create();
        var other=foreign.Create();
        foreign.Set(other,5);
        w.Set(e,1);
        ref int r=ref w.Get<int>(e);
        r+=41;
        Check(w.TryGet<int>(e,out var x)&&x==42);
        w.Get<int>(e)++;
        Check(w.TryGet<int>(e,out x)&&x==43);
        // 구조 변경이 아닌 동작(엔티티 생성·선언형 생성, 이미 있는 타입 덮어쓰기)은 기존 ref를 끊지 않는다(성장은 capacity-growth에서 확인).
        var late=w.Create();
        w.Set(e,5); w.Spawn(3);
        r=100;
        Check(w.TryGet<int>(e,out x)&&x==100);
        // 새 타입 추가(같은 엔티티든 다른 엔티티든)는 구조 변경이라 ref를 끊을 수 있다(아키타입 이동). 계약: 다시 Get하면 값이 보존돼 있다.
        w.Set(late,7); w.Set(late,1f); w.Set(e,2.0);
        Check(w.TryGet<int>(e,out x)&&x==100&&w.TryGet<int>(late,out var y)&&y==7&&w.Get<double>(e)==2.0&&w.Get<float>(late)==1f);
        r=ref w.Get<int>(e);
        r=101;
        Check(w.TryGet<int>(e,out x)&&x==101);
        Throws<KeyNotFoundException>(()=>w.Get<float>(e));
        Throws<KeyNotFoundException>(()=>w.Get<short>(e));
        Throws<ArgumentException>(()=>w.Get<int>(other));
        Check(foreign.TryGet<int>(other,out var z)&&z==5);
        foreach(var bad in new[]{default(Entity),e with {Index=-1},e with {Index=int.MaxValue},e with {Generation=0}}) Throws<ArgumentException>(()=>w.Get<int>(bad));
        Check(w.Remove<int>(e));
        Throws<KeyNotFoundException>(()=>w.Get<int>(e));
        Check(w.Destroy(e));
        Throws<ArgumentException>(()=>w.Get<int>(e));
        var reused=w.Create();
        w.Set(reused,9);
        Throws<ArgumentException>(()=>w.Get<int>(e));
        Check(w.TryGet<int>(reused,out x)&&x==9);
        for(int i=0;i<100;i++) w.Get<int>(late)++;
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<1000;i++) w.Get<int>(late)++;
        Check(GC.GetAllocatedBytesForCurrentThread()==before);
        Check(w.TryGet<int>(late,out x)&&x==1107);
        w.Dispose();
        Throws<ObjectDisposedException>(()=>w.Get<int>(late));
    }),
    ("multi-copy-query",() =>
    {
        using var w=new World(5);
        var a=w.Create(); var b=w.Create(); var c=w.Create(); var d=w.Create();
        w.Set(a,1); w.Set(b,2); w.Set(c,3); w.Set(d,4);
        w.Set(b,2f); w.Set(c,3f); w.Set(d,4f);
        w.Set(c,3.0); w.Set(d,4.0); w.Set(a,1.0);
        var buffer=new Entity[4]; buffer[3]=a;
        Check(w.CopyQuery<int,float>(Span<Entity>.Empty)==3);
        Check(w.CopyQuery<int,float>(buffer.AsSpan(0,1))==3&&buffer[0]==b&&buffer[1]==default);
        Check(w.CopyQuery<int,float>(buffer)==3&&buffer[0]==b&&buffer[1]==c&&buffer[2]==d&&buffer[3]==a);
        Check(w.CopyQuery<int,int>(Span<Entity>.Empty)==w.CopyQuery<int>(Span<Entity>.Empty));
        Check(w.CopyQuery<int,short>(buffer)==0&&buffer[0]==b);
        Check(w.Query<int,float,double>().SequenceEqual(new[]{c,d}));
        Check(w.Query<int,int,int>().SequenceEqual(w.Query<int>()));
        Check(w.Query<int,float,float>().SequenceEqual(w.Query<int,float>()));
        Check(w.Query<int,float,short>().Length==0);
        Check(w.CopyQuery<int,float,double>(buffer.AsSpan(0,1))==2&&buffer[0]==c&&buffer[1]==c);
        Check(w.CopyQuery<int,float,double>(buffer)==2&&buffer[0]==c&&buffer[1]==d&&buffer[2]==d);
        Check(w.CopyQuery<int,float,short>(buffer)==0&&buffer[0]==c);
        Check(w.Destroy(c)); var reused=w.Create(); w.Set(reused,9); w.Set(reused,9f); w.Set(reused,9.0);
        Check(w.CopyQuery<int,float,double>(buffer)==2&&buffer[0]==reused&&buffer[1]==d&&!w.IsAlive(c));
        Check(w.CopyQuery<int,float>(buffer)==3&&buffer[1]==reused);
        for(int i=0;i<100;i++){ w.CopyQuery<int,float>(buffer); w.CopyQuery<int,float,double>(buffer); }
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<1000;i++){ w.CopyQuery<int,float>(buffer); w.CopyQuery<int,float,double>(buffer); }
        Check(GC.GetAllocatedBytesForCurrentThread()==before);
        w.Dispose();
        Throws<ObjectDisposedException>(()=>w.CopyQuery<int,float>(buffer));
        Throws<ObjectDisposedException>(()=>w.CopyQuery<int,float,double>(buffer));
        Throws<ObjectDisposedException>(()=>w.Query<int,float,double>());
    }),
    ("deferred-create",() =>
    {
        using var w=new World(3, maxCapacity:3);
        using var q=w.CreateCommandBuffer();
        using var otherBuffer=w.CreateCommandBuffer();
        var existing=w.Create();
        var p=q.Create();
        var p2=q.Create();
        q.Set(p,1);
        q.Set(existing,5);
        q.Set(p,2f);
        q.Remove<float>(p);
        q.Remove<double>(p);
        q.Set(p2,3);
        q.Destroy(p2);
        q.Set(p2,4);
        Check(q.Count==10&&w.Count==1&&q.Resolve(p)==null);
        Check(q.Flush()==new FlushReport(8,2));
        Check(w.Count==2);
        var e=q.Resolve(p);
        var e2=q.Resolve(p2);
        Check(e is Entity live&&w.IsAlive(live)&&w.TryGet<int>(live,out var x)&&x==1&&!w.Has<float>(live));
        Check(e2 is Entity dead&&!w.IsAlive(dead));
        Check(w.TryGet<int>(existing,out x)&&x==5);
        Check(otherBuffer.Resolve(p)==null);
        // Flush 뒤 토큰은 다시 기록할 수 없고, 해석은 다음 Flush/Clear 전까지만 유지한다.
        Throws<ArgumentException>(()=>q.Set(p,9));
        Throws<ArgumentException>(()=>q.Remove<int>(p));
        Throws<ArgumentException>(()=>q.Destroy(p));
        Throws<ArgumentException>(()=>otherBuffer.Set(q.Create(),1));
        Throws<ArgumentException>(()=>q.Set(default(PendingEntity),1));
        var p3=q.Create();
        Check(q.Resolve(p)==e&&q.Resolve(p3)==null);
        q.Clear();
        Check(q.Resolve(p)==null&&q.Resolve(p3)==null&&q.Count==0);
        Throws<ArgumentException>(()=>q.Set(p3,1));
        Check(q.Flush()==new FlushReport(0,0)&&w.Count==2);
        var p4=q.Create();
        Check(q.Flush()==new FlushReport(1,0)&&w.Count==3&&q.Resolve(p4) is Entity);
        Check(q.Flush()==new FlushReport(0,0)&&q.Resolve(p4)==null);
        // 용량 소진은 World.Create처럼 예외를 던지며 대기 명령을 비운다.
        var full=q.Create(); q.Set(full,1);
        Throws<InvalidOperationException>(()=>q.Flush());
        Check(q.Count==0&&q.Resolve(full)==null);
        Throws<ArgumentException>(()=>q.Set(full,1));
        var r=q.Create();
        q.Dispose();
        Throws<ObjectDisposedException>(()=>q.Create());
        Throws<ObjectDisposedException>(()=>q.Resolve(r));
        Throws<ObjectDisposedException>(()=>q.Set(r,1));
        Throws<ObjectDisposedException>(()=>q.Remove<int>(r));
        Throws<ObjectDisposedException>(()=>q.Destroy(r));
        w.Dispose();
        Throws<ObjectDisposedException>(()=>otherBuffer.Create());
        Throws<ObjectDisposedException>(()=>otherBuffer.Resolve(r));
    }),
    ("managed-struct-components",() =>
    {
        using var w=new World(2);
        using var q=w.CreateCommandBuffer();
        var e=w.Create();
        w.Set(e,new Named{Name="hero",Hp=1});
        Check(w.TryGet<Named>(e,out var n)&&n.Name=="hero"&&w.Has<Named>(e));
        w.Get<Named>(e).Hp=5;
        Check(w.TryGet<Named>(e,out n)&&n.Hp==5&&w.Query<Named>().SequenceEqual(new[]{e}));
        // 제거·파괴·재사용 뒤 이전 엔티티의 참조 데이터가 노출되거나 저장소에 남지 않는다.
        var removed=Plant(w,e);
        Check(w.Remove<Named>(e)&&!w.TryGet<Named>(e,out n)&&n.Name==null&&n.Payload==null);
        Check(Collected(removed));
        var destroyed=Plant(w,e);
        Check(w.Destroy(e));
        var reused=w.Create();
        Check(reused.Index==e.Index&&!w.Has<Named>(reused)&&!w.TryGet<Named>(reused,out n)&&n.Payload==null);
        Throws<KeyNotFoundException>(()=>w.Get<Named>(reused));
        Check(Collected(destroyed));
        var cleared=PlantDeferred(q,reused);
        q.Clear();
        Check(Collected(cleared));
        var flushed=PlantDeferred(q,reused);
        Check(q.Flush()==new FlushReport(1,0)&&w.TryGet<Named>(reused,out n)&&n.Payload!=null);
        n=default;
        Check(w.Destroy(reused)&&Collected(flushed));
        var other=new World(1);
        var inDisposed=Plant(other,other.Create());
        other.Dispose();
        Check(Collected(inDisposed));
    }),
    ("query-without-and-entities",() =>
    {
        using var w=new World(4);
        var a=w.Create(); var b=w.Create(); var c=w.Create();
        w.Set(a,1); w.Set(b,2); w.Set(c,3); w.Set(b,2f);
        Check(w.QueryWithout<int,float>().SequenceEqual(new[]{a,c}));
        Check(w.QueryWithout<int,double>().SequenceEqual(new[]{a,b,c}));
        Check(w.QueryWithout<int,int>().Length==0&&w.QueryWithout<short,float>().Length==0);
        var buffer=new Entity[4]; buffer[2]=b;
        Check(w.CopyQueryWithout<int,float>(buffer.AsSpan(0,1))==2&&buffer[0]==a&&buffer[1]==default);
        Check(w.CopyQueryWithout<int,float>(buffer)==2&&buffer[1]==c&&buffer[2]==b);
        Check(w.CopyQueryWithout<int,double>(Span<Entity>.Empty)==3&&w.CopyQueryWithout<int,int>(buffer)==0);
        Check(w.QueryEntities().SequenceEqual(new[]{a,b,c}));
        Check(w.Destroy(b)&&w.QueryEntities().SequenceEqual(new[]{a,c}));
        var d=w.Create();
        Check(w.CopyEntities(buffer)==3&&buffer[0]==a&&buffer[1]==d&&buffer[2]==c&&d.Index==b.Index);
        Check(w.CopyEntities(buffer.AsSpan(0,1))==3&&w.CopyEntities(Span<Entity>.Empty)==w.Count);
        for(int i=0;i<100;i++){ w.CopyEntities(buffer); w.CopyQueryWithout<int,float>(buffer); }
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<1000;i++){ w.CopyEntities(buffer); w.CopyQueryWithout<int,float>(buffer); }
        Check(GC.GetAllocatedBytesForCurrentThread()==before);
        using var empty=new World(2);
        Check(empty.QueryEntities().Length==0&&empty.CopyEntities(buffer)==0);
        w.Dispose();
        Throws<ObjectDisposedException>(()=>w.QueryWithout<int,float>());
        Throws<ObjectDisposedException>(()=>w.CopyQueryWithout<int,float>(buffer));
        Throws<ObjectDisposedException>(()=>w.QueryEntities());
        Throws<ObjectDisposedException>(()=>w.CopyEntities(buffer));
    }),
    ("query-four-and-multi-without",() =>
    {
        using var w=new World(6);
        var a=w.Create(); var b=w.Create(); var c=w.Create(); var d=w.Create(); var e=w.Create();
        foreach(var x in new[]{a,b,c,d,e}) w.Set(x,1);
        foreach(var x in new[]{b,c,d,e}) w.Set(x,2f);
        foreach(var x in new[]{c,d,e}) w.Set(x,3.0);
        foreach(var x in new[]{d,e}) w.Set(x,(short)4);
        Check(w.Query<int,float,double,short>().SequenceEqual(new[]{d,e}));
        Check(w.Query<int,int,int,int>().SequenceEqual(w.Query<int>()));
        Check(w.Query<int,float,float,double>().SequenceEqual(w.Query<int,float,double>()));
        Check(w.Query<int,float,double,long>().Length==0);
        var buffer=new Entity[4]; buffer[3]=a;
        Check(w.CopyQuery<int,float,double,short>(Span<Entity>.Empty)==2);
        Check(w.CopyQuery<int,float,double,short>(buffer.AsSpan(0,1))==2&&buffer[0]==d&&buffer[1]==default);
        Check(w.CopyQuery<int,float,double,short>(buffer)==2&&buffer[1]==e&&buffer[2]==default&&buffer[3]==a);
        Check(w.CopyQuery<int,float,double,long>(buffer)==0&&buffer[0]==d);
        // 포함 2개 + 제외 1개: 마지막 타입 인자가 제외다.
        Check(w.QueryWithout<int,float,short>().SequenceEqual(new[]{b,c}));
        Check(w.QueryWithout<int,float,long>().SequenceEqual(new[]{b,c,d,e}));
        Check(w.QueryWithout<int,int,float>().SequenceEqual(w.QueryWithout<int,float>())&&w.QueryWithout<int,int,float>().SequenceEqual(new[]{a}));
        Check(w.QueryWithout<int,float,float>().Length==0&&w.QueryWithout<int,float,int>().Length==0);
        Check(w.QueryWithout<long,float,short>().Length==0);
        Check(w.CopyQueryWithout<int,float,short>(buffer.AsSpan(0,1))==2&&buffer[0]==b&&buffer[1]==e);
        Check(w.CopyQueryWithout<int,float,short>(buffer)==2&&buffer[1]==c&&buffer[2]==default);
        Check(w.CopyQueryWithout<int,float,float>(buffer)==0&&w.CopyQueryWithout<int,float,long>(Span<Entity>.Empty)==4);
        Check(w.Remove<short>(d)&&w.QueryWithout<int,float,short>().SequenceEqual(new[]{b,c,d}));
        Check(w.Destroy(c)&&w.Query<int,float,double,short>().SequenceEqual(new[]{e})&&w.QueryWithout<int,float,short>().SequenceEqual(new[]{b,d}));
        for(int i=0;i<100;i++){ w.CopyQuery<int,float,double,short>(buffer); w.CopyQueryWithout<int,float,short>(buffer); }
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<1000;i++){ w.CopyQuery<int,float,double,short>(buffer); w.CopyQueryWithout<int,float,short>(buffer); }
        Check(GC.GetAllocatedBytesForCurrentThread()==before);
        w.Dispose();
        Throws<ObjectDisposedException>(()=>w.Query<int,float,double,short>());
        Throws<ObjectDisposedException>(()=>w.CopyQuery<int,float,double,short>(buffer));
        Throws<ObjectDisposedException>(()=>w.QueryWithout<int,float,short>());
        Throws<ObjectDisposedException>(()=>w.CopyQueryWithout<int,float,short>(buffer));
    }),
    ("tag-components",() =>
    {
        // 필드 없는 struct는 C#에서 크기 1이다. 별도 태그 저장소 없이 일반 컴포넌트와 같은 규칙으로 동작해야 한다.
        Check(System.Runtime.CompilerServices.Unsafe.SizeOf<Tag>()==1&&new Tag()==default(Tag));
        using var w=new World(2);
        using var q=w.CreateCommandBuffer();
        var a=w.Create(); var b=w.Create(); var c=w.Create();   // 성장도 함께 거친다
        Check(!w.Has<Tag>(a)&&w.Query<Tag>().Length==0&&w.QueryWithout<int,Tag>().Length==0);
        foreach(var x in new[]{a,b,c}) w.Set(x,1);
        w.Set(a,new Tag()); w.Set(c,default(Tag));
        w.Set(a,new Tag());                                   // upsert 반복도 한 번만 센다
        Check(w.Has<Tag>(a)&&!w.Has<Tag>(b)&&w.Has<Tag>(c));
        Check(w.TryGet<Tag>(a,out var t)&&t==default&&!w.TryGet<Tag>(b,out _));
        ref var tagRef=ref w.Get<Tag>(a);
        tagRef=new Tag();
        Throws<KeyNotFoundException>(()=>w.Get<Tag>(b));
        Check(w.Query<Tag>().SequenceEqual(new[]{a,c})&&w.Query<int,Tag>().SequenceEqual(new[]{a,c}));
        Check(w.QueryWithout<int,Tag>().SequenceEqual(new[]{b})&&w.QueryWithout<int,int,Tag>().SequenceEqual(new[]{b}));
        Check(w.Query<int,Tag,Tag,int>().SequenceEqual(new[]{a,c})&&w.CopyQuery<Tag>(Span<Entity>.Empty)==2);
        Check(w.Remove<Tag>(a)&&!w.Remove<Tag>(a)&&!w.Has<Tag>(a)&&w.Has<int>(a));
        // 버퍼 기록(즉시 핸들·지연 생성)도 같다.
        q.Set(b,new Tag()); q.Remove<Tag>(c);
        var p=q.Create(); q.Set(p,new Tag()); q.Remove<Tag>(p); q.Set(p,new Tag());
        Check(q.Flush()==new FlushReport(6,0));
        var made=q.Resolve(p)!.Value;
        Check(w.Query<Tag>().SequenceEqual(new[]{b,made})&&!w.Has<Tag>(c));
        // 파괴 뒤 재사용 슬롯은 태그를 물려받지 않는다.
        Check(w.Destroy(b));
        var reused=w.Create();
        Check(reused.Index==b.Index&&!w.Has<Tag>(reused)&&!w.Has<Tag>(b));
        // 태그 이벤트와 태그 리소스.
        w.SendEvent(new Tag()); w.SendEvent(new Tag());
        w.AdvanceEvents();
        Check(w.ReadEvents<Tag>().Length==2);
        w.SetResource(new Tag());
        Check(w.TryGetResource<Tag>(out _)&&w.RemoveResource<Tag>());
    }),
    ("resources",() =>
    {
        var w=new World(1);
        using var other=new World(1);
        Check(!w.TryGetResource<string>(out var s)&&s==null&&!w.RemoveResource<string>());
        w.SetResource("score-board");
        w.SetResource(new Clock(1.5));
        Check(w.TryGetResource<string>(out s)&&s=="score-board");
        Check(w.TryGetResource<Clock>(out var clock)&&clock.Time==1.5);
        Check(!other.TryGetResource<string>(out _));
        w.SetResource(new Clock(2));
        Check(w.TryGetResource<Clock>(out clock)&&clock.Time==2);
        Check(!w.TryGetResource<object>(out _));
        Throws<ArgumentNullException>(()=>w.SetResource<string>(null!));
        Check(w.RemoveResource<Clock>()&&!w.RemoveResource<Clock>()&&!w.TryGetResource<Clock>(out clock)&&clock.Time==0);
        var weak=PlantResource(w);
        w.Dispose();
        Check(Collected(weak));
        Throws<ObjectDisposedException>(()=>w.SetResource("x"));
        Throws<ObjectDisposedException>(()=>w.TryGetResource<string>(out _));
        Throws<ObjectDisposedException>(()=>w.RemoveResource<string>());
    }),
    ("scheduler-order-and-flush",() =>
    {
        using var w=new World(4);
        using var s=new Scheduler(w);
        var log=new List<string>();
        Entity made=default;
        PendingEntity token=default;
        // 등록 순서대로 실행하고, 각 시스템이 끝날 때마다 스케줄러 버퍼를 Flush한다.
        s.Add(ctx=>
        {
            log.Add("spawn");
            Check(ctx.World==w&&ctx.DeltaTime==0.5f);
            token=ctx.Commands.Create(); ctx.Commands.Set(token,7);
            Check(w.Count==0&&ctx.Commands.Resolve(token)==null);
        });
        s.Add(new Recorder("see", log, ctx=>
        {
            var found=ctx.World.Query<int>();
            Check(found.Length==1&&ctx.World.Get<int>(found[0])==7);
            made=found[0];
            Check(ctx.Commands.Resolve(token)==made);   // 앞 시스템의 지연 생성은 다음 시스템에서 해석된다
            ctx.Commands.Destroy(made);
            Check(ctx.World.IsAlive(made));
        }));
        s.Add(ctx=>{ log.Add("after"); Check(!ctx.World.IsAlive(made)&&ctx.World.Count==0); });
        Check(s.Count==3);
        s.Update(0.5f);
        Check(log.SequenceEqual(new[]{"spawn","see","after"}));
        Check(w.Count==0);
        // 순서는 매 프레임 같고, 같은 인스턴스를 두 번 등록하면 두 위치에서 실행한다.
        log.Clear();
        var twice=new Recorder("twice", log, _=>{});
        using var w2=new World(4);
        using var s2=new Scheduler(w2);
        s2.Add(twice); s2.Add(_=>log.Add("mid")); s2.Add(twice);
        s2.Update(0); s2.Update(0);
        Check(log.SequenceEqual(new[]{"twice","mid","twice","twice","mid","twice"}));
        // 시스템 안에서 직접 Flush/Clear해도 되고, 그 뒤 기록분만 시스템 끝에서 적용한다.
        using var w3=new World(4);
        using var s3=new Scheduler(w3);
        s3.Add(ctx=>
        {
            var a=ctx.Commands.Create();
            Check(ctx.Commands.Flush()==new FlushReport(1,0)&&ctx.World.Count==1);
            ctx.Commands.Create(); ctx.Commands.Clear();
            ctx.Commands.Create();
        });
        s3.Add(ctx=>Check(ctx.World.Count==2));
        s3.Update(1f/60);
        Check(w3.Count==2);
        // 빈 시스템만 도는 정상 프레임은 할당하지 않는다.
        using var w4=new World(4);
        using var s4=new Scheduler(w4);
        int ticks=0;
        s4.Add(_=>ticks++); s4.Add(new Recorder("quiet", null, _=>{}));
        for(int i=0;i<100;i++) s4.Update(0.016f);
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<1000;i++) s4.Update(0.016f);
        Check(GC.GetAllocatedBytesForCurrentThread()==before&&ticks==1100);
        // 다른 버퍼로 직접 만든 컨텍스트도 쓸 수 있다(시스템 단위 테스트용).
        using var own=w4.CreateCommandBuffer();
        var manual=new SystemContext(w4, own, 2f);
        Check(manual.World==w4&&manual.Commands==own&&manual.DeltaTime==2f);
        Throws<ArgumentNullException>(()=>new SystemContext(null!, own, 0));
        Throws<ArgumentNullException>(()=>new SystemContext(w4, null!, 0));
    }),
    ("scheduler-guards",() =>
    {
        var w=new World(4);
        var s=new Scheduler(w);
        int ran=0;
        Throws<ArgumentNullException>(()=>new Scheduler(null!));
        Throws<ArgumentNullException>(()=>s.Add((ISystem)null!));
        Throws<ArgumentNullException>(()=>s.Add((Action<SystemContext>)null!));
        s.Add(ctx=>
        {
            ran++;
            // 재진입은 거부하고 바깥 프레임 상태를 바꾸지 않는다.
            Throws<InvalidOperationException>(()=>s.Update(0));
            Throws<InvalidOperationException>(()=>s.Add(_=>{}));
            Throws<InvalidOperationException>(()=>s.Dispose());
        });
        s.Add(_=>ran++);
        foreach(var bad in new[]{float.NaN,float.PositiveInfinity,float.NegativeInfinity,-0.001f})
            Throws<ArgumentOutOfRangeException>(()=>s.Update(bad));
        Check(ran==0);
        s.Update(0);
        Check(ran==2&&s.Count==2);
        s.Dispose(); s.Dispose();
        Throws<ObjectDisposedException>(()=>s.Update(0));
        Throws<ObjectDisposedException>(()=>s.Add(_=>{}));
        Throws<ObjectDisposedException>(()=>{_=s.Count;});
        var live=new Scheduler(w);
        live.Add(_=>ran++);
        w.Dispose();
        Throws<ObjectDisposedException>(()=>live.Update(0));
        Throws<ObjectDisposedException>(()=>new Scheduler(w));
        live.Dispose();
        Check(ran==2);
    }),
    ("scheduler-exceptions",() =>
    {
        using var w=new World(4);
        using var s=new Scheduler(w);
        var e=w.Create();
        var boom=new InvalidOperationException("boom");
        bool fail=true; int ranLast=0;
        s.Add(ctx=>ctx.Commands.Set(e,1f));
        s.Add(ctx=>
        {
            if(!fail) return;
            ctx.World.Set(e,10);              // 즉시 변경은 되돌리지 않는다
            ctx.Commands.Set(e,3.0);          // 실패한 시스템의 대기 명령은 버린다
            ctx.Commands.Destroy(e);
            throw boom;
        });
        s.Add(_=>ranLast++);
        try { s.Update(1); throw new Exception("expected system exception"); }
        catch(InvalidOperationException ex) { Check(ReferenceEquals(ex,boom)); }
        Check(w.IsAlive(e)&&w.Get<int>(e)==10&&w.Has<float>(e)&&!w.Has<double>(e)&&ranLast==0);
        // 실패 뒤에도 스케줄러는 쓸 수 있고 다음 Update는 첫 시스템부터 다시 돈다.
        fail=false;
        s.Update(1);
        Check(ranLast==1&&w.IsAlive(e));
        // 시스템 끝 Flush가 던지면(최대 용량 소진) 그 예외가 전파되고 남은 시스템은 건너뛴다.
        using var full=new World(1, maxCapacity:1);
        using var fs=new Scheduler(full);
        int after=0; bool overflow=true;
        fs.Add(ctx=>{ if(!overflow) return; var a=ctx.Commands.Create(); var b=ctx.Commands.Create(); ctx.Commands.Set(b,1); });
        fs.Add(_=>after++);
        Throws<InvalidOperationException>(()=>fs.Update(0));
        Check(full.Count==1&&after==0&&full.Query<int>().Length==0);
        overflow=false;
        fs.Update(0);
        Check(after==1);
        // 시스템이 월드를 폐기하면 그 시스템 끝 Flush가 ObjectDisposedException을 던진다. 원래 예외는 가리지 않는다.
        var doomed=new World(2);
        using var ds=new Scheduler(doomed);
        ds.Add(ctx=>{ ctx.Commands.Create(); ctx.World.Dispose(); });
        Throws<ObjectDisposedException>(()=>ds.Update(0));
        var doomed2=new World(2);
        using var ds2=new Scheduler(doomed2);
        var inner=new FormatException("inner");
        ds2.Add(ctx=>{ ctx.Commands.Create(); ctx.World.Dispose(); throw inner; });
        try { ds2.Update(0); throw new Exception("expected inner"); }
        catch(FormatException ex) { Check(ReferenceEquals(ex,inner)); }
    }),
    ("events",() =>
    {
        var w=new World(2);
        Check(w.ReadEvents<Hit>().Length==0);
        w.SendEvent(new Hit(1)); w.SendEvent(new Hit(2)); w.SendEvent(3);
        // 보낸 이벤트 프레임에는 보이지 않고, AdvanceEvents 다음 한 프레임 동안 발행 순서대로 보인다.
        Check(w.ReadEvents<Hit>().Length==0&&w.ReadEvents<int>().Length==0);
        w.AdvanceEvents();
        var r=w.ReadEvents<Hit>();
        Check(r.Length==2&&r[0].V==1&&r[1].V==2&&w.ReadEvents<int>().ToArray().SequenceEqual(new[]{3}));
        Check(w.ReadEvents<float>().Length==0);
        // 순회 중 발행은 읽는 중인 span을 바꾸지 않고 다음 프레임으로 간다. 같은 프레임에 다시 읽어도 같은 내용이다.
        int seen=0;
        foreach(var h in w.ReadEvents<Hit>()) { w.SendEvent(new Hit(h.V*10)); seen++; }
        Check(seen==2&&w.ReadEvents<Hit>().Length==2&&w.ReadEvents<Hit>()[1].V==2);
        w.AdvanceEvents();
        Check(w.ReadEvents<Hit>().ToArray().SequenceEqual(new[]{new Hit(10),new Hit(20)})&&w.ReadEvents<int>().Length==0);
        w.AdvanceEvents();
        Check(w.ReadEvents<Hit>().Length==0);
        // 참조를 담은 이벤트는 읽기 프레임이 지나면 저장소에 남지 않는다.
        var weak=PlantEvent(w);
        Check(!Collected(weak));
        w.AdvanceEvents();
        Check(w.ReadEvents<Named>().Length==1&&!Collected(weak));
        w.AdvanceEvents();
        Check(w.ReadEvents<Named>().Length==0&&Collected(weak));
        // 버퍼 용량을 다 쓴 뒤의 정상 프레임은 할당하지 않는다.
        for(int i=0;i<100;i++){ w.SendEvent(new Hit(i)); w.SendEvent(new Hit(i)); w.AdvanceEvents(); _=w.ReadEvents<Hit>().Length; }
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<1000;i++){ w.SendEvent(new Hit(i)); w.SendEvent(new Hit(i)); w.AdvanceEvents(); Check(w.ReadEvents<Hit>().Length==2); }
        Check(GC.GetAllocatedBytesForCurrentThread()==before);
        var held=PlantEvent(w);
        w.Dispose();
        Check(Collected(held));
        Throws<ObjectDisposedException>(()=>w.SendEvent(new Hit(1)));
        Throws<ObjectDisposedException>(()=>w.ReadEvents<Hit>().ToArray());
        Throws<ObjectDisposedException>(()=>w.AdvanceEvents());
    }),
    ("scheduler-events",() =>
    {
        using var w=new World(2);
        using var s=new Scheduler(w);
        var early=new List<int>(); var late=new List<int>();
        int frame=0; bool fail=false;
        // 읽는 시스템이 보내는 시스템 앞에 있든 뒤에 있든 모든 이벤트를 정확히 한 번, 다음 프레임에 본다.
        s.Add(ctx=>{ foreach(var h in ctx.World.ReadEvents<Hit>()) early.Add(h.V); });
        s.Add(ctx=>{ ctx.World.SendEvent(new Hit(frame)); if(fail) throw new FormatException(); });
        s.Add(ctx=>{ foreach(var h in ctx.World.ReadEvents<Hit>()) late.Add(h.V); });
        w.SendEvent(new Hit(-1));   // Update 밖(입력 처리 등)에서 보낸 이벤트는 바로 다음 Update에서 보인다
        for(frame=0;frame<3;frame++) s.Update(0);
        Check(early.SequenceEqual(new[]{-1,0,1})&&late.SequenceEqual(new[]{-1,0,1}));
        // 실패한 프레임에서 이미 보낸 이벤트는 되돌리지 않고 다음 프레임에 보인다.
        fail=true; frame=7;
        Throws<FormatException>(()=>s.Update(0));
        fail=false; frame=8;
        s.Update(0);
        Check(early.SequenceEqual(new[]{-1,0,1,2,7})&&late.SequenceEqual(new[]{-1,0,1,7}));
        // 잘못된 dt나 재진입 거부는 이벤트 프레임을 넘기지 않는다.
        Throws<ArgumentOutOfRangeException>(()=>s.Update(float.NaN));
        Check(w.ReadEvents<Hit>().ToArray().SequenceEqual(new[]{new Hit(7)}));
    }),
    ("integration-scheduled-game-loop",() => ScheduledGameLoop.Run(frames:600)),
    ("integration-mini-game-loop",() => MiniGameLoop.Run(frames:600)),
    ("public-api-snapshot",() => ApiSurface.Verify()),
    ("differential-fuzz",() =>
    {
        var clock=System.Diagnostics.Stopwatch.StartNew();
        DifferentialFuzz.RunMany(firstSeed:1, sequences:4000, steps:80);
        Console.WriteLine($"  fuzz 4000 sequences x 80 steps in {clock.ElapsedMilliseconds} ms");
    }),
    ("differential-fuzz-archetype",() =>
    {
        // 3단계: 작은 청크(1~10행)와 Spawn·버퍼 Spawn을 섞은 변형. 기존 시퀀스와 겹치지 않게 다른 시드 범위를 쓴다.
        var clock=System.Diagnostics.Stopwatch.StartNew();
        DifferentialFuzz.RunMany(firstSeed:1_000_001, sequences:4000, steps:120, archetypeMode:true);
        Console.WriteLine($"  archetype fuzz 4000 sequences x 120 steps in {clock.ElapsedMilliseconds} ms");
    })
};
tests = tests.Concat(AllocationCases.All()).Concat(CommandBufferFollowupCases.All()).Concat(WorldImageTests.All()).Concat(ParallelTests.All()).Concat(EachTests.All()).Concat(ArchetypeTests.All()).Concat(MoveThroughputTests.All()).ToArray();
int failed = 0;
foreach (var (name, test) in tests) { try { test(); Console.WriteLine($"PASS {name}"); } catch (Exception ex) { failed++; Console.WriteLine($"FAIL {name}: {ex.Message}"); } }
Console.WriteLine($"{tests.Length - failed} passed; {failed} failed");
return failed == 0 ? 0 : 1;
static void Check(bool condition, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0) { if (!condition) throw new Exception($"Assertion failed (Program.cs:{line})"); }
static string RepositoryRoot()
{
    var directory = new DirectoryInfo(AppContext.BaseDirectory);
    while (directory != null && !File.Exists(Path.Combine(directory.FullName, "README.md"))) directory = directory.Parent;
    return directory?.FullName ?? throw new DirectoryNotFoundException("Repository root not found");
}
static void Throws<T>(Action action) where T : Exception { try { action(); } catch (T) { return; } throw new Exception($"Expected {typeof(T).Name}"); }
[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
static WeakReference Plant(World w, Entity e) { var payload = new object(); w.Set(e, new Named { Name = "planted", Payload = payload }); return new WeakReference(payload); }
[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
static WeakReference PlantDeferred(CommandBuffer q, Entity e) { var payload = new object(); q.Set(e, new Named { Name = "queued", Payload = payload }); return new WeakReference(payload); }
static bool Collected(WeakReference weak) { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); return !weak.IsAlive; }
[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
static WeakReference PlantResource(World w) { var payload = new List<int>(); w.SetResource(payload); return new WeakReference(payload); }
[System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
static WeakReference PlantEvent(World w) { var payload = new object(); w.SendEvent(new Named { Name = "event", Payload = payload }); return new WeakReference(payload); }
readonly record struct Clock(double Time);
readonly record struct Hit(int V);
readonly record struct Tag;
sealed class Recorder(string name, List<string>? log, Action<SystemContext> body) : ISystem
{
    public void Update(SystemContext context) { log?.Add(name); body(context); }
}
struct Named { public string? Name; public int Hp; public object? Payload; }
