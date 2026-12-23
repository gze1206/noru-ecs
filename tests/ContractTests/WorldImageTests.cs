using Noru.Ecs;
using System.Reflection;

readonly record struct ImageEntityLink(Entity Target);

static class WorldImageTests
{
    public static IEnumerable<(string, Action)> All() => new (string, Action)[]
    {
        ("world-image-same-world", SameWorld),
        ("world-image-entity-field-same-world", EntityFieldSameWorld),
        ("world-image-discarded-handle-invalid", DiscardedHandleInvalid),
        ("world-image-duplicate-archetype-unchanged", DuplicateArchetypeUnchanged),
        ("world-image-new-world", NewWorld),
        ("world-image-missing-type", MissingType),
        ("world-image-configuration-only", ConfigurationOnly),
        ("world-image-zero-allocation", ZeroAllocation),
        ("world-image-growth-slot-order", GrowthSlotOrder),
        ("world-image-roundtrip-fuzz", RoundtripFuzz),
        ("world-image-invalid-free-list", InvalidFreeList),
        ("world-image-iteration-order", IterationOrder),
        ("world-image-empty-archetype-order", EmptyArchetypeOrder),
        ("world-image-discarded-archetype-order", DiscardedArchetypeOrder),
        ("world-image-reused-query", ReusedQuery),
        ("world-image-type-list-validation", TypeListValidation),
        ("world-image-buffer-slices", BufferSlices),
        ("world-image-invalid-input-unchanged", InvalidInputUnchanged),
    };

    static MethodInfo Method(string name, params Type[] parameters) => typeof(World).GetMethod(name, parameters)
        ?? throw new Exception($"World.{name} is missing");

    static object? Call(MethodInfo method, object? target, params object[] args)
    {
        try { return method.Invoke(target, args); }
        catch (TargetInvocationException ex) when (ex.InnerException != null) { throw ex.InnerException; }
    }

    static byte[] Save(World world, WorldImageTypes types)
    {
        var size = Method("WorldImageSize", typeof(WorldImageTypes));
        var save = Method("SaveWorldImage", typeof(WorldImageTypes), typeof(byte[]));
        var bytes = new byte[(int)Call(size, world, types)!];
        Call(save, world, types, bytes);
        return bytes;
    }

    static WorldImageTypes Types(bool save = true) => new(WorldImageType.Create<int>("number", save));
    static void Assert(bool condition) { if (!condition) throw new Exception("world image assertion failed"); }

    // GH-21 AC-32
    public static string Hash()
    {
        return WorldImageHashScenario.Run();
    }

    // GH-21 AC-30
    static void SameWorld()
    {
        using var world = new World(4);
        var entity = world.Spawn(42);
        var types = Types();
        byte[] image = Save(world, types);
        world.Destroy(entity);
        Call(Method("RestoreWorldImage", typeof(WorldImageTypes), typeof(byte[])), world, types, image);
        Assert(world.IsAlive(entity) && world.Get<int>(entity) == 42);
    }

    // GH-21 AC-30, AC-31
    static void EntityFieldSameWorld()
    {
        using var world = new World(4);
        var target = world.Create();
        var owner = world.Spawn(new ImageEntityLink(target));
        var types = new WorldImageTypes(WorldImageType.Create<ImageEntityLink>("link"));
        var image = Save(world, types);
        world.Destroy(target);
        world.Set(owner, new ImageEntityLink(default));
        world.RestoreWorldImage(types, image);
        Assert(world.Get<ImageEntityLink>(owner).Target == target && world.IsAlive(target));
        using var restored = World.FromWorldImage(types, image);
        var newOwner = restored.ConvertWorldImageEntity(owner);
        var originalTarget = restored.Get<ImageEntityLink>(newOwner).Target;
        Assert(originalTarget == target && !restored.IsAlive(originalTarget));
        Assert(restored.IsAlive(restored.ConvertWorldImageEntity(originalTarget)));
    }

    static void DiscardedHandleInvalid()
    {
        using var world = new World(4);
        var types = Types();
        byte[] image = Save(world, types);
        var later = world.Spawn(7);
        world.RestoreWorldImage(types, image);
        Assert(!world.IsAlive(later));
    }

