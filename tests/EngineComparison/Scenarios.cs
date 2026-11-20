namespace EngineComparison;

public enum Verdict { Pass, Fail, Info }
public sealed record ScenarioResult(string Name, Verdict Verdict, string Notes);

public static class Scenarios
{
    /// <summary>예외는 삼키지 않고 문자열로 기록한다. 엔진이 stale 입력을 어떻게 다뤘는지 관측하기 위함이다.</summary>
    private static string Try(Action a)
    {
        try { a(); return "ok"; }
        catch (Exception ex) { return Describe(ex); }
    }

    private static string Try<T>(Func<T> f)
    {
        try { return f()?.ToString() ?? "null"; }
        catch (Exception ex) { return Describe(ex); }
    }

    private static string Describe(Exception ex)
    {
        var m = ex.Message.Replace('\n', ' ');
        return "throws " + ex.GetType().Name + (m.Length == 0 ? "" : $"({(m.Length > 60 ? m[..60] + "…" : m)})");
    }

    private static bool Alive(IWorld w, Handle h)
    {
        try { return w.IsAlive(h); } catch { return false; }
    }

    private static int? Num(IWorld w, Handle h)
    {
        try { return w.TryGetNum(h, out var v) ? v : null; } catch { return null; }
    }

    public static IEnumerable<Func<IEngine, ScenarioResult>> All() => new Func<IEngine, ScenarioResult>[]
    {
        StaleAfterReuse, CrossWorld, GenerationChurn, DeferredStale, OrderedCommands, RemoveThenSetOrdering,
        DestroyDuringIteration, CreateDuringIteration, Intersection, DefaultHandle, UseAfterDispose,
    };

    private static ScenarioResult Run(string name, Func<(Verdict, string)> body)
    {
        try { var (v, n) = body(); return new(name, v, n); }
        catch (Exception ex) { return new(name, Verdict.Fail, "scenario threw " + ex.GetType().Name + ": " + ex.Message); }
    }

    // 파괴 후 슬롯이 재사용된 뒤, 옛 핸들의 모든 연산이 새 개체를 건드리지 않아야 한다.
    public static ScenarioResult StaleAfterReuse(IEngine eng) => Run("stale-after-reuse", () =>
    {
        using var w = eng.CreateWorld(8);
        var e = w.Create(); w.SetNum(e, 1); w.Destroy(e);
        var n = w.Create(); w.SetNum(n, 2);
        var staleAlive = Try(() => w.IsAlive(e));
        var staleGet = Try(() => w.TryGetNum(e, out _));
        var staleSet = Try(() => w.SetNum(e, 99));
        var staleRemove = Try(() => w.RemoveNum(e));
        var staleDestroy = Try(() => w.Destroy(e));
        var intact = Alive(w, n) && Num(w, n) == 2;
        var notes = $"IsAlive={staleAlive}; Get={staleGet}; Set={staleSet}; Remove={staleRemove}; Destroy={staleDestroy}; 새 개체 보존={intact}";
        return (intact && staleAlive != "True" ? Verdict.Pass : Verdict.Fail, notes);
    });

    // 다른 world의 핸들이 내 world(b)의 개체를 건드리면 안 된다. 핸들이 자기 world를 직접 들고 있는 엔진은
    // b를 거쳐 호출해도 원래 world(a)에서 동작하므로, a 쪽 변화는 오염이 아니라 기록 대상이다.
    public static ScenarioResult CrossWorld(IEngine eng) => Run("cross-world", () =>
    {
        using var a = eng.CreateWorld(8);
        using var b = eng.CreateWorld(8);
        var e = a.Create(); a.SetNum(e, 1);
        var f = b.Create(); b.SetNum(f, 5);
        var alive = Try(() => b.IsAlive(e));
        var set = Try(() => b.SetNum(e, 99));
        var destroy = Try(() => b.Destroy(e));
        var bIntact = Alive(b, f) && Num(b, f) == 5;
        var aState = Alive(a, e) ? $"a의 e 생존(값 {Num(a, e)?.ToString() ?? "없음"})" : "a의 e 파괴됨";
        return (bIntact ? Verdict.Pass : Verdict.Fail, $"b.IsAlive(a의 핸들)={alive}; Set={set}; Destroy={destroy}; b의 개체 보존={bIntact}; {aState}");
    });

