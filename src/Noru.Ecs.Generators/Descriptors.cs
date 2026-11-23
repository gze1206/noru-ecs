using System.Collections.Generic;
using Microsoft.CodeAnalysis;

namespace Noru.Ecs.Generators;

/// <summary>
/// 생성기 진단. 문구는 라이브러리 예외 메시지와 같이 영어다(사용자 화면에 나오는 문자열). 표와 한국어 설명은 README "시스템 작성"에 있다.
/// </summary>
internal static class Descriptors
{
    private const string Category = "Noru.Ecs.EachSystem";
    private const string Help = "https://github.com/gze1206/noru-ecs#시스템-작성";

    public static readonly DiagnosticDescriptor NotStatic = Error("NORU001", "EachSystem method must be static",
        "EachSystem method '{0}' must be static");
    public static readonly DiagnosticDescriptor NotPartial = Error("NORU002", "EachSystem containing type must be partial",
        "Type '{0}' must be declared partial (including every containing type) so that the EachSystem method '{1}' can get a generated Run method");
    public static readonly DiagnosticDescriptor TooManyComponents = Error("NORU003", "Too many EachSystem components",
        "EachSystem method '{0}' has {1} component parameters; at most {2} are supported{3}");
    public static readonly DiagnosticDescriptor ComponentNotByRef = Error("NORU004", "EachSystem component parameter must be ref or in",
        "Parameter '{0}' of EachSystem method '{1}' comes before a component parameter, so it is a component and must be declared 'ref' or 'in' (extra arguments go after all components; 'out' is never allowed)");
    public static readonly DiagnosticDescriptor DuplicateComponent = Error("NORU005", "Duplicate EachSystem component type",
        "Component type '{0}' appears more than once in EachSystem method '{1}'");
    public static readonly DiagnosticDescriptor NotVoid = Error("NORU006", "EachSystem method must return void",
        "EachSystem method '{0}' must return void (returns '{1}')");
    public static readonly DiagnosticDescriptor NoComponents = Error("NORU007", "EachSystem method has no component",
        "EachSystem method '{0}' needs at least one component parameter declared 'ref' or 'in'");
    public static readonly DiagnosticDescriptor Generic = Error("NORU008", "EachSystem method cannot be generic",
        "EachSystem method '{0}' cannot be generic or be declared inside a generic type");
    public static readonly DiagnosticDescriptor NameConflict = Error("NORU009", "Generated Run method name conflicts",
        "Generated method name '{0}' for EachSystem method '{1}' conflicts with an existing member or another EachSystem method in type '{2}'");
    public static readonly DiagnosticDescriptor NotStruct = Error("NORU010", "EachSystem component type must be a struct",
        "Type '{0}' used by EachSystem method '{1}' as a component must be a non-nullable struct");
    public static readonly DiagnosticDescriptor BadEntity = Error("NORU011", "Invalid Entity parameter",
        "Entity parameter '{0}' of EachSystem method '{1}' must be passed by value, and a system can take at most one Entity parameter");
    public static readonly DiagnosticDescriptor WithoutIsComponent = Warning("NORU012", "Without type is also a component",
        "Without type '{0}' is also a component of EachSystem method '{1}'; the query matches no entity, so the system never runs");
    public static readonly DiagnosticDescriptor BadContainer = Error("NORU013", "Unsupported containing type",
        "EachSystem method '{0}' must be declared in a class, struct, or record (not an interface)");

    private static readonly Dictionary<string, DiagnosticDescriptor> ById = new()
    {
        [NotStatic.Id] = NotStatic, [NotPartial.Id] = NotPartial, [TooManyComponents.Id] = TooManyComponents,
        [ComponentNotByRef.Id] = ComponentNotByRef, [DuplicateComponent.Id] = DuplicateComponent, [NotVoid.Id] = NotVoid,
        [NoComponents.Id] = NoComponents, [Generic.Id] = Generic, [NameConflict.Id] = NameConflict, [NotStruct.Id] = NotStruct,
        [BadEntity.Id] = BadEntity, [WithoutIsComponent.Id] = WithoutIsComponent, [BadContainer.Id] = BadContainer,
    };

    public static DiagnosticDescriptor Get(string id) => ById[id];
    public static bool IsError(string id) => ById[id].DefaultSeverity == DiagnosticSeverity.Error;

    private static DiagnosticDescriptor Error(string id, string title, string message) =>
        new(id, title, message, Category, DiagnosticSeverity.Error, isEnabledByDefault: true, helpLinkUri: Help);
    private static DiagnosticDescriptor Warning(string id, string title, string message) =>
        new(id, title, message, Category, DiagnosticSeverity.Warning, isEnabledByDefault: true, helpLinkUri: Help);
}
