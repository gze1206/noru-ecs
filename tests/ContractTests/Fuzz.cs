using Noru.Ecs;

interface IComp<TSelf> where TSelf : struct, IComp<TSelf>
{
    static abstract int Slot { get; }
    static abstract TSelf Make(int v);
    int V { get; }
}
readonly record struct CA(int V) : IComp<CA> { public static int Slot => 0; public static CA Make(int v) => new(v); }
readonly record struct CB(int V) : IComp<CB> { public static int Slot => 1; public static CB Make(int v) => new(v); }
readonly record struct CC(int V) : IComp<CC> { public static int Slot => 2; public static CC Make(int v) => new(v); }
readonly record struct CD(int V) : IComp<CD> { public static int Slot => 3; public static CD Make(int v) => new(v); }

/// <summary>
/// World/CommandBuffer를 Dictionary 기반 참조 모델과 같은 무작위 연산열로 돌려 관측 결과를 비교한다.
/// 슬롯 배정 순서는 계약이 아니므로 모델은 World가 돌려준 핸들을 받아 세대 규칙(첫 발급 1, 재사용 +1, maxGeneration 도달 시 은퇴)만 검증한다.
/// 매 단계 저장 불변식(World.ValidateStorage: 슬롯 표와 아키타입 청크가 서로 맞는지)도 본다(난수를 쓰지 않아 기존 시퀀스는 그대로다).
/// archetypeMode는 3단계 아키타입 이동용 변형이다. 청크를 아주 작게(1~10행) 만들어 청크 경계의 swap-remove를 자주 지나게 하고,
/// World.Spawn·CommandBuffer.Spawn(타입 1~4개, 중복 포함) 단계를 더한다. 기존 시퀀스와 난수 흐름이 다르므로 다른 시드 범위로 돈다.
/// </summary>
sealed class DifferentialFuzz
{
    const int Types = 4;
    readonly Random rng;
    readonly List<string> log = new();
    readonly int capacity;
    readonly int maxCapacity;
    readonly uint maxGeneration;
    int modelCapacity;
    readonly World world;
    readonly World foreign;
    readonly Entity foreignEntity;
    readonly CommandBuffer buffer;
    readonly CommandBuffer otherBuffer;
    readonly PendingEntity otherToken;
    Guid worldId;
    readonly bool archetypeMode;

    // 참조 모델
    readonly Dictionary<Entity, int?[]> alive = new();
    readonly Dictionary<int, uint> lastGeneration = new();
    readonly HashSet<int> retired = new();
    readonly List<Entity> issued = new();

    // 버퍼 모델
    abstract record Cmd;
    sealed record CreateCmd(int Pending) : Cmd;
    sealed record SetCmd(Entity? Target, int Pending, int Type, int Value) : Cmd;
    sealed record RemoveCmd(Entity? Target, int Pending, int Type) : Cmd;
    sealed record DestroyCmd(Entity? Target, int Pending) : Cmd;
    sealed record SpawnCmd(int Pending, int[] Types, int[] Values) : Cmd;
    readonly List<Cmd> queued = new();
    readonly List<PendingEntity> currentTokens = new();
    readonly List<PendingEntity> staleTokens = new();
    readonly Dictionary<PendingEntity, Entity> lastResolved = new();

    public DifferentialFuzz(int seed, bool archetypeMode = false)
    {
        rng = new Random(seed);
        this.archetypeMode = archetypeMode;
        capacity = rng.Next(1, 7);
        maxGeneration = rng.Next(4) == 0 ? uint.MaxValue : (uint)rng.Next(1, 4);
        maxCapacity = rng.Next(3) == 0 ? capacity : capacity + rng.Next(1, 8);
        modelCapacity = capacity;
        if (archetypeMode)
        {
            int chunkBytes = rng.Next(8, 80), firstRows = rng.Next(0, 3);
            world = new World(capacity, maxGeneration, maxCapacity, chunkBytes, firstRows);
            log.Add($"chunkBytes:{chunkBytes} firstChunkRows:{firstRows}");
        }
        else world = new World(capacity, maxGeneration, maxCapacity);
        foreign = new World(2);
        foreignEntity = foreign.Create();
        foreign.Set(foreignEntity, new CA(-1));
        buffer = world.CreateCommandBuffer();
        otherBuffer = world.CreateCommandBuffer();
        otherToken = otherBuffer.Create();
        log.Add($"World(capacity:{capacity}, maxGeneration:{maxGeneration}, maxCapacity:{maxCapacity})");
    }

