using Noru.Ecs;
using System.Reflection;

static class WorldImageTests
{
    public static IEnumerable<(string, Action)> All() => new (string, Action)[]
    {
        ("world-image-same-world", SameWorld),
        ("world-image-new-world", NewWorld),
        ("world-image-missing-type", MissingType),
        ("world-image-configuration-only", ConfigurationOnly),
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
}
