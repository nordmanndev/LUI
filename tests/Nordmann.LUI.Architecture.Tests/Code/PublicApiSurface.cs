using System.Reflection;
using Shouldly;
using TestResult = NetArchTest.Rules.TestResult;

namespace Nordmann.LUI.Architecture.Tests.Code;

/// <summary>
/// What the guards of the public API share: the two packages, and the questions they ask of a type and of a method.
/// </summary>
internal static class PublicApiSurface
{
    internal static Assembly LibraryAssembly => Assembly.Load("Nordmann.LUI");

    /// <summary>Both packages: the core and the hosting (ADR-0018) — they share the rules of the public API.</summary>
    internal static Assembly[] PackageAssemblies => [LibraryAssembly, Assembly.Load("Nordmann.LUI.Hosting")];

    /// <summary>Only the library makes the exception: no public constructor and no public static method.</summary>
    internal static void OnlyTheLibraryThrows(Type exception)
    {
        exception.GetConstructors().ShouldBeEmpty($"only the library throws {exception.Name}");
        exception.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly).Select(method => method.Name)
            .ShouldBeEmpty($"only the library throws {exception.Name}: no factory either");
        PackageAssemblies.SelectMany(assembly => assembly.GetExportedTypes())
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => !method.IsSpecialName && exception.IsAssignableFrom(method.ReturnType))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}")
            .ShouldBeEmpty($"only the library throws {exception.Name}: no factory on another type either (a property that hands out one the library made is no factory)");
    }

    /// <summary>Whether a type is, or carries at any depth (an element, a type argument, a tuple field), the given type.</summary>
    internal static bool Carries(Type type, Type carried) =>
        type == carried
        || (type.HasElementType && Carries(type.GetElementType()!, carried))
        || (type.IsGenericType && type.GetGenericArguments().Any(argument => Carries(argument, carried)));

    /// <summary>
    /// Whether a type is a text, or carries one at any depth: a <see cref="string"/>, or characters under another shape — a
    /// <c>ReadOnlySpan&lt;char&gt;</c>, a <c>ReadOnlyMemory&lt;char&gt;</c>, a <c>char[]</c>.
    /// </summary>
    internal static bool CarriesText(Type type) => Carries(type, typeof(string)) || Carries(type, typeof(char));

    /// <summary>The names of the <c>required</c> properties a type declares, sorted — PublicAPI.Shipped.txt does not record the modifier.</summary>
    internal static string[] Required(Type type) =>
    [
        .. type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(property => property.GetCustomAttributes(typeof(System.Runtime.CompilerServices.RequiredMemberAttribute), inherit: false).Length > 0)
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>The type of the key is the one type argument of the method, and the compiler infers it from the definition.</summary>
    internal static void Handle(MethodInfo[] methods, Type definition, Type handle)
    {
        var method = methods.Single(candidate => candidate.IsGenericMethodDefinition
            && candidate.GetParameters().Single().ParameterType.GetGenericTypeDefinition() == definition);
        method.GetGenericArguments().Length.ShouldBe(1);
        method.ReturnType.GetGenericTypeDefinition().ShouldBe(handle);
        method.ReturnType.GetGenericArguments().Single().ShouldBe(method.GetGenericArguments().Single());
    }

    /// <summary>The types of the key and of the payload are the two type arguments of the method, and the compiler infers them from the definition.</summary>
    internal static void HandleWithPayload(MethodInfo[] methods, Type definition, Type handle)
    {
        var method = methods.Single(candidate => candidate.IsGenericMethodDefinition
            && candidate.GetParameters().Single().ParameterType.IsGenericType
            && candidate.GetParameters().Single().ParameterType.GetGenericTypeDefinition() == definition);
        var arguments = method.GetGenericArguments();
        arguments.Length.ShouldBe(2);
        method.ReturnType.GetGenericTypeDefinition().ShouldBe(handle);
        method.ReturnType.GetGenericArguments().ShouldBe(arguments);
        arguments.ShouldAllBe(argument => HasNotNullConstraint(argument), "where TKey : notnull where TPayload : notnull");
    }

    internal static bool IsSubclassOfGeneric(Type type, Type generic)
    {
        for (var current = type.BaseType; current is not null; current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == generic)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether a parameter type is, or is a collection of, the generic type — <c>LuiEntry&lt;TKey&gt;</c>, <c>IEnumerable&lt;LuiEntry&lt;TKey&gt;&gt;</c>.</summary>
    internal static bool Mentions(Type type, Type generic) =>
        type.IsGenericType && (type.GetGenericTypeDefinition() == generic || type.GetGenericArguments().Any(argument => Mentions(argument, generic)));

    /// <summary>
    /// Whether a type is no record and keeps the equality of <see cref="object"/> — two handles are the same only when they are one.
    /// An <see cref="IEquatable{T}"/> beside it is not asked for here: the build refuses one without an Equals(object) (CA1067),
    /// and an Equals(object) is what this reads (issue #406; the mutation check has the control).
    /// </summary>
    internal static bool IsReferenceEqual(Type type)
    {
        var equals = type.GetMethod("Equals", [typeof(object)]);
        return type.GetMethod("<Clone>$") is null && equals?.DeclaringType == typeof(object);
    }

    /// <summary>
    /// Whether a type parameter is declared <c>where T : notnull</c>. The compiler writes no attribute for it: the parameter
    /// has no <c>Nullable(2)</c> (that marks an unconstrained one) and its type is in a non-nullable context (<c>NullableContext(1)</c>).
    /// </summary>
    internal static bool HasNotNullConstraint(Type parameter)
    {
        static bool Is(CustomAttributeData attribute, string name, byte value) =>
            string.Equals(attribute.AttributeType.Name, name, StringComparison.Ordinal)
            && attribute.ConstructorArguments.Count == 1
            && attribute.ConstructorArguments[0].Value is byte found
            && found == value;

        // The compiler writes the flag of a type parameter on the parameter itself when it differs from the context of its
        // type, and leaves it to the context otherwise — the context is the flag most members of the type have, so it moves
        // when nullable members are added (ADR-0085 added three). 1 is "not null", whichever of the two carries it.
        var own = parameter.GetCustomAttributesData()
            .FirstOrDefault(attribute => string.Equals(attribute.AttributeType.Name, "NullableAttribute", StringComparison.Ordinal));
        return own is not null
            ? Is(own, "NullableAttribute", 1)
            : parameter.DeclaringType!.GetCustomAttributesData().Any(attribute => Is(attribute, "NullableContextAttribute", 1));
    }

    internal static string Parameters(MethodBase method) =>
        string.Join(", ", method.GetParameters().Select(parameter =>
            $"{TypeText(parameter.ParameterType)} {parameter.Name}{(parameter.IsOptional ? " = default" : string.Empty)}"));

    /// <summary>A type as C# writes it: keywords for the simple types, the name without the arity, the arguments in angle brackets.</summary>
    internal static string TypeText(Type type)
    {
        if (type == typeof(void))
        {
            return "void";
        }

        if (type == typeof(long))
        {
            return "long";
        }

        if (type == typeof(int))
        {
            return "int";
        }

        if (type == typeof(string))
        {
            return "string";
        }

        if (type == typeof(bool))
        {
            return "bool";
        }

        if (type == typeof(double))
        {
            return "double";
        }

        if (type.IsGenericParameter)
        {
            return type.Name;
        }

        var name = TypeNames.Of(type);
        return type.IsGenericType
            ? $"{name}<{string.Join(", ", type.GetGenericArguments().Select(TypeText))}>"
            : name;
    }

    internal static IEnumerable<Type> NamedTypes(Type type)
    {
        if (type.HasElementType)
        {
            foreach (var inner in NamedTypes(type.GetElementType()!))
            {
                yield return inner;
            }

            yield break;
        }

        yield return type;
        if (type.IsGenericType)
        {
            foreach (var argument in type.GetGenericArguments().SelectMany(NamedTypes))
            {
                yield return argument;
            }
        }
    }

    internal static bool OfTheLibraryOrItsProviders(Type type) =>
        type.IsGenericParameter
        || type.Assembly.GetName().Name is { } name
            && (name.StartsWith("System", StringComparison.Ordinal) || name.StartsWith("Microsoft", StringComparison.Ordinal)
                || string.Equals(name, "netstandard", StringComparison.Ordinal) || string.Equals(name, "mscorlib", StringComparison.Ordinal)
                || string.Equals(name, "Nordmann.LUI", StringComparison.Ordinal));

    internal static readonly string[] SerializerNames =
    [
        "Nordmann.LUI.ILuiPayloadSerializer`1", "Nordmann.LUI.LuiPayloadSerializer", "Nordmann.LUI.LuiPayloadRegistry",
        "Nordmann.LUI.Querying.FrozenPayloadRegistry", "Nordmann.LUI.Querying.PayloadCodec`1",
        "System.Text.Json.JsonSerializer", "System.Text.Json.Serialization.JsonSerializerContext", "System.Text.Json.Serialization.Metadata.JsonTypeInfo",
        "System.Text.Json.Serialization.JsonConverter",
    ];

    /// <summary>
    /// The types the members, the fields, the base types and the IL of every type of the given namespaces name — read with Cecil, nested types
    /// of any accessibility included (a nested type has no namespace of its own: it belongs to the one of its outer type).
    /// </summary>
    internal static IEnumerable<(string Type, string Dependency)> DependenciesOfTheLayers(string[] layers)
    {
        using var module = Mono.Cecil.ModuleDefinition.ReadModule(LibraryAssembly.Location);
        foreach (var type in module.GetTypes())
        {
            var outer = type;
            while (outer.DeclaringType is not null)
            {
                outer = outer.DeclaringType;
            }

            if (!layers.Any(layer => string.Equals(outer.Namespace, layer, StringComparison.Ordinal)
                || outer.Namespace.StartsWith(layer + ".", StringComparison.Ordinal)))
            {
                continue;
            }

            foreach (var reference in ReferencesOf(type))
            {
                yield return (type.FullName, reference);
            }
        }
    }

    internal static IEnumerable<string> ReferencesOf(Mono.Cecil.TypeDefinition type)
    {
        var types = new List<Mono.Cecil.TypeReference>();
        if (type.BaseType is not null)
        {
            types.Add(type.BaseType);
        }

        types.AddRange(type.Interfaces.Select(i => i.InterfaceType));
        types.AddRange(type.Fields.Select(f => f.FieldType));
        types.AddRange(type.Properties.Select(p => p.PropertyType));
        foreach (var method in type.Methods)
        {
            types.Add(method.ReturnType);
            types.AddRange(method.Parameters.Select(p => p.ParameterType));
            types.AddRange(method.Body?.Variables.Select(v => v.VariableType) ?? []);
            foreach (var operand in method.Body?.Instructions.Select(i => i.Operand) ?? [])
            {
                switch (operand)
                {
                    case Mono.Cecil.MethodReference called:
                        types.Add(called.DeclaringType);
                        types.Add(called.ReturnType);
                        types.AddRange(called.Parameters.Select(p => p.ParameterType));
                        break;
                    case Mono.Cecil.FieldReference field:
                        types.Add(field.DeclaringType);
                        types.Add(field.FieldType);
                        break;
                    case Mono.Cecil.TypeReference named:
                        types.Add(named);
                        break;
                }
            }
        }

        return types.SelectMany(Flatten).Select(t => t.FullName).Distinct(StringComparer.Ordinal);
    }

    internal static IEnumerable<Mono.Cecil.TypeReference> Flatten(Mono.Cecil.TypeReference type)
    {
        yield return type;
        if (type is Mono.Cecil.TypeSpecification specification)
        {
            foreach (var inner in Flatten(specification.ElementType))
            {
                yield return inner;
            }
        }

        if (type is Mono.Cecil.GenericInstanceType generic)
        {
            foreach (var inner in generic.GenericArguments.SelectMany(Flatten))
            {
                yield return inner;
            }
        }
    }

    /// <summary>
    /// The names a consumer can see on a public type: the type, its public and protected members, and the parameters of its
    /// public and protected methods and constructors. A protected member of a sealed class is not visible, but the C#
    /// compiler does not let one be declared there either.
    /// </summary>
    internal static IEnumerable<string> SurfaceNames(Type type)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        yield return type.FullName!;

        foreach (var method in type.GetMethods(all).Cast<MethodBase>().Concat(type.GetConstructors(all)).Where(Visible))
        {
            yield return $"{type.FullName}.{method.Name}";
            foreach (var parameter in method.GetParameters())
            {
                yield return $"{type.FullName}.{method.Name}({parameter.Name})";
            }
        }

        foreach (var property in type.GetProperties(all).Where(property => Visible(property.GetMethod) || Visible(property.SetMethod)))
        {
            yield return $"{type.FullName}.{property.Name}";
        }

        foreach (var field in type.GetFields(all).Where(field => field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly))
        {
            yield return $"{type.FullName}.{field.Name}";
        }

        foreach (var @event in type.GetEvents(all).Where(@event => Visible(@event.AddMethod) || Visible(@event.RemoveMethod)))
        {
            yield return $"{type.FullName}.{@event.Name}";
        }
    }

    /// <summary>Whether a method (or an accessor) can be reached from outside the assembly: public, protected, or both.</summary>
    internal static bool Visible(MethodBase? method) => method is { IsPublic: true } or { IsFamily: true } or { IsFamilyOrAssembly: true };

    internal static string Describe(TestResult result) =>
        result.FailingTypeNames is { Count: > 0 } names
            ? string.Join(", ", names)
            : "none";
}