    public void Run(int steps)
    {
        for (int step = 0; step < steps; step++)
        {
            Step();
            CheckInvariants();
        }
        Finish();
    }

    public string Log => string.Join(Environment.NewLine, log.TakeLast(40));

    int FreeSlots => maxCapacity - alive.Count - retired.Count;

    Entity PickHandle()
    {
        int roll = rng.Next(20);
        if (roll < 12 && alive.Count > 0) return alive.Keys.ElementAt(rng.Next(alive.Count));
        if (roll < 16 && issued.Count > 0) return issued[rng.Next(issued.Count)];
        return rng.Next(5) switch
        {
            0 => default,
            1 => foreignEntity,
            2 => new Entity(worldId, -1, 1),
            3 => new Entity(worldId, (rng.Next(2) == 0 ? capacity : maxCapacity) + rng.Next(3), 1),
            _ => issued.Count > 0 ? issued[rng.Next(issued.Count)] with { Generation = issued[0].Generation + 7 } : default,
        };
    }

    PendingEntity PickToken(out bool valid)
    {
        int roll = rng.Next(10);
        if (roll < 7 && currentTokens.Count > 0) { valid = true; return currentTokens[rng.Next(currentTokens.Count)]; }
        valid = false;
        if (roll < 8 && staleTokens.Count > 0) return staleTokens[rng.Next(staleTokens.Count)];
        if (currentTokens.Count > 0 && rng.Next(2) == 0) return currentTokens[0] with { Index = currentTokens.Count + rng.Next(3) };
        return rng.Next(3) switch { 0 => default, 1 => otherToken, _ => new PendingEntity(Guid.NewGuid(), 1, 0) };
    }

    void Step()
    {
        int op = rng.Next(archetypeMode ? 124 : 108);
        int type = rng.Next(Types);
        int value = rng.Next(1000);
        switch (op)
        {
            case < 12: DoCreate(); break;
            case < 20: { var e = PickHandle(); log.Add($"Destroy({e})"); Expect(world.Destroy(e) == ModelDestroy(e), "Destroy"); break; }
            case < 32: Dispatch(type, new SetOp(this, PickHandle(), value)); break;
            case < 38: Dispatch(type, new RemoveOp(this, PickHandle())); break;
            case < 42: Dispatch(type, new HasOp(this, PickHandle())); break;
            case < 50: Dispatch(type, new GetOp(this, PickHandle(), value)); break;
            case < 56: DoQuery(); break;
            case < 64: DoQueueEntity(type, value); break;
            case < 74: DoQueuePending(type, value); break;
            case < 78: { log.Add("buffer.Clear()"); buffer.Clear(); ModelClear(); break; }
            case < 90: DoFlush(); break;
            case < 100: DoResolve(); break;
            case < 108: DoEvents(value); break;
            case < 116: DoSpawn(buffered: false); break;
            default: DoSpawn(buffered: true); break;
        }
    }

    // 이벤트 모델: 쓰기/읽기 리스트 두 개. Advance는 읽기를 버리고 쓰기를 읽기로 옮긴다.
    readonly List<int> eventsWrite = new();
    readonly List<int> eventsRead = new();