    static void DuplicateArchetypeUnchanged()
    {
        using var world = new World(8);
        var types = new WorldImageTypes(WorldImageType.Create<int>("int"), WorldImageType.Create<float>("float"));
        byte[] before = Save(world, types);
        world.Spawn(1);
        world.Spawn(2f);
        byte[] invalid = Save(world, types);
        world.RestoreWorldImage(types, before);
        int offset = 36;
        foreach (var name in new[] { "float", "int" }) offset += 12 + System.Text.Encoding.UTF8.GetByteCount(name);
        // 세 번째 아키타입을 두 번째와 같게 만든다.
        invalid.AsSpan(offset + 6, 6).CopyTo(invalid.AsSpan(offset + 12, 6));
        try { world.RestoreWorldImage(types, invalid); }
        catch (ArgumentException) { Assert(Save(world, types).SequenceEqual(before)); return; }
        throw new Exception("Expected duplicate archetype rejection");
    }

    // GH-21 AC-31
    static void NewWorld()
    {
        using var world = new World(4);
        var entity = world.Spawn(42);
        var types = Types();
        byte[] image = Save(world, types);
        using var restored = (World)Call(Method("FromWorldImage", typeof(WorldImageTypes), typeof(byte[])), null, types, image)!;
        var converted = (Entity)Call(Method("ConvertWorldImageEntity", typeof(Entity)), restored, entity)!;
        Assert(restored.IsAlive(converted) && restored.Get<int>(converted) == 42 && !restored.IsAlive(entity));
        using var other = new World(1);
        var foreign = other.Create();
        Assert(restored.ConvertWorldImageEntity(foreign) == foreign && restored.ConvertWorldImageEntity(default) == default);
    }

    // GH-21 AC-34
    static void MissingType()
    {
        using var world = new World(2);
        world.Spawn(42f);
        var buffer = Enumerable.Repeat((byte)0x5a, 4096).ToArray();
        try { Call(Method("SaveWorldImage", typeof(WorldImageTypes), typeof(byte[])), world, Types(), buffer); }
        catch (ArgumentException ex)
        {
            Assert(ex.Message.Contains("Single", StringComparison.Ordinal) && buffer.All(b => b == 0x5a));
            return;
        }
        throw new Exception("Expected ArgumentException");
    }

    // GH-21 AC-53
    static void ConfigurationOnly()
    {
        using var world = new World(2);
        var entity = world.Spawn(42);
        var types = Types(false);
        byte[] image = Save(world, types);
        world.Destroy(entity);
        Call(Method("RestoreWorldImage", typeof(WorldImageTypes), typeof(byte[])), world, types, image);
        Assert(world.Has<int>(entity) && world.Get<int>(entity) == 0);
    }

