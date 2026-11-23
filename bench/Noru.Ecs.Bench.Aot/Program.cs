using Noru.Ecs.Bench;

// 사용: Noru.Ecs.Bench.Aot [out.json] [mode]
// PublishAot=true 프로젝트는 dotnet run(JIT)에서도 RuntimeFeature.IsDynamicCodeSupported가 false라 실행 방식을 자동 판별할 수 없다.
// 그래서 mode는 호출하는 쪽(bench/scripts/aot.ps1)이 넘긴다.
RunnerMain.Run(args.Length > 0 ? args[0] : null, args.Length > 1 ? args[1] : "unspecified");