    void DoEvents(int value)
    {
        switch (rng.Next(4))
        {
            case 0:
            case 1:
                log.Add($"SendEvent({value})");
                world.SendEvent(new CA(value));
                eventsWrite.Add(value);
                break;
            case 2:
                log.Add("AdvanceEvents()");
                world.AdvanceEvents();
                eventsRead.Clear();
                eventsRead.AddRange(eventsWrite);
                eventsWrite.Clear();
                break;
            default:
                log.Add("ReadEvents()");
                break;
        }
        var read = world.ReadEvents<CA>();
        Expect(read.Length == eventsRead.Count, "ReadEvents length");
        for (int i = 0; i < read.Length; i++) Expect(read[i].V == eventsRead[i], "ReadEvents order");
        Expect(world.ReadEvents<CB>().Length == 0, "ReadEvents other type");
    }

    void DoCreate()
    {
        log.Add("Create()");
        if (FreeSlots == 0)
        {
            ExpectThrows<InvalidOperationException>(() => world.Create(), "Create at capacity");
            return;
        }
        ModelCreate(world.Create(), "Create");
    }

    void ModelCreate(Entity e, string what)
    {
        if (worldId == Guid.Empty) worldId = e.WorldId;
        // 성장 모델: 할당된 슬롯이 모두 살아 있거나 은퇴했으면 두 배(최대 한도까지)로 늘어난다.
        if (alive.Count + retired.Count == modelCapacity) modelCapacity = Math.Min(maxCapacity, modelCapacity * 2);
        Expect(e.WorldId == worldId && e.WorldId != foreignEntity.WorldId, what + " world id");
        Expect((uint)e.Index < (uint)modelCapacity, what + " index range");
        Expect(!retired.Contains(e.Index), what + " reused retired slot");
        Expect(!alive.Keys.Any(a => a.Index == e.Index), what + " reused live slot");
        uint expected = lastGeneration.TryGetValue(e.Index, out var last) ? last + 1 : 1;
        Expect(e.Generation == expected, $"{what} generation {e.Generation} expected {expected}");
        Expect(!issued.Contains(e), what + " duplicate handle");
        lastGeneration[e.Index] = e.Generation;
        alive[e] = new int?[Types];
        issued.Add(e);
    }

    bool ModelDestroy(Entity e)
    {
        if (!alive.Remove(e)) return false;
        if (e.Generation >= maxGeneration) retired.Add(e.Index);
        return true;
    }

    void ModelClear()
    {
        queued.Clear();
        staleTokens.AddRange(currentTokens);
        staleTokens.AddRange(lastResolved.Keys);
        currentTokens.Clear();
        lastResolved.Clear();
    }

    void DoQuery()
    {
        int kind = rng.Next(14);
        int length = rng.Next(modelCapacity + 2);
        var span = new Entity[length + 1];
        var sentinel = new Entity(Guid.NewGuid(), 99, 99);
        Array.Fill(span, sentinel);
        log.Add($"Query kind {kind} length {length}");
        Func<int?[], bool> match = kind switch
        {
            0 or 3 => v => v[0] != null,
            1 or 4 => v => v[0] != null && v[1] != null,
            2 or 5 => v => v[0] != null && v[1] != null && v[2] != null,
            6 or 7 => v => v[0] != null && v[1] == null,
            10 or 11 => v => v[0] != null && v[1] != null && v[2] != null && v[3] != null,
            12 or 13 => v => v[0] != null && v[1] != null && v[2] == null,
            _ => v => true,
        };
        var expected = alive.Where(p => match(p.Value)).Select(p => p.Key).OrderBy(e => e.Index).ToArray();
        CheckEach(kind, expected);
        if (kind is < 3 or 6 or 8 or 10 or 12)
        {
            Entity[] actual = kind switch
            {
                0 => world.Query<CA>(), 1 => world.Query<CA, CB>(), 2 => world.Query<CA, CB, CC>(),
                6 => world.QueryWithout<CA, CB>(), 10 => world.Query<CA, CB, CC, CD>(),
                12 => world.QueryWithout<CA, CB, CC>(), _ => world.QueryEntities(),
            };
            Expect(actual.SequenceEqual(expected), "Query result");
            return;
        }
        var dest = span.AsSpan(0, length);
        int count = kind switch
        {
            3 => world.CopyQuery<CA>(dest), 4 => world.CopyQuery<CA, CB>(dest), 5 => world.CopyQuery<CA, CB, CC>(dest),
            7 => world.CopyQueryWithout<CA, CB>(dest), 11 => world.CopyQuery<CA, CB, CC, CD>(dest),
            13 => world.CopyQueryWithout<CA, CB, CC>(dest), _ => world.CopyEntities(dest),
        };
        Expect(count == expected.Length, "CopyQuery count");
        int written = Math.Min(count, length);
        Expect(span.Take(written).SequenceEqual(expected.Take(written)), "CopyQuery prefix");
        Expect(span.Skip(written).All(e => e == sentinel), "CopyQuery left tail untouched");
    }

