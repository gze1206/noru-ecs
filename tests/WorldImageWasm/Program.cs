using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;

Console.WriteLine("World image WASM hash ready");

[SupportedOSPlatform("browser")]
public static partial class ImageHashApi
{
    [JSExport]
    public static string Hash() => WorldImageHashScenario.Run();
}
