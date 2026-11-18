using PresentationEcs.BrowserSample;
using var a=new Simulation(64,42); using var b=new Simulation(64,42);
Check(a.Pack().Length==128);
Check(a.Pack().SequenceEqual(b.Pack()));
var before=a.Pack().ToArray();
for(int i=0;i<120;i++){a.Step(1.0/60);b.Step(1.0/60);}
Check(a.Pack().SequenceEqual(b.Pack()));
Check(!a.Pack().SequenceEqual(before));
Check(a.Pack().All(x=>x>=-1&&x<=1));
Throws(()=>new Simulation(0,42)); Throws(()=>a.Step(double.NaN)); Throws(()=>a.Step(-1)); Throws(()=>a.Step(1));
a.Dispose(); Throws(()=>a.Step(0)); Throws(()=>a.Pack());
Console.WriteLine("PASS deterministic managed simulation, bounds, packed data and disposal");
static void Check(bool c){if(!c)throw new Exception("Assertion failed");}
static void Throws(Action f){try{f();}catch(ArgumentException){return;}catch(ObjectDisposedException){return;}throw new Exception("Expected rejection");}