    // 직접 순회(Each 열거자·구간)도 같은 조건의 모델 결과와 같은 집합·값을 내는지 본다. 난수를 쓰지 않아 기존 시퀀스는 그대로다.
    void CheckEach(int kind, Entity[] expected)
    {
        var rows = new List<(Entity, int)>();
        var visited = new List<(Entity, int)>();
        switch (kind)
        {
            case 0 or 3:
                foreach (var r in world.Each<CA>()) rows.Add((r.Entity, r.Item1.V));
                foreach (var c in world.Each<CA>().Chunks()) for (int i = 0; i < c.Length; i++) visited.Add((c.EntityAt(i), c.Item1[i].V));
                break;
            case 1 or 4:
                foreach (var r in world.Each<CA, CB>()) rows.Add((r.Entity, r.Item1.V));
                foreach (var c in world.Each<CA, CB>().Chunks()) for (int i = 0; i < c.Length; i++) visited.Add((c.EntityAt(i), c.Item1[i].V));
                break;
            case 2 or 5:
                foreach (var r in world.Each<CA, CB, CC>()) rows.Add((r.Entity, r.Item1.V));
                foreach (var c in world.Each<CA, CB, CC>().Chunks()) for (int i = 0; i < c.Length; i++) visited.Add((c.EntityAt(i), c.Item1[i].V));
                break;
            case 6 or 7:
                foreach (var r in world.EachWithout<CA, CB>()) rows.Add((r.Entity, r.Item1.V));
                foreach (var c in world.EachWithout<CA, CB>().Chunks()) for (int i = 0; i < c.Length; i++) visited.Add((c.EntityAt(i), c.Item1[i].V));
                break;
            case 10 or 11:
                foreach (var r in world.Each<CA, CB, CC, CD>()) rows.Add((r.Entity, r.Item1.V));
                foreach (var c in world.Each<CA, CB, CC, CD>().Chunks()) for (int i = 0; i < c.Length; i++) visited.Add((c.EntityAt(i), c.Item1[i].V));
                break;
            case 12 or 13:
                foreach (var r in world.EachWithout<CA, CB, CC>()) rows.Add((r.Entity, r.Item1.V));
                foreach (var c in world.EachWithout<CA, CB, CC>().Chunks()) for (int i = 0; i < c.Length; i++) visited.Add((c.EntityAt(i), c.Item1[i].V));
                break;
            default: return;
        }
        var want = expected.Select(e => (e, alive[e][0]!.Value)).OrderBy(x => x.e.Index).ToArray();
        Expect(rows.OrderBy(x => x.Item1.Index).SequenceEqual(want), "Each enumerator result");
        Expect(visited.OrderBy(x => x.Item1.Index).SequenceEqual(want), "Each chunk result");
    }

    void DoQueueEntity(int type, int value)
    {
        var e = PickHandle();
        switch (rng.Next(3))
        {
            case 0: log.Add($"buffer.Set<{type}>({e},{value})"); Dispatch(type, new QueueSetOp(this, e, value)); queued.Add(new SetCmd(e, -1, type, value)); break;
            case 1: log.Add($"buffer.Remove<{type}>({e})"); Dispatch(type, new QueueRemoveOp(this, e)); queued.Add(new RemoveCmd(e, -1, type)); break;
            default: log.Add($"buffer.Destroy({e})"); buffer.Destroy(e); queued.Add(new DestroyCmd(e, -1)); break;
        }
    }

