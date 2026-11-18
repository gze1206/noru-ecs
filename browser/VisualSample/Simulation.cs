namespace PresentationEcs.BrowserSample;

// Host sample, not an ECS library subsystem. Position/velocity are generic visual data.
public sealed class Simulation : IDisposable
{
    private readonly World world;
    private readonly Entity[] entities;
    private readonly double[] packed;
    private bool disposed;
    private struct Point { public double X,Y,Vx,Vy; }
    public Simulation(int count,uint seed)
    {
        if(count is <1 or >50000) throw new ArgumentOutOfRangeException(nameof(count));
        world=new World(count);
        entities=new Entity[count];
        packed=new double[count*2];
        double Next() { seed=unchecked(seed*1664525u+1013904223u); return seed/4294967296.0; }
        for(int i=0;i<count;i++)
        {
            var e=world.Create(); entities[i]=e;
            world.Set(e,new Point {X=Next()*2-1,Y=Next()*2-1,Vx=Next()*.4-.2,Vy=Next()*.4-.2});
        }
    }
    public void Step(double dt)
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        if(!double.IsFinite(dt)||dt<0||dt>.05) throw new ArgumentOutOfRangeException(nameof(dt));
        foreach(var e in entities)
        {
            if(!world.TryGet<Point>(e,out var p)) throw new InvalidOperationException("Lost sample point");
            p.X+=p.Vx*dt; p.Y+=p.Vy*dt;
            if(p.X>1){p.X=2-p.X;p.Vx=-p.Vx;}else if(p.X< -1){p.X=-2-p.X;p.Vx=-p.Vx;}
            if(p.Y>1){p.Y=2-p.Y;p.Vy=-p.Vy;}else if(p.Y< -1){p.Y=-2-p.Y;p.Vy=-p.Vy;}
            world.Set(e,p);
        }
    }
    // Reuses managed array; JSExport array marshaling still copies to JavaScript.
    public double[] Pack()
    {
        ObjectDisposedException.ThrowIf(disposed,this);
        for(int i=0;i<entities.Length;i++)
        {
            world.TryGet<Point>(entities[i],out var p);
            packed[i*2]=p.X;packed[i*2+1]=p.Y;
        }
        return packed;
    }
    public void Dispose(){if(disposed)return;disposed=true;world.Dispose();}
}