    // 한 슬롯을 30만 번 재사용해도 엔진의 IsAlive가 옛 세대 핸들을 살아 있다고 답하면 안 된다(8/16bit 세대 경계 포함).
    // 수명 검사가 없는 연산(Get/Set)은 여기서 보지 않는다. 그건 stale-after-reuse의 몫이다.
    public static ScenarioResult GenerationChurn(IEngine eng) => Run("generation-churn", () =>
    {
        const int N = 300_000;
        int[] keepAt = [0, 1, 255, 256, 257, 65535, 65536, 65537];
        using var w = eng.CreateWorld(1);
        var kept = new List<(int At, Handle H)>();
        for (int i = 0; i < N; i++)
        {
            var h = w.Create();
            foreach (var (at, old) in kept)
            {
                if (Alive(w, old))
                    return (Verdict.Fail, $"{i}번째 재사용에서 {at}번째 세대의 옛 핸들을 IsAlive가 살아 있다고 답함");
            }
            if (Array.IndexOf(keepAt, i) >= 0) kept.Add((i, h));
            w.Destroy(h);
        }
        return (Verdict.Pass, $"{N}회 재사용 동안 옛 핸들 {kept.Count}개 모두 IsAlive=false 유지");
    });

    // 명령을 기록한 뒤 그 개체가 파괴·재사용되면, flush가 새 개체나 다른 개체를 건드리면 안 된다.
    public static ScenarioResult DeferredStale(IEngine eng) => Run("deferred-stale", () =>
    {
        using var w = eng.CreateWorld(8);
        using var q = w.CreateBuffer();
        var e = w.Create();
        var survivor = w.Create();
        w.SetNum(survivor, 22);
        q.SetNum(e, 7); q.RemoveNum(e); q.Destroy(e);
        w.Destroy(e);
        var repl = w.Create(); w.SetNum(repl, 11);
        var replBefore = Alive(w, repl) ? Num(w, repl)?.ToString() ?? "컴포넌트 없음" : "파괴됨";
        var flush = Try(q.Flush);
        var replAfter = Alive(w, repl) ? Num(w, repl)?.ToString() ?? "컴포넌트 없음" : "파괴됨";
        var intact = Alive(w, repl) && Num(w, repl) == 11 && Alive(w, survivor) && Num(w, survivor) == 22;
        return (intact ? Verdict.Pass : Verdict.Fail, $"Flush={flush}; 새 개체 flush 전={replBefore} → 후={replAfter}(기대 11); 생존자={Num(w, survivor)?.ToString() ?? "없음"}(기대 22)");
    });

    // 같은 개체에 대한 Set→Remove→Set이 기록 순서대로 적용되어 최종값 2가 되어야 한다.
    public static ScenarioResult OrderedCommands(IEngine eng) => Run("ordered-commands", () =>
    {
        using var w = eng.CreateWorld(8);
        using var q = w.CreateBuffer();
        var e = w.Create();
        q.SetNum(e, 1); q.RemoveNum(e); q.SetNum(e, 2);
        var before = Num(w, e);
        var flush = Try(q.Flush);
        var after = Num(w, e);
        return (before is null && after == 2 ? Verdict.Pass : Verdict.Fail, $"flush 전={before?.ToString() ?? "없음"}; Flush={flush}; flush 후={after?.ToString() ?? "없음"}(기대 2)");
    });