    void DoQueuePending(int type, int value)
    {
        if (rng.Next(3) == 0)
        {
            log.Add("buffer.Create()");
            var token = buffer.Create();
            Expect(token.Index == currentTokens.Count, "token index");
            queued.Add(new CreateCmd(token.Index));
            currentTokens.Add(token);
            return;
        }
        var t = PickToken(out bool valid);
        int kind = rng.Next(3);
        log.Add($"buffer.pending kind {kind} type {type} token {t} valid {valid}");
        Action act = kind switch
        {
            0 => () => Dispatch(type, new PendingSetOp(this, t, value)),
            1 => () => Dispatch(type, new PendingRemoveOp(this, t)),
            _ => () => buffer.Destroy(t),
        };
        if (!valid) { ExpectThrows<ArgumentException>(act, "stale/foreign token rejected"); return; }
        act();
        queued.Add(kind switch
        {
            0 => new SetCmd(null, t.Index, type, value),
            1 => new RemoveCmd(null, t.Index, type),
            _ => new DestroyCmd(null, t.Index),
        });
    }

    void DoFlush()
    {
        log.Add($"buffer.Flush() with {queued.Count} commands");
        Expect(buffer.Count == queued.Count, "buffer.Count");
        // 모델 선계산: 용량 소진 Create에서 멈추는지 확인한다.
        bool throws = false;
        FlushReport real = default;
        try { real = buffer.Flush(); }
        catch (InvalidOperationException) { throws = true; }
        var created = new Entity?[currentTokens.Count];
        for (int i = 0; i < currentTokens.Count; i++) created[i] = buffer.Resolve(currentTokens[i]);
        int applied = 0, skipped = 0;
        bool modelThrows = false;
        foreach (var cmd in queued)
        {
            Entity Target(Entity? target, int pending) => target ?? created[pending] ?? default;
            switch (cmd)
            {
                case CreateCmd c:
                    if (FreeSlots == 0) { modelThrows = true; Expect(created[c.Pending] == null, "unflushed create resolved"); goto done; }
                    Expect(created[c.Pending] is Entity, "created token resolves");
                    ModelCreate(created[c.Pending]!.Value, "Flush Create");
                    applied++;
                    break;
                case SpawnCmd sp:
                    if (FreeSlots == 0) { modelThrows = true; Expect(created[sp.Pending] == null, "unflushed spawn resolved"); goto done; }
                    Expect(created[sp.Pending] is Entity, "spawned token resolves");
                    ModelCreate(created[sp.Pending]!.Value, "Flush Spawn");
                    for (int k = 0; k < sp.Types.Length; k++) alive[created[sp.Pending]!.Value][sp.Types[k]] = sp.Values[k];
                    applied++;
                    break;
                case SetCmd s:
                    if (alive.TryGetValue(Target(s.Target, s.Pending), out var values)) { values[s.Type] = s.Value; applied++; } else skipped++;
                    break;
                case RemoveCmd r:
                    if (alive.TryGetValue(Target(r.Target, r.Pending), out var held) && held[r.Type] != null) { held[r.Type] = null; applied++; } else skipped++;
                    break;
                case DestroyCmd d:
                    if (ModelDestroy(Target(d.Target, d.Pending))) applied++; else skipped++;
                    break;
            }
        }
    done:
        Expect(throws == modelThrows, $"Flush throws {throws} expected {modelThrows}");
        if (!throws) Expect(real == new FlushReport(applied, skipped), $"FlushReport {real} expected ({applied},{skipped})");
        Expect(buffer.Count == 0, "buffer empty after flush");
        queued.Clear();
        staleTokens.AddRange(lastResolved.Keys);
        lastResolved.Clear();
        for (int i = 0; i < currentTokens.Count; i++)
            if (created[i] is Entity e) lastResolved[currentTokens[i]] = e;
        foreach (var t in currentTokens) staleTokens.Add(t);
        currentTokens.Clear();
    }

