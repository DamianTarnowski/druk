using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;

namespace Druk.Tests;

/// <summary>What others build on. Nothing of it changes by accident.</summary>
public class ApiTests
{
    private const BindingFlags Own = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    [Fact]
    public void What_others_can_use_changes_only_on_purpose()
    {
        var found = string.Join('\n', Packages().Select(Describe));
        // After a change that is meant: DRUK_API=<full path of api.txt>.
        if (Environment.GetEnvironmentVariable("DRUK_API") is { Length: > 0 } path)
        {
            File.WriteAllText(path, found);
            return;
        }
        using var stream = typeof(ApiTests).Assembly.GetManifestResourceStream("api.txt")!;
        string[] known = new StreamReader(stream).ReadToEnd().ReplaceLineEndings("\n").Split('\n'), now = found.Split('\n');
        var (gone, added) = (Named(known).Except(Named(now)).ToArray(), Named(now).Except(Named(known)).ToArray());
        Assert.True(gone.Length + added.Length == 0, $"Gone, which breaks programs of others:\n{string.Join('\n', gone.Take(40))}\n\nNew:\n{string.Join('\n', added.Take(40))}");
        Assert.Equal(known, now);
    }

    /// <summary>Every line with the package and the type it stands under.</summary>
    private static IEnumerable<string> Named(IEnumerable<string> lines)
    {
        string package = "", type = "";
        foreach (var line in lines)
        {
            if (line.StartsWith("# ", StringComparison.Ordinal)) package = line[2..];
            else if (line.StartsWith("  ", StringComparison.Ordinal)) yield return $"{package}: {type}: {line.Trim()}";
            else if (line.Length > 0) yield return $"{package}: {type = line}";
        }
    }

    /// <summary>The packages, found by what the tests refer to, so that a new one cannot be forgotten.</summary>
    private static IEnumerable<Assembly> Packages() => Directory.GetFiles(AppContext.BaseDirectory, "Druk*.dll").Select(Path.GetFileNameWithoutExtension)
        .Where(name => name is not ("Druk.Tests" or "Druk.Samples" or "Druk.Tool")).Order(StringComparer.Ordinal).Select(name => Assembly.Load(name!));

    private static string Describe(Assembly package)
    {
        var text = new StringBuilder($"# {package.GetName().Name}\n");
        foreach (var type in package.GetExportedTypes().OrderBy(Full, StringComparer.Ordinal))
        {
            text.Append('\n').Append(Kind(type)).Append(' ').Append(Full(type));
            var above = type.IsEnum || type.IsSubclassOf(typeof(Delegate)) ? [] : (type.BaseType is { } parent && parent != typeof(object) && parent != typeof(ValueType) && parent != typeof(MulticastDelegate) ? new[] { Name(parent) } : [])
                .Concat(type.GetInterfaces().Where(one => one.IsPublic && !IsOwnEquality(one, type)).Select(one => Name(one)).Order(StringComparer.Ordinal)).ToArray();
            if (above.Length > 0) text.Append(" : ").AppendJoin(", ", above);
            text.Append('\n');
            var members = type.IsSubclassOf(typeof(Delegate)) ? [Method(type.GetMethod("Invoke")!)] : type.GetMembers(Own).Select(one => Member(one, type)).OfType<string>();
            foreach (var member in type.IsEnum ? members : members.Order(StringComparer.Ordinal)) text.Append("  ").Append(member).Append('\n');
        }
        return text.ToString();
    }

    private static bool IsOwnEquality(Type one, Type type) => one.IsGenericType && one.GetGenericTypeDefinition() == typeof(IEquatable<>) && one.GenericTypeArguments[0] == type;

    private static string Kind(Type type) => type.IsEnum ? type.IsDefined(typeof(FlagsAttribute)) ? "[Flags] enum" : "enum" : type.IsSubclassOf(typeof(Delegate)) ? "delegate" : type.IsInterface ? "interface"
        : type.IsValueType ? (type.IsDefined(typeof(IsReadOnlyAttribute)) ? "readonly " : "") + (type.GetMethod("PrintMembers", Own) is null ? "struct" : "record struct")
        : (type.IsAbstract && type.IsSealed ? "static " : type.IsAbstract ? "abstract " : type.IsSealed ? "sealed " : "") + (type.GetMethod("<Clone>$", Own) is null ? "class" : "record");

