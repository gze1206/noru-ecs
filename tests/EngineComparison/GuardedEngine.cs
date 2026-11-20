namespace EngineComparison;

/// <summary>
/// 수명 검사가 약한 엔진 앞에 IsAlive 가드를 어댑터가 덧붙인 변형. 가드의 비용(연산마다 IsAlive 1회)과 한계를 함께 보여 주기 위한 별도 행이다.
/// 기록 시점의 명령 버퍼에는 가드를 걸지 않는다(기록 뒤에 일어나는 파괴는 가드로 막을 수 없다).
/// </summary>
public sealed class GuardedEngine(IEngine inner) : IEngine
{
    public string Name => inner.Name + " + IsAlive 가드";
    public IWorld CreateWorld(int capacity) => new W(inner.CreateWorld(capacity));

    private sealed class W(IWorld w) : IWorld
    {
        private void Require(Handle h)
        {
            if (!w.IsAlive(h)) throw new ArgumentException("dead handle");
        }

        public Handle Create() => w.Create();
        public bool IsAlive(Handle h) => w.IsAlive(h);
        public void Destroy(Handle h) { Require(h); w.Destroy(h); }
        public void SetNum(Handle h, int v) { Require(h); w.SetNum(h, v); }
        public bool TryGetNum(Handle h, out int v)
        {
            if (!w.IsAlive(h)) { v = 0; return false; }
            return w.TryGetNum(h, out v);
        }
        public void RemoveNum(Handle h) { Require(h); w.RemoveNum(h); }
        public void SetReal(Handle h, float v) { Require(h); w.SetReal(h, v); }
        public void ForEachNum(Action<Handle> each) => w.ForEachNum(each);
        public int CountNumAndReal() => w.CountNumAndReal();
        public int CountNum() => w.CountNum();
        public IBuffer CreateBuffer() => w.CreateBuffer();
        public void Dispose() => w.Dispose();
    }
}