    void DoResolve()
    {
        log.Add("Resolve checks");
        foreach (var t in currentTokens) Expect(buffer.Resolve(t) == null, "unflushed token resolves");
        foreach (var (t, e) in lastResolved) Expect(buffer.Resolve(t) == e, "last flushed token changed");
        foreach (var t in staleTokens) if (!lastResolved.ContainsKey(t)) Expect(buffer.Resolve(t) == null, "stale token resolves");
        Expect(buffer.Resolve(otherToken) == null && otherBuffer.Resolve(otherToken) == null, "foreign token resolves");
    }

    void CheckInvariants()
    {
        var storage = world.ValidateStorage();
        Expect(storage == null, "storage invariant: " + storage);
        Expect(world.Count == alive.Count, $"Count {world.Count} expected {alive.Count}");
        Expect(world.Capacity == modelCapacity, $"Capacity {world.Capacity} expected {modelCapacity}");
        foreach (var e in issued.Append(default).Append(foreignEntity))
        {
            bool live = alive.TryGetValue(e, out var values);
            Expect(world.IsAlive(e) == live, $"IsAlive({e})");
            CheckComponent<CA>(e, values);
            CheckComponent<CB>(e, values);
            CheckComponent<CC>(e, values);
            CheckComponent<CD>(e, values);
        }
        Expect(foreign.TryGet<CA>(foreignEntity, out var f) && f.V == -1 && foreign.Count == 1, "foreign world untouched");
    }

    void CheckComponent<T>(Entity e, int?[]? values) where T : unmanaged, IComp<T>
    {
        int? expected = values?[T.Slot];
        Expect(world.Has<T>(e) == (expected != null), $"Has<{typeof(T).Name}>({e})");
        bool got = world.TryGet<T>(e, out var v);
        Expect(got == (expected != null) && (got ? v.V == expected : v.Equals(default(T))), $"TryGet<{typeof(T).Name}>({e})");
    }

    void Finish()
    {
        log.Add("Dispose");
        buffer.Dispose();
        ExpectThrows<ObjectDisposedException>(() => buffer.Create(), "disposed buffer Create");
        world.Dispose();
        ExpectThrows<ObjectDisposedException>(() => world.Has<CA>(default), "disposed Has");
        ExpectThrows<ObjectDisposedException>(() => world.Get<CA>(default), "disposed Get");
        ExpectThrows<ObjectDisposedException>(() => otherBuffer.Flush(), "disposed world buffer Flush");
        otherBuffer.Dispose();
        foreign.Dispose();
    }

    // 타입별 연산 디스패치
    interface ITypedOp { void Run<T>() where T : unmanaged, IComp<T>; }
    void Dispatch<TOp>(int type, TOp op) where TOp : ITypedOp
    {
        switch (type) { case 0: op.Run<CA>(); break; case 1: op.Run<CB>(); break; case 2: op.Run<CC>(); break; default: op.Run<CD>(); break; }
    }

