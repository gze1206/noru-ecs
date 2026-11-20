using PresentationEcs;
namespace EngineComparison;

public sealed class PresentationEcsEngine : IEngine
{
    public string Name => "PresentationEcs";
    public IWorld CreateWorld(int capacity) => new W(new World(capacity));

    private static Entity E(Handle h) => h.Ref is Entity e ? e : default;
    private static Handle H(Entity e) => new(e, 0, 0);

    private sealed class W(World w) : IWorld
    {
        public Handle Create() => H(w.Create());
        public bool IsAlive(Handle h) => w.IsAlive(E(h));
        public void Destroy(Handle h) => w.Destroy(E(h));
        public void SetNum(Handle h, int v) => w.Set(E(h), new Num { V = v });
        public bool TryGetNum(Handle h, out int v) { var ok = w.TryGet<Num>(E(h), out var n); v = n.V; return ok; }
        public void RemoveNum(Handle h) => w.Remove<Num>(E(h));
        public void SetReal(Handle h, float v) => w.Set(E(h), new Real { V = v });
        public void ForEachNum(Action<Handle> each) { foreach (var e in w.Query<Num>()) each(H(e)); }
        public int CountNumAndReal() => w.Query<Num, Real>().Length;
        public int CountNum() => w.Query<Num>().Length;
        public IBuffer CreateBuffer() => new B(w.CreateCommandBuffer());
        public void Dispose() => w.Dispose();
    }

    private sealed class B(CommandBuffer b) : IBuffer
    {
        public void SetNum(Handle h, int v) => b.Set(E(h), new Num { V = v });
        public void RemoveNum(Handle h) => b.Remove<Num>(E(h));
        public void Destroy(Handle h) => b.Destroy(E(h));
        public void Flush() => b.Flush();
        public void Dispose() => b.Dispose();
    }
}