    // 이미 가진 컴포넌트를 Remove→Set 순서로 기록했을 때 기록 순서대로 재생되는지(최종값 2). 종류별로 묶어 재생하는 엔진이면 다르게 나온다.
    public static ScenarioResult RemoveThenSetOrdering(IEngine eng) => Run("remove-then-set-ordering", () =>
    {
        using var w = eng.CreateWorld(8);
        using var q = w.CreateBuffer();
        var e = w.Create(); w.SetNum(e, 1);
        q.RemoveNum(e); q.SetNum(e, 2);
        var flush = Try(q.Flush);
        var after = Num(w, e);
        return (after == 2 ? Verdict.Pass : Verdict.Fail, $"Flush={flush}; flush 후={after?.ToString() ?? "없음"}(기대 2, 기록 순서 Remove→Set)");
    });

    // 엔진 자체 순회 중 현재 개체를 파괴하는 사용 패턴. 예외든 완료든 관측해 기록한다.
    public static ScenarioResult DestroyDuringIteration(IEngine eng) => Run("destroy-during-iteration", () =>
    {
        using var w = eng.CreateWorld(16);
        for (int i = 0; i < 6; i++) w.SetNum(w.Create(), i);
        int visited = 0;
        var r = Try(() => w.ForEachNum(h => { visited++; w.Destroy(h); }));
        var left = Try(w.CountNum);
        var ok = r == "ok" && visited == 6 && left == "0";
        return (ok ? Verdict.Pass : Verdict.Info, $"순회={r}; 방문={visited}(기대 6); 남은 개체={left}(기대 0)");
    });

    // 엔진 자체 순회 중 새 개체를 만드는 사용 패턴.
    public static ScenarioResult CreateDuringIteration(IEngine eng) => Run("create-during-iteration", () =>
    {
        using var w = eng.CreateWorld(32);
        for (int i = 0; i < 6; i++) w.SetNum(w.Create(), i);
        int visited = 0;
        var r = Try(() => w.ForEachNum(h => { if (visited++ < 6) w.SetNum(w.Create(), 100 + visited); }));
        var count = Try(w.CountNum);
        var ok = r == "ok" && count == "12";
        return (ok ? Verdict.Pass : Verdict.Info, $"순회={r}; 방문={visited}; 최종 개체={count}(기대 12)");
    });

    public static ScenarioResult Intersection(IEngine eng) => Run("two-component-query", () =>
    {
        using var w = eng.CreateWorld(8);
        var a = w.Create(); w.SetNum(a, 1);
        var b = w.Create(); w.SetNum(b, 2); w.SetReal(b, 2f);
        var c = w.Create(); w.SetReal(c, 3f);
        int both = w.CountNumAndReal(), num = w.CountNum();
        return (both == 1 && num == 2 ? Verdict.Pass : Verdict.Fail, $"Num와 Real 교집합={both}(기대 1); Num={num}(기대 2)");
    });

    // 기본값 핸들이 아무 것도 건드리지 않고 죽은 것으로 판정되어야 한다.
    public static ScenarioResult DefaultHandle(IEngine eng) => Run("default-handle", () =>
    {
        using var w = eng.CreateWorld(8);
        var live = w.Create(); w.SetNum(live, 3);
        var alive = Try(() => w.IsAlive(default));
        var set = Try(() => w.SetNum(default, 9));
        var destroy = Try(() => w.Destroy(default));
        var intact = Alive(w, live) && Num(w, live) == 3;
        return (intact && alive != "True" ? Verdict.Pass : Verdict.Fail, $"IsAlive={alive}; Set={set}; Destroy={destroy}; 생존 개체 보존={intact}");
    });

    // 정답이 정해진 계약이 아니라 관측이다. 엔진이 world 폐기 뒤 호출을 어떻게 다루는지 기록한다.
    public static ScenarioResult UseAfterDispose(IEngine eng) => Run("use-after-dispose", () =>
    {
        var w = eng.CreateWorld(8);
        var e = w.Create();
        w.Dispose();
        return (Verdict.Info, $"IsAlive={Try(() => w.IsAlive(e))}; Create={Try(() => w.Create())}; SetNum={Try(() => w.SetNum(e, 1))}");
    });
}
