using PresentationEcs;
var tests = new (string, Action)[] {
    ("copy-query-and-intersection",() =>
    {
        using var w = new World(4);
        var a=w.Create(); var b=w.Create(); var c=w.Create();
        w.Set(a,1); w.Set(b,2); w.Set(c,3);
        w.Set(b,2f); w.Set(c,3f);
        Check(w.Query<int,float>().SequenceEqual(new[]{b,c}));
        Check(w.Query<int,int>().SequenceEqual(w.Query<int>()));
        Check(w.Query<int,double>().Length==0);
        Check(w.CopyQuery<int>(Span<Entity>.Empty)==3);
        var buffer=new Entity[4]; buffer[3]=a;
        Check(w.CopyQuery<int>(buffer.AsSpan(0,1))==3&&buffer[0]==a&&buffer[1]==default);
        Check(w.CopyQuery<int>(buffer)==3&&buffer[2]==c&&buffer[3]==a);
        Check(w.Remove<float>(b)&&w.Query<int,float>().SequenceEqual(new[]{c}));
        Check(w.Destroy(a)); var reused=w.Create(); w.Set(reused,9);
        Check(w.CopyQuery<int>(buffer)==3&&buffer[0]==reused&&!w.IsAlive(a));
        Check(w.CopyQuery<double>(buffer)==0&&buffer[0]==reused);
        for(int i=0;i<100;i++) w.CopyQuery<int>(buffer);
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<1000;i++) w.CopyQuery<int>(buffer);
        Check(GC.GetAllocatedBytesForCurrentThread()==before);
        w.Dispose();
        Throws<ObjectDisposedException>(()=>w.CopyQuery<int>(buffer));
        Throws<ObjectDisposedException>(()=>w.Query<int,float>());
    }),
    ("capacity",() =>
    {
        Throws<ArgumentOutOfRangeException>(()=>new World(0));
        Throws<ArgumentOutOfRangeException>(()=>new World(-1));
        Throws<ArgumentOutOfRangeException>(()=>new World(int.MaxValue));
        Throws<ArgumentOutOfRangeException>(()=>new World(1,0));
        using var w=new World(1);
        w.Create();
        Throws<InvalidOperationException>(()=>w.Create());
    }),
    ("identity-reuse-cross-world",() =>
    {
        using var a=new World(2);
        using var b=new World(2);
        var e=a.Create();
        var survivor=a.Create();
        Check(a.Count==2 && a.IsAlive(e));
        Check(!b.IsAlive(e)&&!b.Destroy(e)&&!b.Remove<int>(e));
        Throws<ArgumentException>(()=>b.Set(e,1));
        Check(a.Destroy(e));
        var replacement=a.Create();
        Check(replacement.Index==e.Index&&replacement.Generation!=e.Generation);
        Check(!a.IsAlive(e)&&a.IsAlive(replacement)&&a.IsAlive(survivor));
        Check(!a.Destroy(e));
        Check(a.Count==2);
    }),
    ("retirement",() =>
    {
        using var w=new World(1,2);
        var old=w.Create();
        Check(w.Destroy(old));
        var last=w.Create();
        Check(last.Generation==2);
        Check(w.Destroy(last));
        Check(w.Count==0&&!w.IsAlive(old)&&!w.IsAlive(last));
        Throws<InvalidOperationException>(()=>w.Create());
    }),
    ("components-snapshot-order",() =>
    {
        using var w=new World(3);
        var a=w.Create();
        var b=w.Create();
        var c=w.Create();
        w.Set(c,3);
        w.Set(a,1);
        w.Set(b,2);
        w.Set(a,10);
        Check(w.TryGet<int>(a,out var x)&&x==10);
        Check(!w.TryGet<float>(a,out _));
        var snapshot=w.Query<int>();
        Check(snapshot.SequenceEqual(new[]{a,b,c}));
        Check(w.Remove<int>(b)&&!w.Remove<int>(b));
        Check(w.Destroy(a));
        var fresh=w.Create();
        Check(!w.TryGet<int>(fresh,out _));
        w.Set(fresh,4);
        Check(snapshot.SequenceEqual(new[]{a,b,c})&&!w.IsAlive(snapshot[0]));
        Check(w.Query<int>().SequenceEqual(new[]{fresh,c}));
    }),
    ("invalid",() =>
    {
        using var w=new World();
        var valid=w.Create();
        foreach(var e in new[]{default(Entity),valid with {Index=-1},valid with {Index=int.MaxValue},valid with {Generation=0}}) { Check(!w.IsAlive(e)&&!w.Destroy(e)&&!w.Remove<int>(e)&&!w.TryGet<int>(e,out _));
        Throws<ArgumentException>(()=>w.Set(e,1));
        } } ),
    ("deferred-fifo",() =>
    {
        using var w=new World(2);
        using var foreign=new World();
        using var q=w.CreateCommandBuffer();
        var e=w.Create();
        var other=foreign.Create();
        q.Set(e,1);
        q.Remove<int>(e);
        q.Set(e,2);
        Check(q.Count==3&&!w.TryGet<int>(e,out _));
        Check(q.Flush()==new FlushReport(3,0));
        Check(w.TryGet<int>(e,out var x)&&x==2);
        q.Destroy(e);
        q.Set(e,3);
        q.Destroy(e);
        q.Set(other,4);
        q.Remove<int>(other);
        q.Destroy(other);
        Check(q.Flush()==new FlushReport(1,5));
        var replacement=w.Create();
        Check(!w.TryGet<int>(replacement,out _));
        Check(q.Count==0&&q.Flush()==new FlushReport(0,0));
    }),
    ("independent-clear",() =>
    {
        using var w=new World();
        using var a=w.CreateCommandBuffer();
        using var b=w.CreateCommandBuffer();
        var e=w.Create();
        a.Set(e,1);
        int value=2;
        b.Set(e,value);
        value=9;
        a.Clear();
        Check(a.Count==0&&b.Count==1);
        Check(a.Flush()==new FlushReport(0,0));
        Check(b.Flush()==new FlushReport(1,0));
        Check(w.TryGet<int>(e,out var x)&&x==2);
        a.Remove<float>(e);
        Check(a.Flush()==new FlushReport(0,1));
    }),
    ("stale-queued-reuse",() =>
    {
        using var w=new World(2);
        using var q=w.CreateCommandBuffer();
        var e=w.Create();
        var survivor=w.Create();
        q.Set(e,7);
        q.Remove<int>(e);
        q.Destroy(e);
        w.Destroy(e);
        var replacement=w.Create();
        w.Set(replacement,11);
        w.Set(survivor,22);
        Check(q.Flush()==new FlushReport(0,3));
        Check(w.TryGet<int>(replacement,out var a)&&a==11);
        Check(w.TryGet<int>(survivor,out var b)&&b==22);
        Check(w.Count==2);
    }),
    ("disposed",() =>
    {
        var w=new World();
        var e=w.Create();
        var q=w.CreateCommandBuffer();
        q.Dispose();
        q.Dispose();
        Throws<ObjectDisposedException>(()=>q.Set(e,1));
        Throws<ObjectDisposedException>(()=>q.Remove<int>(e));
        Throws<ObjectDisposedException>(()=>q.Destroy(e));
        Throws<ObjectDisposedException>(()=>q.Clear());
        Throws<ObjectDisposedException>(()=>q.Flush());
        Throws<ObjectDisposedException>(()=>{_=q.Count;});
        var live=w.CreateCommandBuffer();
        w.Dispose();
        w.Dispose();
        Throws<ObjectDisposedException>(()=>w.Create());
        Throws<ObjectDisposedException>(()=>w.IsAlive(e));
        Throws<ObjectDisposedException>(()=>w.Destroy(e));
        Throws<ObjectDisposedException>(()=>w.Set(e,1));
        Throws<ObjectDisposedException>(()=>w.Remove<int>(e));
        Throws<ObjectDisposedException>(()=>w.TryGet<int>(e,out _));
        Throws<ObjectDisposedException>(()=>w.Query<int>());
        Throws<ObjectDisposedException>(()=>w.CreateCommandBuffer());
        Throws<ObjectDisposedException>(()=>{_=w.Count;});
        Throws<ObjectDisposedException>(()=>live.Flush());
        Throws<ObjectDisposedException>(()=>live.Clear());
        Throws<ObjectDisposedException>(()=>live.Set(e,1));
        Throws<ObjectDisposedException>(()=>live.Remove<int>(e));
        Throws<ObjectDisposedException>(()=>live.Destroy(e));
        Throws<ObjectDisposedException>(()=>{_=live.Count;});
        live.Dispose();
    })
};
int failed = 0;
foreach (var (name, test) in tests) { try { test(); Console.WriteLine($"PASS {name}"); } catch (Exception ex) { failed++; Console.WriteLine($"FAIL {name}: {ex.Message}"); } }
Console.WriteLine($"{tests.Length - failed} passed; {failed} failed");
return failed == 0 ? 0 : 1;
static void Check(bool condition) { if (!condition) throw new Exception("Assertion failed"); }
static void Throws<T>(Action action) where T : Exception { try { action(); } catch (T) { return; } throw new Exception($"Expected {typeof(T).Name}"); }
