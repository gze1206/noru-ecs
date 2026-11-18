using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using PresentationEcs.BrowserSample;

Console.WriteLine("PresentationEcs browser runtime ready");

[SupportedOSPlatform("browser")]
public static partial class VisualApi
{
    private static Simulation? simulation;
    [JSExport] public static void Reset(int count,int seed)
    {
        var next=new Simulation(count,unchecked((uint)seed));
        simulation?.Dispose(); simulation=next;
    }
    [JSExport] public static void Step(double dt)=>Current.Step(dt);
    [JSExport] public static double[] ReadPacked()=>Current.Pack();
    [JSExport] public static void Dispose(){simulation?.Dispose();simulation=null;}
    private static Simulation Current=>simulation??throw new InvalidOperationException("Call Reset first");
}
