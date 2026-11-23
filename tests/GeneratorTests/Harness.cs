using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Noru.Ecs;
using Noru.Ecs.Generators;

/// <summary>입력 소스를 컴파일해 생성기를 돌리는 도우미. 참조는 현재 런타임의 플랫폼 어셈블리 + Noru.Ecs다.</summary>
static class Harness
{
    static readonly ImmutableArray<MetadataReference> References = LoadReferences();

    static ImmutableArray<MetadataReference> LoadReferences()
    {
        var paths = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p).StartsWith("System.", StringComparison.Ordinal) || Path.GetFileName(p) is "mscorlib.dll" or "netstandard.dll")
            .Append(typeof(World).Assembly.Location);
        return paths.Distinct().Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToImmutableArray();
    }

    public static readonly CSharpParseOptions Parse = new(LanguageVersion.CSharp9);

    public static CSharpCompilation Compilation(params string[] sources) => Compilation(Parse, sources);

    static CSharpCompilation Compilation(CSharpParseOptions parse, string[] sources) =>
        CSharpCompilation.Create("Input", sources.Select((s, i) => CSharpSyntaxTree.ParseText(s, parse, path: $"Input{i}.cs")),
            References, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    public sealed record Result(GeneratorDriverRunResult Run, Compilation Output, ImmutableArray<Diagnostic> GeneratorDiagnostics, ImmutableArray<Diagnostic> CompileDiagnostics)
    {
        public string[] Ids => GeneratorDiagnostics.Select(d => d.Id).ToArray();
        public string Source(int index = 0) => Run.Results[0].GeneratedSources[index].SourceText.ToString();
        public int SourceCount => Run.Results[0].GeneratedSources.Length;
        public IEnumerable<Diagnostic> CompileErrors => CompileDiagnostics.Where(d => d.Severity == DiagnosticSeverity.Error);
    }

    public static GeneratorDriver Driver(CSharpParseOptions? parse = null) =>
        CSharpGeneratorDriver.Create(new[] { new EachSystemGenerator().AsSourceGenerator() }, parseOptions: parse ?? Parse,
            driverOptions: new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));

    public static Result Run(params string[] sources) => Run(LanguageVersion.CSharp9, sources);

    /// <summary>입력은 기본으로 C# 9(Unity가 쓰는 판)로 컴파일한다. 생성 코드도 그 판에서 컴파일돼야 한다.</summary>
    public static Result Run(LanguageVersion version, params string[] sources)
    {
        var parse = new CSharpParseOptions(version);
        var compilation = Compilation(parse, sources);
        var driver = Driver(parse).RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        return new Result(driver.GetRunResult(), output, diagnostics, output.GetDiagnostics());
    }

    /// <summary>오류 없이 컴파일되는지 확인한다(경고는 허용하지 않는다: 생성 코드가 경고를 내면 안 된다).</summary>
    public static void CompilesClean(Result r)
    {
        var bad = r.CompileDiagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).ToList();
        if (bad.Count > 0 || r.GeneratorDiagnostics.Length > 0)
            throw new Exception("compile diagnostics: " + string.Join(" | ", bad.Concat(r.GeneratorDiagnostics)));
    }

    public const string Components = """
        using Noru.Ecs;
        namespace Game
        {
            public struct Position { public float X, Y; }
            public struct Velocity { public float X, Y; }
            public struct Health { public float Value; }
            public struct Faction { public int Id; }
            public struct Dead { }
        }
        """;
}