    readonly record struct SetOp(DifferentialFuzz F, Entity E, int Value) : ITypedOp
    {
        public void Run<T>() where T : unmanaged, IComp<T>
        {
            F.log.Add($"Set<{typeof(T).Name}>({E},{Value})");
            if (!F.alive.TryGetValue(E, out var values)) { var w = F.world; var e = E; var v = Value; F.ExpectThrows<ArgumentException>(() => w.Set(e, T.Make(v)), "Set invalid"); return; }
            F.world.Set(E, T.Make(Value));
            values[T.Slot] = Value;
        }
    }
    readonly record struct RemoveOp(DifferentialFuzz F, Entity E) : ITypedOp
    {
        public void Run<T>() where T : unmanaged, IComp<T>
        {
            F.log.Add($"Remove<{typeof(T).Name}>({E})");
            bool expected = F.alive.TryGetValue(E, out var values) && values[T.Slot] != null;
            F.Expect(F.world.Remove<T>(E) == expected, "Remove result");
            if (expected) values![T.Slot] = null;
        }
    }
    readonly record struct HasOp(DifferentialFuzz F, Entity E) : ITypedOp
    {
        public void Run<T>() where T : unmanaged, IComp<T>
        {
            F.log.Add($"Has<{typeof(T).Name}>({E})");
            F.Expect(F.world.Has<T>(E) == (F.alive.TryGetValue(E, out var v) && v[T.Slot] != null), "Has result");
        }
    }
    readonly record struct GetOp(DifferentialFuzz F, Entity E, int Value) : ITypedOp
    {
        public void Run<T>() where T : unmanaged, IComp<T>
        {
            F.log.Add($"Get<{typeof(T).Name}>({E}) = {Value}");
            var w = F.world; var e = E;
            if (!F.alive.TryGetValue(E, out var values)) { F.ExpectThrows<ArgumentException>(() => w.Get<T>(e), "Get invalid"); return; }
            if (values[T.Slot] == null) { F.ExpectThrows<KeyNotFoundException>(() => w.Get<T>(e), "Get missing"); return; }
            ref T slot = ref w.Get<T>(e);
            F.Expect(slot.V == values[T.Slot], "Get value");
            // ref를 쥔 채 Create(성장 가능)해도 ref는 같은 엔티티 값을 가리킨다.
            if (F.rng.Next(3) == 0) F.DoCreate();
            slot = T.Make(Value);
            values[T.Slot] = Value;
        }
    }
    readonly record struct QueueSetOp(DifferentialFuzz F, Entity E, int Value) : ITypedOp
    {
        public void Run<T>() where T : unmanaged, IComp<T> => F.buffer.Set(E, T.Make(Value));
    }
    readonly record struct QueueRemoveOp(DifferentialFuzz F, Entity E) : ITypedOp
    {
        public void Run<T>() where T : unmanaged, IComp<T> => F.buffer.Remove<T>(E);
    }
    readonly record struct PendingSetOp(DifferentialFuzz F, PendingEntity P, int Value) : ITypedOp
    {
        public void Run<T>() where T : unmanaged, IComp<T> => F.buffer.Set(P, T.Make(Value));
    }
    readonly record struct PendingRemoveOp(DifferentialFuzz F, PendingEntity P) : ITypedOp
    {
        public void Run<T>() where T : unmanaged, IComp<T> => F.buffer.Remove<T>(P);
    }

    // 선언형 생성: 타입 1~4개(중복 허용)와 값을 골라 World.Spawn 또는 CommandBuffer.Spawn을 부른다. 모델은 Create 뒤 Set을 차례로 한 것과 같다.
    void DoSpawn(bool buffered)
    {
        int arity = rng.Next(1, 5);
        var types = new int[arity];
        var values = new int[arity];
        for (int k = 0; k < arity; k++) { types[k] = rng.Next(Types); values[k] = rng.Next(1000); }
        log.Add($"{(buffered ? "buffer." : "")}Spawn<{string.Join(",", types)}>({string.Join(",", values)})");
        Dispatch(types[0], new Spawn1(this, types, values, buffered));
    }

    void SpawnDone(int[] types, int[] values, bool buffered, Func<Entity> spawn, Func<PendingEntity> queue)
    {
        if (buffered)
        {
            var token = queue();
            Expect(token.Index == currentTokens.Count, "spawn token index");
            queued.Add(new SpawnCmd(token.Index, types, values));
            currentTokens.Add(token);
            return;
        }
        if (FreeSlots == 0)
        {
            int before = world.Count;
            ExpectThrows<InvalidOperationException>(() => spawn(), "Spawn at capacity");
            Expect(world.Count == before, "failed Spawn changed count");
            return;
        }
        var e = spawn();
        ModelCreate(e, "Spawn");
        for (int k = 0; k < types.Length; k++) alive[e][types[k]] = values[k];
    }

