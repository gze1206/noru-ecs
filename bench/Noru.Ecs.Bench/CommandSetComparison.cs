using BenchmarkDotNet.Attributes;
using Noru.Ecs;

namespace Noru.Ecs.Bench;

/// <summary>같은 엔티티에 10,000건의 추가 Set을 직접 또는 명령 버퍼로 적용한다.</summary>
public sealed class CommandSetComparison
{
    const int Count = 10000;
    World world = null!;
    CommandBuffer buffer = null!;
    Entity[] entities = [];

    [GlobalSetup]
    public void Setup()
    {
        world = new World(Count);
        buffer = world.CreateCommandBuffer();
        entities = new Entity[Count];
        for (int i = 0; i < Count; i++) entities[i] = world.Create();
    }

    [IterationSetup]
    public void Reset()
    {
        foreach (var entity in entities) world.Remove<int>(entity);
        buffer.Clear();
    }

    [Benchmark(Baseline = true)]
    public void Direct()
    {
        foreach (var entity in entities) world.Set(entity, 1);
    }

    [Benchmark]
    public void Buffered()
    {
        foreach (var entity in entities) buffer.Set(entity, 1);
        buffer.Flush();
    }

    public int Sum()
    {
        int result = 0;
        foreach (var entity in entities) if (world.TryGet<int>(entity, out int value)) result += value;
        return result;
    }

    [GlobalCleanup]
    public void Cleanup() { buffer.Dispose(); world.Dispose(); }
}
