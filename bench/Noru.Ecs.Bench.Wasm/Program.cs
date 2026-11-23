using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Intrinsics;
using System.Runtime.Versioning;
using Noru.Ecs;
using Noru.Ecs.Bench;

Console.WriteLine("Noru.Ecs bench runtime ready");

/// <summary>JS에서 부르는 벤치 진입점. 시나리오 러너는 네이티브 러너와 같은 코드다.</summary>
[SupportedOSPlatform("browser")]
public static partial class BenchApi
{
    private static RenderSim? render;

    /// <summary>러너 기본 매트릭스를 "이름|N" 문자열 배열로 준다.</summary>
    [JSExport]
    public static string[] Matrix() => ScenarioRunner.DefaultMatrix().Select(m => m.Scenario + "|" + m.N.ToString(CultureInfo.InvariantCulture)).ToArray();

    /// <summary>시나리오 하나를 재고 JSON을 돌려준다. 측정은 전부 WASM 안에서 Stopwatch로 한다(JS 호출 비용 제외).</summary>
    [JSExport]
    public static string RunScenario(string name, int n, int warmupSamples, int samples, double minSampleMs, double minWarmupMs) =>
        ScenarioRunner.ToJson(ScenarioRunner.Measure(NoruScenarios.Create(name), n, warmupSamples, samples, minSampleMs, minWarmupMs));

    /// <summary>런타임 설정 확인용 정보. 빌드 변형 이름은 JS 쪽이 붙인다.</summary>
    [JSExport]
    public static string RuntimeInfo()
    {
        AppContext.TryGetSwitch("System.Globalization.Invariant", out bool invariant);
        return "{" +
            "\"framework\":\"" + RuntimeInformation.FrameworkDescription + "\"," +
            "\"vector128Accelerated\":" + (Vector128.IsHardwareAccelerated ? "true" : "false") + "," +
            "\"invariantGlobalizationSwitch\":" + (invariant ? "true" : "false") + "," +
            "\"currentCulture\":\"" + CultureInfo.CurrentCulture.Name + "\"," +
            "\"dynamicCodeCompiled\":" + (RuntimeFeature.IsDynamicCodeCompiled ? "true" : "false") + "," +
            "\"processorCount\":" + Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture) +
            "}";
    }

    // 렌더 경로: 이동 1프레임(시뮬레이션) → 위치를 double[]로 꺼냄(연동) → JS canvas(렌더링). 세 구간을 JS가 따로 잰다.
    [JSExport] public static void RenderReset(int n) { render?.Dispose(); render = new RenderSim(n); }
    [JSExport] public static double RenderStep() => Current.Step();
    /// <summary>관리 쪽 packing만 한다(위치를 double[]에 채움). 연동 비용과 떼어 재기 위함.</summary>
    [JSExport] public static void RenderPack() => Current.Pack();
    /// <summary>이미 채운 관리 배열을 돌려준다. JSExport double[] 반환은 JS 배열로 복사된다(zero-copy 아님).</summary>
    [JSExport] public static double[] RenderReadPacked() => Current.Packed;
    /// <summary>같은 관리 배열을 MemoryView로 돌려준다. JS는 view에서 slice()로 Float64Array 사본을 만든다.</summary>
    [JSExport] [return: JSMarshalAs<JSType.MemoryView>] public static ArraySegment<double> RenderReadView() => new(Current.Packed);
    [JSExport] public static void RenderDispose() { render?.Dispose(); render = null; }
    private static RenderSim Current => render ?? throw new InvalidOperationException("Call RenderReset first");
}

/// <summary>렌더 경로용 이동 시뮬레이션. 엔티티 N개(위치·속도·진영), [-1,1] 상자 안에서 반사한다.</summary>
public sealed class RenderSim : IDisposable
{
    private readonly World world;
    private Entity[] scratch;
    private readonly double[] packed;

    public RenderSim(int n)
    {
        world = new World(n);
        var rng = new Rng(42);
        for (int i = 0; i < n; i++)
        {
            var e = world.Create();
            world.Set(e, new Position { X = rng.NextFloat() * 2 - 1, Y = rng.NextFloat() * 2 - 1 });
            world.Set(e, new Velocity { X = rng.NextFloat() * .4f - .2f, Y = rng.NextFloat() * .4f - .2f });
            world.Set(e, new Faction { Id = rng.Next(4) });
        }
        scratch = new Entity[world.Capacity];
        packed = new double[n * 2];
    }

    public double Step()
    {
        const float dt = 1f / 60f;
        int n = world.CopyQuery<Position, Velocity, Faction>(scratch);
        if (n > scratch.Length) { scratch = new Entity[world.Capacity]; n = world.CopyQuery<Position, Velocity, Faction>(scratch); }
        double sum = 0;
        foreach (var e in scratch.AsSpan(0, n))
        {
            ref var p = ref world.Get<Position>(e);
            ref var v = ref world.Get<Velocity>(e);
            float s = world.Get<Faction>(e).Id == 0 ? 0.5f : 1f;
            p.X += v.X * dt * s; p.Y += v.Y * dt * s;
            if (p.X > 1) { p.X = 2 - p.X; v.X = -v.X; } else if (p.X < -1) { p.X = -2 - p.X; v.X = -v.X; }
            if (p.Y > 1) { p.Y = 2 - p.Y; v.Y = -v.Y; } else if (p.Y < -1) { p.Y = -2 - p.Y; v.Y = -v.Y; }
            sum += p.X;
        }
        return sum;
    }

    public double[] Packed => packed;

    public double[] Pack()
    {
        int n = world.CopyQuery<Position>(scratch);
        for (int i = 0; i < n && i * 2 + 1 < packed.Length; i++)
        {
            ref var p = ref world.Get<Position>(scratch[i]);
            packed[i * 2] = p.X; packed[i * 2 + 1] = p.Y;
        }
        return packed;
    }

    public void Dispose() => world.Dispose();
}
