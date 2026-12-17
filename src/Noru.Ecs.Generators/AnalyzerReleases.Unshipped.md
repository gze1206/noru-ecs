; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
NORU001 | Noru.Ecs.EachSystem | Error | EachSystem method must be static
NORU002 | Noru.Ecs.EachSystem | Error | EachSystem containing type must be partial
NORU003 | Noru.Ecs.EachSystem | Error | Too many EachSystem components
NORU004 | Noru.Ecs.EachSystem | Error | EachSystem component parameter must be ref or in
NORU005 | Noru.Ecs.EachSystem | Error | Duplicate EachSystem component type
NORU006 | Noru.Ecs.EachSystem | Error | EachSystem method must return void
NORU007 | Noru.Ecs.EachSystem | Error | EachSystem method has no component
NORU008 | Noru.Ecs.EachSystem | Error | EachSystem method cannot be generic
NORU009 | Noru.Ecs.EachSystem | Error | Generated Run method name conflicts
NORU010 | Noru.Ecs.EachSystem | Error | EachSystem component type must be a struct
NORU011 | Noru.Ecs.EachSystem | Error | Invalid Entity parameter
NORU012 | Noru.Ecs.EachSystem | Warning | Without type is also a component
NORU013 | Noru.Ecs.EachSystem | Error | Unsupported containing type
NORU014 | Noru.Ecs.WorldImage | Error | World image component contains references
NORU015 | Noru.Ecs.WorldImage | Error | World image component contains padding
NORU016 | Noru.Ecs.WorldImage | Error | World image component layout is unknown
NORU017 | Noru.Ecs.WorldImage | Error | World image type list container is unsupported
NORU018 | Noru.Ecs.WorldImage | Error | World image type entry is invalid
