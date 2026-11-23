using Noru.Ecs.Bench;

// 사용: Noru.Ecs.Bench.Aot [out.json] [mode]                 (러너: 두 백엔드 나란히)
//       Noru.Ecs.Bench.Aot chunksweep [out.json] [mode]      (청크 크기 측정)
// PublishAot=true 프로젝트는 dotnet run(JIT)에서도 RuntimeFeature.IsDynamicCodeSupported가 false라 실행 방식을 자동 판별할 수 없다.
// 그래서 mode는 호출하는 쪽(bench/scripts/aot.ps1)이 넘긴다.
if (args.Length > 0 && args[0] == "chunksweep")
{
    Tools.ChunkSweep(args.Length > 1 ? args[1] : null, args.Length > 2 ? args[2] : "unspecified");
    return;
}
RunnerMain.Run(args.Length > 0 ? args[0] : null, args.Length > 1 ? args[1] : "unspecified");