    private static string? Member(MemberInfo member, Type type)
    {
        switch (member)
        {
            case FieldInfo field when Seen(field):
                if (type.IsEnum) return field.IsLiteral ? $"{field.Name} = {Convert.ToInt64(field.GetRawConstantValue(), CultureInfo.InvariantCulture)}" : null;
                return $"{(field.IsLiteral ? "const " : field.IsStatic ? "static " : "")}{(field.IsInitOnly ? "readonly " : "")}{Name(new NullabilityInfoContext().Create(field), Names(field))} {field.Name}{(field.IsLiteral ? " = " + Value(field.GetRawConstantValue()) : "")}";
            case PropertyInfo property when (property.GetMethod ?? property.SetMethod) is { } first && (Seen(property.GetMethod) || Seen(property.SetMethod)) && property.Name != "EqualityContract":
                var set = Seen(property.SetMethod) ? property.SetMethod!.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(IsExternalInit)) ? " init;" : " set;" : "";
                var indexes = property.GetIndexParameters();
                return $"{Reach(first)}{(property.IsDefined(typeof(RequiredMemberAttribute)) ? "required " : "")}{Name(new NullabilityInfoContext().Create(property), Names(property))} {(indexes.Length > 0 ? $"this[{Parameters(indexes)}]" : property.Name)} {{{(Seen(property.GetMethod) ? " get;" : "")}{set} }}";
            case EventInfo one when Seen(one.AddMethod):
                return $"event {Name(one.EventHandlerType!)} {one.Name}";
            case ConstructorInfo made when Seen(made) && !(type.IsValueType && made.GetParameters().Length == 0):
                return made.GetParameters() is [{ } only] && only.ParameterType == type ? null : $"{Reach(made)}new({Parameters(made.GetParameters())})"; // that of a record for copies is as good as private
            case MethodInfo method when Seen(method) && (method.Name == "Deconstruct" || !method.IsDefined(typeof(CompilerGeneratedAttribute))) && (!method.IsSpecialName || method.Name.StartsWith("op_", StringComparison.Ordinal)):
                return Method(method);
            default:
                return null;
        }
    }

    private static bool Seen(MethodBase? method) => method is { IsPublic: true } or { IsFamily: true } or { IsFamilyOrAssembly: true };

    private static bool Seen(FieldInfo field) => field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly;

    private static string Reach(MethodBase method) => (method.IsPublic ? "" : "protected ") + (method.IsStatic ? "static " : method.IsAbstract ? "abstract " : method.IsVirtual && !method.IsFinal ? "virtual " : "");

    private static string Method(MethodInfo method)
    {
        var generic = method.IsGenericMethod ? $"<{string.Join(", ", method.GetGenericArguments().Select(one => one.Name))}>" : "";
        var extends = method.IsDefined(typeof(ExtensionAttribute)) ? "this " : "";
        return $"{Reach(method)}{Name(new NullabilityInfoContext().Create(method.ReturnParameter), Names(method.ReturnParameter))} {method.Name}{generic}({extends}{Parameters(method.GetParameters())})";
    }

    private static string Parameters(ParameterInfo[] all) => string.Join(", ", all.Select(one =>
    {
        var many = one.IsDefined(typeof(ParamArrayAttribute)) || one.IsDefined(typeof(ParamCollectionAttribute)) ? "params " : "";
        var way = one.IsOut ? "out " : one.IsIn ? "in " : one.ParameterType.IsByRef ? "ref " : "";
        return $"{many}{way}{Name(new NullabilityInfoContext().Create(one), Names(one))} {one.Name}{(one.HasDefaultValue ? " = " + Value(one.DefaultValue) : "")}";
    }));

    private static string Value(object? value) => value switch { null => "default", string text => $"\"{text}\"", bool yes => yes ? "true" : "false", _ => Convert.ToString(value, CultureInfo.InvariantCulture)! };

    private static string Full(Type type) => (type.DeclaringType is { } outside ? Full(outside) + "." : type.Namespace + ".") + Bare(type) + (type.IsGenericTypeDefinition ? $"<{string.Join(", ", type.GetGenericArguments().Select(one => one.Name))}>" : "");

    private static string Bare(Type type) => type.Name.Split('`')[0];

    /// <summary>What the parts of tuples are called, in the order in which the tuples open.</summary>
    private static Queue<string?> Names(ICustomAttributeProvider member) => new(member.GetCustomAttributes(typeof(TupleElementNamesAttribute), false) is [TupleElementNamesAttribute said, ..] ? said.TransformNames : []);

    private static string Name(NullabilityInfo info, Queue<string?> names)
    {
        var type = info.Type.IsByRef ? info.Type.GetElementType()! : info.Type;
        var mark = !type.IsValueType && (info.ReadState == NullabilityState.Nullable || info.WriteState == NullabilityState.Nullable) ? "?" : "";
        if (info.ElementType is { } element && type.IsArray) return Name(element, names) + "[]" + mark;
        if (type.IsGenericType && Nullable.GetUnderlyingType(type) is null && info.GenericTypeArguments.Length > 0 && !IsTuple(type))
            return $"{Nested(type)}<{string.Join(", ", info.GenericTypeArguments.Select(one => Name(one, names)))}>{mark}";
        return Name(type, names) + mark;
    }

    private static bool IsTuple(Type type) => type.FullName?.StartsWith("System.ValueTuple`", StringComparison.Ordinal) == true;

    private static string Name(Type type, Queue<string?>? names = null)
    {
        if (type.IsByRef) return Name(type.GetElementType()!, names);
        if (Nullable.GetUnderlyingType(type) is { } inside) return Name(inside, names) + "?";
        if (type.IsArray) return Name(type.GetElementType()!, names) + "[]";
        if (IsTuple(type))
        {
            var own = type.GenericTypeArguments.Select(_ => names is { Count: > 0 } ? names.Dequeue() : null).ToArray();
            return $"({string.Join(", ", type.GenericTypeArguments.Select((one, i) => Name(one, names) + (own[i] is { } called ? " " + called : "")))})";
        }
        if (type.IsGenericType) return $"{Nested(type)}<{string.Join(", ", type.GetGenericArguments().Select(one => Name(one, names)))}>";
        return Type.GetTypeCode(type) switch
        {
            _ when type.IsEnum => Nested(type),
            TypeCode.Boolean => "bool", TypeCode.Byte => "byte", TypeCode.Char => "char", TypeCode.Decimal => "decimal", TypeCode.Double => "double", TypeCode.Int16 => "short", TypeCode.Int32 => "int",
            TypeCode.Int64 => "long", TypeCode.Single => "float", TypeCode.String => "string", TypeCode.UInt16 => "ushort", TypeCode.UInt32 => "uint", TypeCode.UInt64 => "ulong",
            _ => type == typeof(void) ? "void" : type == typeof(object) ? "object" : Nested(type),
        };
    }

    private static string Nested(Type type) => type is { IsNested: true, IsGenericParameter: false } ? Nested(type.DeclaringType!) + "." + Bare(type) : Bare(type);
}
