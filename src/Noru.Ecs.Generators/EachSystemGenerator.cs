using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Noru.Ecs.Generators;

/// <summary>
/// [EachSystem] 정적 메서드마다 같은 partial 형식에 Run{이름} 메서드를 만든다. Run은 world.Each&lt;...&gt;().Chunks()(제외가 있으면
/// EachWithout)로 구간을 돌며 구간 안 i마다 시스템 메서드를 부른다. 컴파일 타임 생성만 하고 생성 코드에 리플렉션은 없다.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class EachSystemGenerator : IIncrementalGenerator
{
    public const string AttributeName = "Noru.Ecs.EachSystemAttribute";
    private const string WorldType = "Noru.Ecs.World";
    private const string EntityType = "Noru.Ecs.Entity";

    /// <summary>증분성 시험이 단계 결과를 찾는 이름.</summary>
    public const string TrackingName = "EachSystemModels";

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var systems = context.SyntaxProvider
            .ForAttributeWithMetadataName(AttributeName,
                predicate: static (node, _) => node is MethodDeclarationSyntax,
                transform: static (ctx, ct) => Analyze(ctx, ct))
            .WithTrackingName(TrackingName);

        context.RegisterSourceOutput(systems.Collect(), static (spc, models) => Emit(spc, models));
    }

    private static void Emit(SourceProductionContext spc, ImmutableArray<SystemModel> models)
    {
        // 형식마다 파일 하나. 같은 형식 안 Run 이름 충돌(오버로드된 시스템 메서드 등)은 여기서 잡는다. 순서는 소스 위치 순이다.
        foreach (var group in models.GroupBy(m => m.TypeKey).OrderBy(g => g.Key, System.StringComparer.Ordinal))
        {
            var valid = new List<SystemModel>();
            var usedRunNames = new HashSet<string>();
            foreach (var model in group.OrderBy(m => m.Location.FilePath, System.StringComparer.Ordinal).ThenBy(m => m.Location.Span.Start))
            {
                foreach (var d in model.Diagnostics)
                    spc.ReportDiagnostic(Diagnostic.Create(Descriptors.Get(d.Id), d.Location.ToLocation(), d.Args.ToArray<object>()));
                if (!model.Valid) continue;
                if (model.RunNameTaken || !usedRunNames.Add(model.RunName))
                {
                    spc.ReportDiagnostic(Diagnostic.Create(Descriptors.NameConflict, model.Location.ToLocation(),
                        model.RunName, model.MethodName, model.Containers[model.Containers.Length - 1].Name));
                    continue;
                }
                valid.Add(model);
            }
            if (valid.Count == 0) continue;
            spc.AddSource(HintName(group.Key), Emitter.Render(valid));
        }
    }

    private static string HintName(string typeKey)
    {
        var chars = typeKey.Replace("global::", string.Empty).Select(c => char.IsLetterOrDigit(c) || c == '.' || c == '_' ? c : '_').ToArray();
        return new string(chars) + ".EachSystems.g.cs";
    }

    private static SystemModel Analyze(GeneratorAttributeSyntaxContext ctx, CancellationToken ct)
    {
        var syntax = (MethodDeclarationSyntax)ctx.TargetNode;
        var method = (IMethodSymbol)ctx.TargetSymbol;
        var type = method.ContainingType;
        var diagnostics = new List<DiagnosticInfo>();
        var methodLocation = LocationInfo.From(syntax.Identifier.GetLocation());
        string methodName = method.Name;

        void Report(DiagnosticDescriptor descriptor, Location? location, params string[] args) =>
            diagnostics.Add(new DiagnosticInfo(descriptor.Id, location is null ? methodLocation : LocationInfo.From(location), new EquatableArray<string>(args)));

        // 형식 조건
        if (!method.IsStatic) Report(Descriptors.NotStatic, null, methodName);
        if (!method.ReturnsVoid) Report(Descriptors.NotVoid, syntax.ReturnType.GetLocation(), methodName, method.ReturnType.ToDisplayString());
        bool generic = method.IsGenericMethod;
        var containers = new List<ContainerModel>();
        for (var t = type; t != null; t = t.ContainingType)
        {
            if (t.IsGenericType) generic = true;
            if (t.TypeKind is not (TypeKind.Class or TypeKind.Struct))
            {
                Report(Descriptors.BadContainer, null, methodName);
                break;
            }
            containers.Insert(0, new ContainerModel(Keyword(t), t.Name));
        }
        if (generic) Report(Descriptors.Generic, null, methodName);
        foreach (var decl in syntax.Ancestors().OfType<TypeDeclarationSyntax>())
        {
            if (!decl.Modifiers.Any(SyntaxKind.PartialKeyword))
            {
                Report(Descriptors.NotPartial, decl.Identifier.GetLocation(), decl.Identifier.ValueText, methodName);
                break;
            }
        }

        // 매개변수 분류: ref/in = 컴포넌트, 값 Entity = 핸들, 그 밖의 값 = 추가 인자(마지막 컴포넌트 뒤에만).
        var parameters = new List<ParameterModel>();
        var components = new List<string>();
        var componentSymbols = new List<ITypeSymbol>();
        int lastComponent = -1;
        for (int i = 0; i < method.Parameters.Length; i++)
            if (method.Parameters[i].RefKind is RefKind.Ref or RefKind.In or (RefKind)4 /* RefReadOnlyParameter (C# 12) */) lastComponent = i;
        bool sawEntity = false;
        for (int i = 0; i < method.Parameters.Length; i++)
        {
            ct.ThrowIfCancellationRequested();
            var p = method.Parameters[i];
            var pLocation = p.Locations.FirstOrDefault();
            string typeName = p.Type.ToDisplayString(FullyQualifiedNullable);
            bool isEntity = p.Type.ToDisplayString() == EntityType;
            if (p.RefKind == RefKind.Out)
            {
                Report(Descriptors.ComponentNotByRef, pLocation, p.Name, methodName);
                continue;
            }
            if (p.RefKind != RefKind.None)
            {
                if (isEntity)
                {
                    Report(Descriptors.BadEntity, pLocation, p.Name, methodName);
                    continue;
                }
                if (!IsComponentType(p.Type)) Report(Descriptors.NotStruct, pLocation, p.Type.ToDisplayString(), methodName);
                else if (componentSymbols.Any(s => SymbolEqualityComparer.Default.Equals(s, p.Type)))
                    Report(Descriptors.DuplicateComponent, pLocation, p.Type.ToDisplayString(), methodName);
                parameters.Add(new ParameterModel(ParameterKind.Component, typeName, p.Name, p.RefKind != RefKind.Ref, components.Count));
                components.Add(typeName);
                componentSymbols.Add(p.Type);
                continue;
            }
            if (isEntity)
            {
                if (sawEntity) Report(Descriptors.BadEntity, pLocation, p.Name, methodName);
                sawEntity = true;
                parameters.Add(new ParameterModel(ParameterKind.Entity, typeName, p.Name, true, -1));
                continue;
            }
            if (i < lastComponent) Report(Descriptors.ComponentNotByRef, pLocation, p.Name, methodName);
            parameters.Add(new ParameterModel(ParameterKind.Extra, typeName, p.Name, true, -1));
        }

        // 제외 필터
        string? without = null;
        var attribute = ctx.Attributes.FirstOrDefault();
        if (attribute != null)
            foreach (var named in attribute.NamedArguments)
                if (named.Key == "Without" && named.Value.Value is ITypeSymbol excluded && excluded.TypeKind != TypeKind.Error)
                {
                    var attrLocation = attribute.ApplicationSyntaxReference?.GetSyntax(ct).GetLocation();
                    if (!IsComponentType(excluded)) Report(Descriptors.NotStruct, attrLocation, excluded.ToDisplayString(), methodName);
                    else if (componentSymbols.Any(s => SymbolEqualityComparer.Default.Equals(s, excluded)))
                        Report(Descriptors.WithoutIsComponent, attrLocation, excluded.ToDisplayString(), methodName);
                    without = excluded.ToDisplayString(FullyQualifiedNullable);
                }

        if (components.Count == 0) Report(Descriptors.NoComponents, null, methodName);
        int max = without is null ? 4 : 2;
        if (components.Count > max)
            Report(Descriptors.TooManyComponents, null, methodName, components.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                max.ToString(System.Globalization.CultureInfo.InvariantCulture), without is null ? string.Empty : " with Without");

        string runName = "Run" + methodName;
        bool taken = type != null && type.GetMembers(runName).Length > 0;
        // 확장 메서드는 최상위 비제네릭 static class에만 둘 수 있다. 그 밖(중첩 형식, static이 아닌 형식)은 일반 정적 메서드로 만든다.
        bool extension = type is { IsStatic: true, ContainingType: null, IsGenericType: false };
        string? ns = type?.ContainingNamespace is { IsGlobalNamespace: false } nsSymbol ? nsSymbol.ToDisplayString() : null;

        return new SystemModel(
            TypeKey: type?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) ?? string.Empty,
            Namespace: ns,
            Containers: EquatableArray<ContainerModel>.From(containers),
            MethodName: methodName,
            RunName: runName,
            Extension: extension,
            Public: method.DeclaredAccessibility == Accessibility.Public,
            Parameters: EquatableArray<ParameterModel>.From(parameters),
            Components: EquatableArray<string>.From(components),
            Without: without,
            RunNameTaken: taken,
            Location: methodLocation,
            Diagnostics: EquatableArray<DiagnosticInfo>.From(diagnostics));
    }

    /// <summary>World.Each의 타입 인자가 될 수 있는 형식: struct이고 Nullable&lt;T&gt;·ref struct·형식 매개변수가 아니다.</summary>
    private static bool IsComponentType(ITypeSymbol type) =>
        type.IsValueType && !type.IsRefLikeType && type.TypeKind != TypeKind.TypeParameter && type.TypeKind != TypeKind.Pointer
        && type.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T;

    private static string Keyword(INamedTypeSymbol t)
    {
        string kind = t.IsRecord ? (t.TypeKind == TypeKind.Struct ? "record struct" : "record") : t.TypeKind == TypeKind.Struct ? "struct" : "class";
        string prefix = t.IsStatic ? "static " : string.Empty;
        if (t.IsRefLikeType) prefix += "ref ";
        return prefix + "partial " + kind;
    }

    internal static readonly SymbolDisplayFormat FullyQualifiedNullable =
        SymbolDisplayFormat.FullyQualifiedFormat.AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);
}
