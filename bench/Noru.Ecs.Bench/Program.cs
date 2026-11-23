using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Exporters;
using BenchmarkDotNet.Exporters.Json;
using BenchmarkDotNet.Jobs;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Toolchains.InProcess.Emit;
using Noru.Ecs.Bench;

// 사용법:
//   dotnet run -c Release --project bench/Noru.Ecs.Bench -- --filter *            (BenchmarkDotNet 전체)
//   dotnet run -c Release --project bench/Noru.Ecs.Bench -- --filter *Move*       (일부)
//   dotnet run -c Release --project bench/Noru.Ecs.Bench -- runner [out.json]     (WASM/AOT와 같은 단순 러너)
if (args.Length > 0 && args[0] == "runner")
{
    RunnerMain.Run(args.Length > 1 ? args[1] : null, "coreclr-jit");
    return;
}

var job = Job.Default
    .WithLaunchCount(1)
    .WithWarmupCount(6)
    .WithIterationCount(20)
    // BenchmarkDotNet 0.15.8은 .NET 11 런타임을 인식하지 못해(GetRuntimeVersion NotRecognized) 별도 프로세스 툴체인이 실패한다.
    // 같은 프로세스에서 도는 InProcessEmit 툴체인으로 잰다. 벤치마크마다 프로세스가 분리되지 않는다는 점이 차이다.
    .WithToolchain(InProcessEmitToolchain.Instance)
    .WithId("InProcess");
var config = ManualConfig.CreateEmpty()
    .AddJob(job)
    .AddDiagnoser(MemoryDiagnoser.Default)
    .AddColumnProvider(DefaultColumnProviders.Instance)
    .AddColumn(StatisticColumn.Median, StatisticColumn.P95, StatisticColumn.Min, StatisticColumn.Max)
    .AddExporter(MarkdownExporter.GitHub, JsonExporter.Full)
    .AddLogger(BenchmarkDotNet.Loggers.ConsoleLogger.Default)
    .WithSummaryStyle(SummaryStyle.Default.WithRatioStyle(RatioStyle.Trend))
    .WithArtifactsPath(Path.Combine(FindRepoRoot(), "artifacts", "bench", "native"));
BenchmarkSwitcher.FromAssembly(typeof(Move).Assembly).Run(args, config);

static string FindRepoRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    while (dir != null && !File.Exists(Path.Combine(dir.FullName, "global.json"))) dir = dir.Parent;
    return dir?.FullName ?? Directory.GetCurrentDirectory();
}
