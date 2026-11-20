using System.Reflection;
using System.Text;
using Noru.Ecs;

/// <summary>
/// 공개 API 표면을 리플렉션으로 텍스트화해 docs/public-api.txt와 비교한다.
/// 의도한 변경이면 환경 변수 NORU_ECS_UPDATE_API=1로 한 번 실행해 파일을 갱신하고 함께 커밋한다.
/// </summary>
static class ApiSurface
{
    const BindingFlags Declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    public static void Verify()
    {
        string actual = Render(typeof(World).Assembly);
        string path = Path.Combine(FindRepositoryRoot(), "docs", "public-api.txt");
        if (Environment.GetEnvironmentVariable("NORU_ECS_UPDATE_API") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, actual);
            Console.WriteLine("  public-api.txt updated");
            return;
        }
        if (!File.Exists(path)) throw new Exception("docs/public-api.txt missing; run with NORU_ECS_UPDATE_API=1");
        string expected = File.ReadAllText(path).Replace("\r\n", "\n");
        if (expected == actual) return;
        var a = actual.Split('\n');
        var e = expected.Split('\n');
        int i = 0;
        while (i < a.Length && i < e.Length && a[i] == e[i]) i++;
        throw new Exception($"public API changed at line {i + 1}: expected '{(i < e.Length ? e[i] : "<end>")}', actual '{(i < a.Length ? a[i] : "<end>")}'. 의도한 변경이면 NORU_ECS_UPDATE_API=1로 docs/public-api.txt를 갱신한다");
    }

    static string FindRepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "src", "Noru.Ecs", "Noru.Ecs.csproj"))) return dir.FullName;
        throw new Exception("repository root not found from test output directory");
    }

    public static string Render(Assembly assembly)
    {
        var sb = new StringBuilder();
        foreach (var type in assembly.GetExportedTypes().OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            sb.Append(TypeHeader(type)).Append('\n');
            var lines = new List<string>();
            foreach (var c in type.GetConstructors(Declared)) lines.Add($"ctor({Parameters(c.GetParameters())})");
            foreach (var p in type.GetProperties(Declared)) lines.Add(Property(p));
            foreach (var f in type.GetFields(Declared)) lines.Add($"{(f.IsStatic ? "static " : "")}field {Name(f.FieldType)} {f.Name}");
            foreach (var m in type.GetMethods(Declared).Where(m => !m.IsSpecialName || m.Name.StartsWith("op_", StringComparison.Ordinal)))
                lines.Add(Method(m));
            foreach (var line in lines.OrderBy(l => l, StringComparer.Ordinal)) sb.Append("  ").Append(line).Append('\n');
        }
        return sb.ToString();
    }

    static string TypeHeader(Type t)
    {
        string kind = t.IsInterface ? "interface" : t.IsEnum ? "enum" : t.IsValueType ? "struct" : "class";
        var mods = new List<string>();
        if (t.IsValueType && t.GetCustomAttributes().Any(a => a.GetType().Name == "IsReadOnlyAttribute")) mods.Add("readonly");
        if (!t.IsValueType && !t.IsInterface && t.IsAbstract && t.IsSealed) mods.Add("static");
        else if (!t.IsValueType && t.IsSealed) mods.Add("sealed");
        else if (!t.IsInterface && t.IsAbstract) mods.Add("abstract");
        var bases = t.GetInterfaces().Select(Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        if (t.BaseType != null && t.BaseType != typeof(object) && t.BaseType != typeof(ValueType)) bases.Insert(0, Name(t.BaseType));
        return $"{string.Join(" ", mods.Append(kind))} {t.FullName}{(bases.Count > 0 ? " : " + string.Join(", ", bases) : "")}";
    }

    static string Property(PropertyInfo p)
    {
        var accessors = new List<string>();
        if (p.GetMethod?.IsPublic == true) accessors.Add("get;");
        if (p.SetMethod?.IsPublic == true)
            accessors.Add(p.SetMethod.ReturnParameter.GetRequiredCustomModifiers().Any(m => m.Name == "IsExternalInit") ? "init;" : "set;");
        bool isStatic = (p.GetMethod ?? p.SetMethod)!.IsStatic;
        return $"{(isStatic ? "static " : "")}property {Name(p.PropertyType)} {p.Name} {{ {string.Join(" ", accessors)} }}";
    }

    static string Method(MethodInfo m)
    {
        string generics = m.IsGenericMethodDefinition ? "<" + string.Join(", ", m.GetGenericArguments().Select(a => a.Name)) + ">" : "";
        string constraints = m.IsGenericMethodDefinition
            ? string.Concat(m.GetGenericArguments().Select(a => Constraint(a, m)).Where(c => c.Length > 0).Select(c => " " + c))
            : "";
        string returns = m.ReturnType.IsByRef ? "ref " + Name(m.ReturnType.GetElementType()!) : Name(m.ReturnType);
        return $"{(m.IsStatic ? "static " : "")}{returns} {m.Name}{generics}({Parameters(m.GetParameters())}){constraints}";
    }

    static string Constraint(Type arg, MethodInfo owner)
    {
        var parts = new List<string>();
        var attrs = arg.GenericParameterAttributes;
        if (attrs.HasFlag(GenericParameterAttributes.NotNullableValueTypeConstraint))
            parts.Add(arg.CustomAttributes.Any(a => a.AttributeType.Name == "IsUnmanagedAttribute") ? "unmanaged" : "struct");
        else if (attrs.HasFlag(GenericParameterAttributes.ReferenceTypeConstraint)) parts.Add("class");
        else if (NullableFlag(arg, owner) == 1) parts.Add("notnull");
        parts.AddRange(arg.GetGenericParameterConstraints().Where(c => c != typeof(ValueType)).Select(Name));
        return parts.Count == 0 ? "" : $"where {arg.Name} : {string.Join(", ", parts)}";
    }

    static byte? NullableFlag(Type arg, MethodInfo owner)
    {
        static byte? Read(IEnumerable<CustomAttributeData> attrs, string name)
        {
            var a = attrs.FirstOrDefault(x => x.AttributeType.Name == name);
            if (a == null) return null;
            var value = a.ConstructorArguments[0].Value;
            return value is byte b ? b : value is IReadOnlyCollection<CustomAttributeTypedArgument> list ? (byte?)list.First().Value : null;
        }
        return Read(arg.CustomAttributes, "NullableAttribute")
            ?? Read(owner.CustomAttributes, "NullableContextAttribute")
            ?? Read(owner.DeclaringType!.CustomAttributes, "NullableContextAttribute");
    }

    static string Parameters(ParameterInfo[] parameters) => string.Join(", ", parameters.Select(p =>
    {
        string prefix = "";
        var t = p.ParameterType;
        if (t.IsByRef)
        {
            prefix = p.IsOut ? "out " : p.IsIn ? "in " : "ref ";
            t = t.GetElementType()!;
        }
        return $"{prefix}{Name(t)} {p.Name}{(p.HasDefaultValue ? $" = {p.DefaultValue ?? "null"}" : "")}";
    }));

    static string Name(Type t)
    {
        if (t.IsGenericParameter) return t.Name;
        if (t.IsArray) return Name(t.GetElementType()!) + "[]";
        if (Nullable.GetUnderlyingType(t) is Type inner) return Name(inner) + "?";
        string name = t.Namespace is "Noru.Ecs" or "System" or null ? t.Name : t.Namespace + "." + t.Name;
        if (!t.IsGenericType) return name;
        name = name[..name.IndexOf('`')];
        return $"{name}<{string.Join(", ", t.GetGenericArguments().Select(Name))}>";
    }
}
