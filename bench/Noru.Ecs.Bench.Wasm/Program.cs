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

    /// <summary>러너 기본 매트릭스를 "백엔드|이름|N" 문자열 배열로 준다(3단계: 같은 시나리오를 legacy, archetype 순서로 붙여 둔다).</summary>
    [JSExport]
    public static string[] Matrix() => Catalog.DefaultMatrix().Select(m => m.Backend + "|" + m.Scenario + "|" + m.N.ToString(CultureInfo.InvariantCulture)).ToArray();

    /// <summary>시나리오 하나를 재고 JSON을 돌려준다. 측정은 전부 WASM 안에서 Stopwatch로 한다(JS 호출 비용 제외).</summary>
    [JSExport]
    public static string RunScenario(string backend, string name, int n, int warmupSamples, int samples, double minSampleMs, double minWarmupMs) =>
        ScenarioRunner.ToJson(ScenarioRunner.Measure(Catalog.Create(backend, name), n, warmupSamples, samples, minSampleMs, minWarmupMs));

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

    // 2단계 추가 경로. 시뮬레이션·packing을 직접 순회(World.Each)로 하고, JS 전달을 복사 없는 방식으로도 잰다.
    [JSExport] public static double RenderStepEach() => Current.StepEach();
    [JSExport] public static void RenderPackEach() => Current.PackEach(Current.Packed);
    /// <summary>POH(GC.AllocateArray pinned)에 둔 배열에 packing한다. 주소가 고정이라 JS가 힙 뷰로 바로 읽는다(배열 반환·복사 없음).</summary>
    [JSExport] public static void RenderPackPinned() => Current.PackEach(Current.Pinned);
    /// <summary>고정 배열의 WASM 선형 메모리 주소(바이트). 배열 수명 동안 바뀌지 않는다.</summary>
    [JSExport] public static int RenderPinnedAddress() => Current.PinnedAddress;
    /// <summary>packing 없이 Position 열을 아키타입 청크마다 JS에 주소로 넘겨 그대로 그린다(청크 수만큼 JSImport 호출. 3단계 전에는 값 페이지 + 존재 마스크).</summary>
    [JSExport] public static int RenderDrawPages() => Current.DrawPages();
    [JSImport("paintPage", "main.js")] internal static partial void PaintPage(int positions, int present, int count);
    private static RenderSim Current => render ?? throw new InvalidOperationException("Call RenderReset first");
}

/// <summary>렌더 경로용 이동 시뮬레이션. 엔티티 N개(위치·속도·진영), [-1,1] 상자 안에서 반사한다.</summary>
[SupportedOSPlatform("browser")]
public sealed class RenderSim : IDisposable
{
    private readonly World world;
    private Entity[] scratch;
    private readonly double[] packed;
    private readonly double[] pinned;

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
        // double은 참조를 담지 않아 POH에 둘 수 있다. pinned 배열은 GC가 옮기지 않으므로 주소를 JS에 넘겨 둬도 된다.
        pinned = GC.AllocateArray<double>(n * 2, pinned: true);
    }

    public double[] Pinned => pinned;

    public unsafe int PinnedAddress
    {
        get
        {
            // 안전성: pinned는 POH 배열이라 fixed 블록 밖에서도 주소가 바뀌지 않는다. 32비트 WASM 주소라 int에 들어간다.
            fixed (double* p = pinned) return (int)(nint)p;
        }
    }

    public double StepEach()
    {
        const float dt = 1f / 60f;
        double sum = 0;
        foreach (var row in world.Each<Position, Velocity, Faction>())
        {
            ref var p = ref row.Item1;
            ref var v = ref row.Item2;
            float s = row.Item3.Id == 0 ? 0.5f : 1f;
            p.X += v.X * dt * s; p.Y += v.Y * dt * s;
            if (p.X > 1) { p.X = 2 - p.X; v.X = -v.X; } else if (p.X < -1) { p.X = -2 - p.X; v.X = -v.X; }
            if (p.Y > 1) { p.Y = 2 - p.Y; v.Y = -v.Y; } else if (p.Y < -1) { p.Y = -2 - p.Y; v.Y = -v.Y; }
            sum += p.X;
        }
        return sum;
    }

    public void PackEach(double[] target)
    {
        int i = 0;
        foreach (var row in world.Each<Position>())
        {
            if (i * 2 + 1 >= target.Length) break;
            ref readonly var p = ref row.Item1;
            target[i * 2] = p.X; target[i * 2 + 1] = p.Y;
            i++;
        }
    }

    // 내부 저장소를 직접 읽는 프로토타입(InternalsVisibleTo). 공개 API가 아니다. 아키타입 청크의 Position 열은 빽빽해서 존재 마스크가 없다(0을 넘긴다).
    public unsafe int DrawPages()
    {
        var cache = world.CacheOf<Position>();
        int calls = 0;
        for (int m = 0; m < cache.Count; m++)
        {
            var archetype = cache.Matches[m];
            int column = cache.Columns[m];
            for (int c = 0; c < archetype.ChunkCount; c++)
            {
                var chunk = archetype.Chunks[c]!;
                // 안전성: fixed가 동기 JS 호출 동안 열 배열을 고정한다. JS는 그 호출 안에서만 주소를 읽는다.
                fixed (Position* pos = (Position[])chunk.Columns[column])
                    BenchApi.PaintPage((int)(nint)pos, 0, chunk.Count);
                calls++;
            }
        }
        return calls;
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
