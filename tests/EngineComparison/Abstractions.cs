using Friflo.Engine.ECS;

namespace EngineComparison;

/// <summary>엔진 중립 핸들. 각 어댑터가 자기 엔진의 값을 그대로 담는다. 어댑터는 검증을 보태지 않는다.</summary>
public readonly record struct Handle(object? Ref, long A, long B);

// 두 엔진 모두에서 같은 값 타입을 쓴다. IComponent는 Friflo 요구이며 Arch/PresentationEcs에는 영향이 없다.
public struct Num : IComponent { public int V; }
public struct Real : IComponent { public float V; }

public interface IEngine
{
    string Name { get; }
    IWorld CreateWorld(int capacity);
}

public interface IWorld : IDisposable
{
    Handle Create();
    bool IsAlive(Handle h);
    void Destroy(Handle h);
    void SetNum(Handle h, int v);
    bool TryGetNum(Handle h, out int v);
    void RemoveNum(Handle h);
    void SetReal(Handle h, float v);
    /// <summary>Num을 가진 생존 개체를 엔진 자체 순회로 돌며 콜백을 호출한다.</summary>
    void ForEachNum(Action<Handle> each);
    int CountNumAndReal();
    int CountNum();
    IBuffer CreateBuffer();
}

public interface IBuffer : IDisposable
{
    void SetNum(Handle h, int v);
    void RemoveNum(Handle h);
    void Destroy(Handle h);
    void Flush();
}
