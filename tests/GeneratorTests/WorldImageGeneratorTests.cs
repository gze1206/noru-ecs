using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Noru.Ecs.Generators;
using static Check;

static class WorldImageGeneratorTests
{
    public static IEnumerable<(string, Action)> All() => new (string, Action)[]
    {
        ("world-image-layout-diagnostics", Diagnostics),
        ("world-image-type-list-generation", TypeList),
        ("world-image-type-list-invalid", InvalidList),
        ("world-image-type-list-partial-declarations", PartialDeclarations),
        ("parallel-job-context-cannot-be-field", ParallelContextCannotBeField),
    };

    // GH-28 AC-3: 작업 문맥의 필드 저장을 컴파일 오류로 거부한다.
    // GH-21 AC-39: ref struct 작업 문맥은 일반 객체의 필드에 저장할 수 없다.
    static void ParallelContextCannotBeField()
    {
        var compilation = Harness.Compilation("using Noru.Ecs; class Escape { public ParallelChunk<int> Value; }");
        True(compilation.GetDiagnostics().Any(d => d.Id == "CS8345"));
    }

    // GH-21 AC-35, GH-21 AC-48
    static void Diagnostics()
    {
        var type = typeof(EachSystemGenerator).Assembly.GetType("Noru.Ecs.Generators.WorldImageGenerator");
        if (type == null) throw new Exception("WorldImageGenerator is missing");
        var generator = (IIncrementalGenerator)Activator.CreateInstance(type)!;
        string input = @"using System; using System.Runtime.InteropServices; using Noru.Ecs;
            struct Good { public int A; public int B; }
            struct Pair<T> where T : unmanaged { public T A; public T B; }
            struct Reference { public object Value; }
            struct Padded { public byte A; public int B; }
            struct External { public Guid Value; }
            struct EntityReference { public Entity Value; }
            struct NestedEntityReference { public EntityReference Value; }
            struct EntityPadding { public Entity Value; public byte Extra; }
            struct NestedReference { public Reference Value; }
            struct TailPadding { public int A; public byte B; }
            struct Cycle { public Cycle Value; }
            unsafe struct Fixed { public fixed int Values[2]; }
            [StructLayout(LayoutKind.Sequential, Pack = 1)] struct Packed { public int A; }
            [StructLayout(LayoutKind.Sequential, Pack = 0)] struct PackDefault { public int A; }
            [StructLayout(LayoutKind.Explicit, Size = 4)] struct Explicit { [FieldOffset(0)] public int A; }
            [WorldImageComponent(typeof(Good), ""good"")]
            [WorldImageComponent(typeof(Pair<int>), ""pair"")]
            [WorldImageComponent(typeof(Reference), ""reference"")]
            [WorldImageComponent(typeof(Padded), ""padded"")]
            [WorldImageComponent(typeof(External), ""external"")]
            [WorldImageComponent(typeof(EntityReference), ""entity-reference"")]
            [WorldImageComponent(typeof(NestedEntityReference), ""nested-entity"")]
            [WorldImageComponent(typeof(EntityPadding), ""entity-padding"")]
            [WorldImageComponent(typeof(NestedReference), ""nested"")]
            [WorldImageComponent(typeof(TailPadding), ""tail"")]
            [WorldImageComponent(typeof(Cycle), ""cycle"")]
            [WorldImageComponent(typeof(Fixed), ""fixed"")]
            [WorldImageComponent(typeof(Packed), ""packed"")]
            [WorldImageComponent(typeof(PackDefault), ""default-pack"")]
            [WorldImageComponent(typeof(Explicit), ""explicit"")]
            static partial class Types { }";
        var compilation = Harness.Compilation(input);
        var driver = CSharpGeneratorDriver.Create(new[] { generator.AsSourceGenerator() }, parseOptions: Harness.Parse);
        driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics);
        var errors = diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
        Equal(11, errors.Length);
        foreach (var name in new[] { "Reference", "Padded", "External", "EntityPadding", "NestedReference", "TailPadding", "Cycle", "Fixed", "Packed", "PackDefault", "Explicit" })
            True(errors.Any(d => d.GetMessage().Contains(name, StringComparison.Ordinal)), name);
        True(errors.Any(d => d.Id == "NORU016" && d.GetMessage().Contains("External", StringComparison.Ordinal)));
        True(!errors.Any(d => d.GetMessage().Contains("EntityReference", StringComparison.Ordinal)));
        True(errors.Any(d => d.Id == "NORU015" && d.GetMessage().Contains("EntityPadding", StringComparison.Ordinal)));
        True(!errors.Any(d => d.GetMessage().Contains("Good", StringComparison.Ordinal)));
        True(!errors.Any(d => d.GetMessage().Contains("Pair", StringComparison.Ordinal)));
    }

    // GH-21 AC-34, GH-21 AC-53
    static void TypeList()
    {
        var type = typeof(EachSystemGenerator).Assembly.GetType("Noru.Ecs.Generators.WorldImageGenerator")!;
        var generator = (IIncrementalGenerator)Activator.CreateInstance(type)!;
        var compilation = Harness.Compilation(@"using Noru.Ecs;
            namespace Game {
                public struct Position { public int X; }
                public struct Marker { public int Value; }
                [WorldImageComponent(typeof(Position), ""position"")]
                [WorldImageComponent(typeof(Marker), ""marker"", false)]
                public static partial class ImageTypes { }
            }");
        var driver = CSharpGeneratorDriver.Create(new[] { generator.AsSourceGenerator() }, parseOptions: Harness.Parse);
        driver = (CSharpGeneratorDriver)driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        True(!diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error));
        var generated = driver.GetRunResult().Results.Single().GeneratedSources;
        Equal(1, generated.Length);
        var source = generated[0].SourceText.ToString();
        Contains(source, "position"); Contains(source, "marker");
        True(!output.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error), "generated registry must compile");
    }

    static void InvalidList()
    {
        var type = typeof(EachSystemGenerator).Assembly.GetType("Noru.Ecs.Generators.WorldImageGenerator")!;
        var generator = (IIncrementalGenerator)Activator.CreateInstance(type)!;
        var compilation = Harness.Compilation(@"using Noru.Ecs;
            struct A { public int X; } struct B { public int X; }
            [WorldImageComponent(typeof(A), ""same"")]
            [WorldImageComponent(typeof(B), ""same"")]
            static partial class DuplicateName { }
            [WorldImageComponent(typeof(A), ""first"")]
            [WorldImageComponent(typeof(A), ""second"")]
            static partial class DuplicateType { }
            [WorldImageComponent(typeof(A), """")]
            static partial class EmptyName { }
            [WorldImageComponent(typeof(A), ""a"")]
            static class NotPartial { }");
        var driver = CSharpGeneratorDriver.Create(new[] { generator.AsSourceGenerator() }, parseOptions: Harness.Parse);
        driver.RunGeneratorsAndUpdateCompilation(compilation, out _, out var diagnostics);
        Equal(3, diagnostics.Count(d => d.Id == "NORU018"));
        Equal(1, diagnostics.Count(d => d.Id == "NORU017"));
    }

    static void PartialDeclarations()
    {
        var type = typeof(EachSystemGenerator).Assembly.GetType("Noru.Ecs.Generators.WorldImageGenerator")!;
        var generator = (IIncrementalGenerator)Activator.CreateInstance(type)!;
        var compilation = Harness.Compilation(@"using Noru.Ecs;
            struct A { public int X; } struct B { public int X; }
            [WorldImageComponent(typeof(A), ""a"")] static partial class Types { }
            [WorldImageComponent(typeof(B), ""b"")] static partial class Types { }");
        var driver = CSharpGeneratorDriver.Create(new[] { generator.AsSourceGenerator() }, parseOptions: Harness.Parse);
        driver = (CSharpGeneratorDriver)driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        True(!diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error));
        var sources = driver.GetRunResult().Results.Single().GeneratedSources;
        Equal(1, sources.Length);
        var generated = sources[0].SourceText.ToString();
        Contains(generated, "\"a\""); Contains(generated, "\"b\"");
        True(!output.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error));
    }
}