    // GH-21 AC-33
    static void ZeroAllocation()
    {
        using var world = new World(16);
        var entity = world.Spawn(42);
        var types = Types();
        var image = new byte[world.WorldImageSize(types)];
        for (int i = 0; i < 100; i++) { world.SaveWorldImage(types, image); world.RestoreWorldImage(types, image); }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) { world.SaveWorldImage(types, image); world.RestoreWorldImage(types, image); }
        Assert(GC.GetAllocatedBytesForCurrentThread() == before && world.IsAlive(entity));
    }

    // GH-21 AC-51
    static void GrowthSlotOrder()
    {
        using var world = new World(4, maxCapacity:2048);
        for (int i = 0; i < 3; i++) world.Create();
        var types = new WorldImageTypes();
        byte[] image = Save(world, types);
        var expected = new Entity[1000];
        for (int i = 0; i < expected.Length; i++) expected[i] = world.Create();
        world.RestoreWorldImage(types, image);
        for (int i = 0; i < expected.Length; i++)
        {
            var actual = world.Create();
            Assert(actual.Index == expected[i].Index && actual.Generation == expected[i].Generation);
        }
    }

    // GH-21 AC-29
    static void RoundtripFuzz()
    {
        var types = new WorldImageTypes(WorldImageType.Create<int>("number"), WorldImageType.Create<float>("float"));
        for (int seed = 1; seed <= 4000; seed++)
        {
            var rng = new Random(seed);
            using var world = new World(8, maxCapacity:64);
            var original = new List<Entity>();
            for (int i = 0; i < 6; i++)
            {
                var entity = world.Spawn(rng.Next());
                if (i % 2 == 0) world.Set(entity, (float)i);
                original.Add(entity);
            }
            world.Destroy(original[1]); original.RemoveAt(1);
            byte[] saved = Save(world, types);
            using var restored = World.FromWorldImage(types, saved);
            var copied = original.Select(restored.ConvertWorldImageEntity).ToList();
            for (int step = 0; step < 24; step++)
            {
                int op = rng.Next(5);
                if (op == 0 && original.Count < 20)
                {
                    int value = rng.Next();
                    original.Add(world.Spawn(value)); copied.Add(restored.Spawn(value));
                }
                else if (op == 1 && original.Count > 0)
                {
                    int index = rng.Next(original.Count);
                    Assert(world.Destroy(original[index]) && restored.Destroy(copied[index]));
                    original.RemoveAt(index); copied.RemoveAt(index);
                }
                else if (op == 2 && original.Count > 0)
                {
                    int index = rng.Next(original.Count), value = rng.Next();
                    world.Set(original[index], value); restored.Set(copied[index], value);
                }
                else if (op == 3 && original.Count > 0)
                {
                    int index = rng.Next(original.Count); float value = rng.Next(1000);
                    world.Set(original[index], value); restored.Set(copied[index], value);
                }
                else if (original.Count > 0)
                {
                    int index = rng.Next(original.Count);
                    Assert(world.Remove<float>(original[index]) == restored.Remove<float>(copied[index]));
                }
            }
            byte[] a = Save(world, types), b = Save(restored, types);
            Assert(a.Length == b.Length && a.AsSpan(0, 8).SequenceEqual(b.AsSpan(0, 8)) && a.AsSpan(12).SequenceEqual(b.AsSpan(12)));
        }
    }

    static void InvalidFreeList()
    {
        using var world = new World(4);
        var entity = world.Create();
        var types = new WorldImageTypes();
        byte[] image = Save(world, types);
        // 마지막 항목을 생존 슬롯으로 바꾸면 복원 전에 거부해야 한다.
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(image.AsSpan(image.Length - (world.Count + 1) * 4), entity.Index);
        try { world.RestoreWorldImage(types, image); }
        catch (ArgumentException) { Assert(world.IsAlive(entity) && world.Count == 1); return; }
        throw new Exception("Expected invalid free-list rejection");
    }

    static void IterationOrder()
    {
        using var world = new World(4);
        var first = world.Spawn(1); world.Spawn(2); world.Spawn(3);
        world.Destroy(first);
        var types = Types();
        byte[] image = Save(world, types);
        using var restored = World.FromWorldImage(types, image);
        var expected = new List<int>(); var actual = new List<int>();
        foreach (var row in world.Each<int>()) expected.Add(row.Item1);
        foreach (var row in restored.Each<int>()) actual.Add(row.Item1);
        Assert(expected.SequenceEqual(actual));
    }

    static void EmptyArchetypeOrder()
    {
        using var world = new World(8);
        var first = world.Spawn(1);
        world.Remove<int>(first);
        world.Spawn(2f);
        var types = new WorldImageTypes(WorldImageType.Create<int>("int"), WorldImageType.Create<float>("float"));
        byte[] image = Save(world, types);
        using var restored = World.FromWorldImage(types, image);
        world.Spawn(3); restored.Spawn(3);
        var a = Save(world, types); var b = Save(restored, types);
        Assert(a.Length == b.Length && a.AsSpan(0, 8).SequenceEqual(b.AsSpan(0, 8)) && a.AsSpan(12).SequenceEqual(b.AsSpan(12)));
    }

    static void DiscardedArchetypeOrder()
    {
        using var world = new World(8);
        var types = new WorldImageTypes(WorldImageType.Create<int>("int"), WorldImageType.Create<float>("float"));
        byte[] image = Save(world, types);
        world.Spawn(1f); world.Spawn(1);
        using var expected = World.FromWorldImage(types, image);
        world.RestoreWorldImage(types, image);
        world.Spawn(3); world.Spawn(4f);
        expected.Spawn(3); expected.Spawn(4f);
        var a = Save(world, types); var b = Save(expected, types);
        Assert(a.Length == b.Length && a.AsSpan(0, 8).SequenceEqual(b.AsSpan(0, 8)) && a.AsSpan(12).SequenceEqual(b.AsSpan(12)));
    }

    static void ReusedQuery()
    {
        using var world = new World(8);
        var types = Types();
        byte[] image = Save(world, types);
        world.Spawn(17);
        var query = world.Each<int>();
        var active = query.GetEnumerator();
        Assert(active.MoveNext());
        world.RestoreWorldImage(types, image);
        bool rejected = false;
        try { active.MoveNext(); } catch (InvalidOperationException) { rejected = true; }
        Assert(rejected);
        world.Spawn(31);
        int sum = 0;
        foreach (var row in query) sum += row.Item1;
        Assert(sum == 31);
    }

    static void TypeListValidation()
    {
        bool duplicateType = false, duplicateName = false, references = false;
        try { _ = new WorldImageTypes(WorldImageType.Create<int>("a"), WorldImageType.Create<int>("b")); }
        catch (ArgumentException) { duplicateType = true; }
        try { _ = new WorldImageTypes(WorldImageType.Create<int>("a"), WorldImageType.Create<float>("a")); }
        catch (ArgumentException) { duplicateName = true; }
        try { _ = WorldImageType.Create<ReferenceComponent>("reference"); }
        catch (ArgumentException) { references = true; }
        Assert(duplicateType && duplicateName && references);
    }

    static void BufferSlices()
    {
        using var world = new World(4);
        var entity = world.Spawn(42);
        var types = Types();
        int size = world.WorldImageSize(types);
        var buffer = Enumerable.Repeat((byte)0x5a, size + 20).ToArray();
        int written = world.SaveWorldImage(types, buffer.AsSpan(10, size));
        Assert(written == size && buffer.AsSpan(0, 10).ToArray().All(b => b == 0x5a) && buffer.AsSpan(10 + size).ToArray().All(b => b == 0x5a));
        world.Destroy(entity);
        world.RestoreWorldImage(types, buffer.AsSpan(10, size));
        Assert(world.IsAlive(entity) && world.Get<int>(entity) == 42);
        using var other = World.FromWorldImage(types, buffer.AsSpan(10, size));
        Assert(other.IsAlive(other.ConvertWorldImageEntity(entity)));
    }

    // GH-8 AC-6, AC-7
    static void InvalidInputUnchanged()
    {
        using var world = new World(4);
        var entity = world.Spawn(42);
        var types = Types();
        byte[] before = Save(world, types);
        var shortBuffer = Enumerable.Repeat((byte)0x5a, before.Length - 1).ToArray();
        try { world.SaveWorldImage(types, shortBuffer); throw new Exception("Expected short buffer rejection"); }
        catch (ArgumentException) { Assert(shortBuffer.All(b => b == 0x5a)); }

        var badMagic = (byte[])before.Clone(); badMagic[0] ^= 0xff;
        var trailing = before.Concat(new byte[] { 0 }).ToArray();
        using var other = new World(4);
        var foreign = Save(other, types);
        world.Set(entity, 99);
        var added = world.Spawn(17);
        byte[] changed = Save(world, types);
        Assert(!changed.SequenceEqual(before));
        foreach (byte[] invalid in new[] { badMagic, before[..^1], trailing, foreign })
        {
            try { world.RestoreWorldImage(types, invalid); throw new Exception("Expected invalid image rejection"); }
            catch (ArgumentException)
            {
                Assert(world.IsAlive(entity) && world.Get<int>(entity) == 99);
                Assert(world.IsAlive(added) && world.Get<int>(added) == 17);
                Assert(Save(world, types).SequenceEqual(changed));
            }
        }
        try { world.RestoreWorldImage(Types(false), before); throw new Exception("Expected type list rejection"); }
        catch (ArgumentException) { Assert(Save(world, types).SequenceEqual(changed)); }
    }

    private struct ReferenceComponent { public object? Value { get; set; } }
}
