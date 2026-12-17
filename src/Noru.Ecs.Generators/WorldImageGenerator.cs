using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Noru.Ecs.Generators;

/// <summary>월드 이미지 목록에 들어갈 컴포넌트의 배치를 검사한다.</summary>
[Generator(LanguageNames.CSharp)]
public sealed class WorldImageGenerator : IIncrementalGenerator
{
    private static readonly DiagnosticDescriptor References = Error("NORU014", "World image component contains references", "World image component '{0}' contains a reference field");
    private static readonly DiagnosticDescriptor Padding = Error("NORU015", "World image component contains padding", "World image component '{0}' contains padding bytes");
    private static readonly DiagnosticDescriptor Unknown = Error("NORU016", "World image component layout is unknown", "World image component '{0}' has unknown layout");

    private static DiagnosticDescriptor Error(string id, string title, string message) =>
        new(id, title, message, "Noru.Ecs.WorldImage", DiagnosticSeverity.Error, isEnabledByDefault: true);

    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var targets = context.SyntaxProvider.ForAttributeWithMetadataName(
            "Noru.Ecs.WorldImageComponentAttribute",
            static (node, _) => node is ClassDeclarationSyntax,
            static (ctx, _) => ctx);
        context.RegisterSourceOutput(targets, static (output, target) =>
        {
            foreach (var attribute in target.Attributes)
            {
                if (attribute.ConstructorArguments.Length == 0 || attribute.ConstructorArguments[0].Value is not ITypeSymbol type) continue;
                var result = Layout(type, target.SemanticModel.Compilation.Assembly, new HashSet<ITypeSymbol>(SymbolEqualityComparer.Default));
                var descriptor = result.Problem == Problem.Reference ? References : result.Problem == Problem.Padding ? Padding : result.Problem == Problem.Unknown ? Unknown : null;
                if (descriptor != null)
                    output.ReportDiagnostic(Diagnostic.Create(descriptor, attribute.ApplicationSyntaxReference?.GetSyntax().GetLocation(), type.ToDisplayString()));
            }
        });
    }

    private enum Problem { None, Reference, Padding, Unknown }
    private readonly struct LayoutResult
    {
        internal LayoutResult(int size, int align, Problem problem = Problem.None) { Size = size; Align = align; Problem = problem; }
        internal int Size { get; }
        internal int Align { get; }
        internal Problem Problem { get; }
    }

    private static LayoutResult Layout(ITypeSymbol type, IAssemblySymbol assembly, HashSet<ITypeSymbol> visiting)
    {
        if (type.IsReferenceType) return new LayoutResult(0, 1, Problem.Reference);
        if (type.TypeKind == TypeKind.Enum && type is INamedTypeSymbol enumType) return Layout(enumType.EnumUnderlyingType!, assembly, visiting);
        int primitive = type.SpecialType switch
        {
            SpecialType.System_Boolean or SpecialType.System_Byte or SpecialType.System_SByte => 1,
            SpecialType.System_Int16 or SpecialType.System_UInt16 or SpecialType.System_Char => 2,
            SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Single => 4,
            SpecialType.System_Int64 or SpecialType.System_UInt64 or SpecialType.System_Double => 8,
            _ => 0,
        };
        if (primitive != 0) return new LayoutResult(primitive, primitive);
        if (type is not INamedTypeSymbol named || named.TypeKind != TypeKind.Struct || named.IsGenericType ||
            !SymbolEqualityComparer.Default.Equals(named.ContainingAssembly, assembly)) return new LayoutResult(0, 1, Problem.Unknown);
        foreach (var attribute in named.GetAttributes())
        {
            if (attribute.AttributeClass?.ToDisplayString() != "System.Runtime.InteropServices.StructLayoutAttribute") continue;
            if (attribute.ConstructorArguments.Length != 1 || Convert.ToInt32(attribute.ConstructorArguments[0].Value) != 0 ||
                attribute.NamedArguments.Any(kv => kv.Key == "Pack" || (kv.Key == "Size" && Convert.ToInt32(kv.Value.Value) != 0)))
                return new LayoutResult(0, 1, Problem.Unknown);
        }
        if (!visiting.Add(named)) return new LayoutResult(0, 1, Problem.Unknown);
        try
        {
            int size = 0, alignment = 1;
            foreach (var field in named.GetMembers().OfType<IFieldSymbol>().Where(f => !f.IsStatic))
            {
                var child = Layout(field.Type, assembly, visiting);
                if (child.Problem != Problem.None) return child;
                if (size % child.Align != 0) return new LayoutResult(0, 1, Problem.Padding);
                size = checked(size + child.Size);
                alignment = Math.Max(alignment, child.Align);
            }
            if (size == 0) size = 1;
            return size % alignment == 0 ? new LayoutResult(size, alignment) : new LayoutResult(0, 1, Problem.Padding);
        }
        finally { visiting.Remove(named); }
    }
}
