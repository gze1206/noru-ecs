using Arch.Buffer;
using Arch.Core;
namespace EngineComparison;

public sealed class ArchEngine : IEngine
{
    public string Name => "Arch 2.1.0";
    public IWorld CreateWorld(int capacity) => new W(World.Create());

    private static Entity E(Handle h) => h.Ref is Entity e ? e : default;
    private static Handle H(Entity e) => new(e, 0, 0);
    private static readonly QueryDescription NumQ = new QueryDescription().WithAll<Num>();
    private static readonly QueryDescription BothQ = new QueryDescription().WithAll<Num, Real>();

    private sealed class W(World w) : IWorld
    {
        public Handle Create() => H(w.Create(Array.Empty<ComponentType>()));
        public bool IsAlive(Handle h) => w.IsAlive(E(h));
        public void Destroy(Handle h) => w.Destroy(E(h));
        public void SetNum(Handle h, int v) { var e = E(h); if (w.Has<Num>(e)) w.Set(e, new Num { V = v }); else w.Add(e, new Num { V = v }); }
        public bool TryGetNum(Handle h, out int v) { var e = E(h); if (w.Has<Num>(e)) { v = w.Get<Num>(e).V; return true; } v = 0; return false; }
        public void RemoveNum(Handle h) => w.Remove<Num>(E(h));
        public void SetReal(Handle h, float v) { var e = E(h); if (w.Has<Real>(e)) w.Set(e, new Real { V = v }); else w.Add(e, new Real { V = v }); }
        public void ForEachNum(Action<Handle> each) => w.Query(in NumQ, (Entity e) => each(H(e)));
        public int CountNumAndReal() => w.CountEntities(in BothQ);
        public int CountNum() => w.CountEntities(in NumQ);
        public IBuffer CreateBuffer() => new B(w);
        public void Dispose() => World.Destroy(w);
    }

    private sealed class B(World w) : IBuffer
    {
        private readonly CommandBuffer b = new();
        public void SetNum(Handle h, int v) => b.Add(E(h), new Num { V = v });
        public void RemoveNum(Handle h) => b.Remove<Num>(E(h));
        public void Destroy(Handle h) => b.Destroy(E(h));
        public void Flush() => b.Playback(w);
        public void Dispose() => b.Dispose();
    }
}