    readonly record struct Spawn1(DifferentialFuzz F, int[] Types, int[] Values, bool Buffered) : ITypedOp
    {
        public void Run<T1>() where T1 : unmanaged, IComp<T1>
        {
            if (Types.Length > 1) { F.Dispatch(Types[1], new Spawn2<T1>(F, Types, Values, Buffered)); return; }
            var (f, v) = (F, Values);
            F.SpawnDone(Types, Values, Buffered, () => f.world.Spawn(T1.Make(v[0])), () => f.buffer.Spawn(T1.Make(v[0])));
        }
    }
    readonly record struct Spawn2<T1>(DifferentialFuzz F, int[] Types, int[] Values, bool Buffered) : ITypedOp where T1 : unmanaged, IComp<T1>
    {
        public void Run<T2>() where T2 : unmanaged, IComp<T2>
        {
            if (Types.Length > 2) { F.Dispatch(Types[2], new Spawn3<T1, T2>(F, Types, Values, Buffered)); return; }
            var (f, v) = (F, Values);
            F.SpawnDone(Types, Values, Buffered, () => f.world.Spawn(T1.Make(v[0]), T2.Make(v[1])), () => f.buffer.Spawn(T1.Make(v[0]), T2.Make(v[1])));
        }
    }
    readonly record struct Spawn3<T1, T2>(DifferentialFuzz F, int[] Types, int[] Values, bool Buffered) : ITypedOp
        where T1 : unmanaged, IComp<T1> where T2 : unmanaged, IComp<T2>
    {
        public void Run<T3>() where T3 : unmanaged, IComp<T3>
        {
            if (Types.Length > 3) { F.Dispatch(Types[3], new Spawn4<T1, T2, T3>(F, Types, Values, Buffered)); return; }
            var (f, v) = (F, Values);
            F.SpawnDone(Types, Values, Buffered, () => f.world.Spawn(T1.Make(v[0]), T2.Make(v[1]), T3.Make(v[2])),
                () => f.buffer.Spawn(T1.Make(v[0]), T2.Make(v[1]), T3.Make(v[2])));
        }
    }
    readonly record struct Spawn4<T1, T2, T3>(DifferentialFuzz F, int[] Types, int[] Values, bool Buffered) : ITypedOp
        where T1 : unmanaged, IComp<T1> where T2 : unmanaged, IComp<T2> where T3 : unmanaged, IComp<T3>
    {
        public void Run<T4>() where T4 : unmanaged, IComp<T4>
        {
            var (f, v) = (F, Values);
            F.SpawnDone(Types, Values, Buffered, () => f.world.Spawn(T1.Make(v[0]), T2.Make(v[1]), T3.Make(v[2]), T4.Make(v[3])),
                () => f.buffer.Spawn(T1.Make(v[0]), T2.Make(v[1]), T3.Make(v[2]), T4.Make(v[3])));
        }
    }

    void Expect(bool condition, string what)
    {
        if (!condition) throw new FuzzFailure(what);
    }
    void ExpectThrows<TEx>(Action action, string what) where TEx : Exception
    {
        try { action(); }
        catch (TEx) { return; }
        catch (Exception ex) { throw new FuzzFailure($"{what}: expected {typeof(TEx).Name}, got {ex.GetType().Name}"); }
        throw new FuzzFailure($"{what}: expected {typeof(TEx).Name}");
    }

    public static void RunMany(int firstSeed, int sequences, int steps, bool archetypeMode = false)
    {
        for (int seed = firstSeed; seed < firstSeed + sequences; seed++)
        {
            var fuzz = new DifferentialFuzz(seed, archetypeMode);
            try { fuzz.Run(steps); }
            catch (Exception ex)
            {
                throw new Exception($"fuzz seed {seed}: {ex.Message}{Environment.NewLine}{fuzz.Log}");
            }
        }
    }
}

sealed class FuzzFailure(string message) : Exception(message);
