using Friflo.Engine.ECS;
namespace EngineComparison;

public sealed class FrifloEngine : IEngine
{
    public string Name => "Friflo 3.6.0";
    public IWorld CreateWorld(int capacity) => new W(new EntityStore());

    private static Entity E(Handle h) => h.Ref is Entity e ? e : default;
    private static Handle H(Entity e) => new(e, 0, 0);

    private sealed class W(EntityStore s) : IWorld
    {
        public Handle Create() => H(s.CreateEntity());
        public bool IsAlive(Handle h) => !E(h).IsNull;
        public void Destroy(Handle h) => E(h).DeleteEntity();
        public void SetNum(Handle h, int v) => E(h).AddComponent(new Num { V = v });
        public bool TryGetNum(Handle h, out int v) { var ok = E(h).TryGetComponent<Num>(out var n); v = n.V; return ok; }
        public void RemoveNum(Handle h) => E(h).RemoveComponent<Num>();
        public void SetReal(Handle h, float v) => E(h).AddComponent(new Real { V = v });
        public void ForEachNum(Action<Handle> each) { foreach (var e in s.Query<Num>().Entities) each(H(e)); }
        public int CountNumAndReal() => s.Query<Num, Real>().Count;
        public int CountNum() => s.Query<Num>().Count;
        public IBuffer CreateBuffer() => new B(s.GetCommandBuffer());
        public void Dispose() { }
    }

    private sealed class B(Friflo.Engine.ECS.CommandBuffer b) : IBuffer
    {
        public void SetNum(Handle h, int v) => b.AddComponent(E(h).Id, new Num { V = v });
        public void RemoveNum(Handle h) => b.RemoveComponent<Num>(E(h).Id);
        public void Destroy(Handle h) => b.DeleteEntity(E(h).Id);
        public void Flush() => b.Playback();
        public void Dispose() { }
    }
}
