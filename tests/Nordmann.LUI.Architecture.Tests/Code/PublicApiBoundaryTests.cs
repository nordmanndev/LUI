using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using NetArchTest.Rules;
using Nordmann.LUI.Testing;
using Shouldly;
using static Nordmann.LUI.Architecture.Tests.Code.PublicApiSurface;

namespace Nordmann.LUI.Architecture.Tests.Code;

/// <summary>
/// What the library depends on and what it lets through its public API (ADR-0016, ADR-0018): no web stack, no
/// <c>Task</c> the caller never had to await, one namespace for the consumer, no type of the application in the index layer —
/// and, behind the API, a read path whose statements are prepared (ADR-0067).
/// </summary>
public sealed class PublicApiBoundaryTests
{
    [Fact]
    public void The_library_does_not_depend_on_the_web_stack()
    {
        var result = Types
            .InAssemblies(PackageAssemblies)
            .That()
            .ArePublic()
            .ShouldNot()
            .HaveDependencyOn("Microsoft.AspNetCore.App")
            .GetResult();

        result.IsSuccessful.ShouldBeTrue(
            $"LUI is a library, not a web app. Failing types: {Describe(result)}");
    }

    [Fact]
    public void The_public_api_is_synchronous()
    {
        // Microsoft.Data.Sqlite has no async I/O; a Task-returning API would be
        // a lie about latency (ADR-0016, ADR-0073). A ValueTask or an IAsyncEnumerable that is returned is the same lie in
        // another type; an IAsyncEnumerable that is taken is the application's stream, and Sync reads it synchronously.
        static bool Awaitable(Type type) =>
            typeof(Task).IsAssignableFrom(type)
            || type == typeof(ValueTask)
            || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ValueTask<>))
            || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>));
        var offenders = PackageAssemblies
            .SelectMany(assembly => assembly.GetExportedTypes())
            .SelectMany(type => type.GetMethods(
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => Awaitable(method.ReturnType) || method.Name.EndsWith("Async", StringComparison.Ordinal))
            .Select(method => $"{method.DeclaringType?.Name}.{method.Name}")
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        offenders.ShouldBeEmpty("The public API of LUI is synchronous.");
    }

    [Fact]
    public void The_library_exposes_no_web_or_hosting_types()
    {
        var offenders = PackageAssemblies
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => type.Namespace?.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) == true
                        || type.Namespace?.StartsWith("Microsoft.Extensions.Hosting", StringComparison.Ordinal) == true)
            .Select(type => type.FullName!)
            .ToArray();

        offenders.ShouldBeEmpty("LUI does not leak hosting types into its public surface.");
    }

    [Fact]
    public void A_consumer_needs_one_using_and_every_public_type_says_it_is_lui()
    {
        // One namespace for the consumer (`using Nordmann.LUI;`), and a prefix that does not collide with the
        // types of an application — `Priority` would, in almost every one of them (ADR-0013).
        var offenders = PackageAssemblies
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => !string.Equals(type.Namespace, "Nordmann.LUI", StringComparison.Ordinal)
                        || !(type.Name.StartsWith("Lui", StringComparison.Ordinal) || type.Name.StartsWith("ILui", StringComparison.Ordinal)))
            .Select(type => type.FullName!)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        offenders.ShouldBeEmpty("Every public type lives in Nordmann.LUI and starts with Lui or ILui.");
    }

    [Fact]
    public void The_statements_of_the_read_path_are_prepared()
    {
        // ADR-0067: the statements of a query (the prefix path, FTS5 and the hits) are prepared — an explicit Prepare() costs nothing (measured) and
        // states the intent. The guard reads the sources: a command that is built and not prepared fails here.
        foreach (var file in new[] { "Querying/CandidateReader.cs", "Querying/HitReader.cs" })
        {
            var source = File.ReadAllText(Path.Combine(Repository.RootPath, "src", "Nordmann.LUI", file));

            source.Contains(".Prepare();", StringComparison.Ordinal).ShouldBeTrue($"{file} prepares its statement");
        }
    }

    [Fact]
    public void The_index_layer_references_no_application_types()
    {
        // ADR-0035, restated by ADR-0073 (#268): the file stores a key as text and a payload as bytes, whatever a type parameter would
        // say. The handles of the definitions (the root namespace) know the types of the application; the index and the storage
        // layer — Nordmann.LUI.Indexes and Nordmann.LUI.Storage — reference no type of the application and no serializer. (Since #260 the
        // index stores the *name* of its payload type; that name is a string.) The layers hold the port that turns a payload into bytes,
        // Querying.PayloadSerialization — never a serializer, a registry or a JSON type.
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        string[] layers = ["Nordmann.LUI.Indexes", "Nordmann.LUI.Storage"];
        var types = LibraryAssembly.GetTypes()
            .Where(type => layers.Any(layer => string.Equals(type.Namespace, layer, StringComparison.Ordinal)
                || (type.Namespace?.StartsWith(layer + ".", StringComparison.Ordinal) ?? false)))
            .ToArray();
        types.ShouldNotBeEmpty();

        // 1. a type of the application can only come in through a type parameter: no type and no method of the layers has one
        types.Where(type => type.IsGenericTypeDefinition).Select(type => type.FullName).ShouldBeEmpty("a type parameter is where an application type enters");

        // ... and none of their methods (public or not) has one either: the helpers of the layers are written without type parameters
        types.SelectMany(type => type.GetMethods(all))
            .Where(method => method.IsGenericMethodDefinition)
            .Select(method => $"{method.DeclaringType?.FullName}.{method.Name}")
            .ShouldBeEmpty("a method with a type parameter is where an application type enters");

        // 2. what the signatures of the layers name — base types, interfaces, fields, properties, parameters, returns — is of the BCL, of the
        //    SQLite provider or of the library: no type of another assembly is an application type
        var referenced = types.SelectMany(type => new[] { type.BaseType! }.Concat(type.GetInterfaces())
                .Concat(type.GetFields(all).Select(field => field.FieldType))
                .Concat(type.GetProperties(all).Select(property => property.PropertyType))
                .Concat(type.GetMethods(all).Concat<MethodBase>(type.GetConstructors(all))
                    .SelectMany(method => method.GetParameters().Select(parameter => parameter.ParameterType)
                        .Concat(method is MethodInfo info ? [info.ReturnType] : []))))
            .Where(type => type is not null)
            .SelectMany(NamedTypes)
            .Where(type => !OfTheLibraryOrItsProviders(type))
            .Select(type => type.FullName ?? type.Name)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        referenced.ShouldBeEmpty("the index and storage layers name only types of the BCL, of the provider and of the library");

        // 3. no serializer, in a signature or in a body: every type of the layers — nested ones of any accessibility included, which NetArchTest's
        //    namespace selection drops — is read with Cecil, and what its members, its IL and its fields name is compared with the deny list.
        //    The definition of an index is stored as JSON (Schema.LuiJsonContext): the layers use JsonException and nothing else of System.Text.Json.
        var denied = DependenciesOfTheLayers(layers)
            .Where(entry => SerializerNames.Any(name => entry.Dependency.StartsWith(name, StringComparison.Ordinal)))
            .Select(entry => $"{entry.Type} names {entry.Dependency}")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        denied.ShouldBeEmpty("The index and storage layers reference no serializer.");
    }

    [Fact]
    public void The_container_holds_the_catalog_and_the_warm_up_but_no_index()
    {
        // ADR-0033: the container does not describe indexes — the application asks the catalog for what it needs.
        // ADR-0043: the warm-up is a service of the host, and the host asks for it — it is the second registration, and
        // it registers no index either.
        const BindingFlags declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        var hosting = Assembly.Load("Nordmann.LUI.Hosting").GetExportedTypes();

        hosting.ShouldNotContain(
            type => string.Equals(type.Name, "LuiServicesBuilder", StringComparison.Ordinal),
            "the builder of the indexes is gone with the indexes");

        var registrations = hosting
            .SelectMany(type => type.GetMethods(declared))
            .Where(method => method.Name.StartsWith("Add", StringComparison.Ordinal))
            .ToArray();
        // AddLui and the two overloads of AddLuiOutbox (#266, ADR-0076): AddLuiWarmup is gone (#268) — the application calls catalog.Initialize()
        registrations.Length.ShouldBe(3, "AddLui and two AddLuiOutbox — the hosting takes a factory (ADR-0066)");
        registrations.ShouldAllBe(method => method.Name == "AddLui" || method.Name == "AddLuiOutbox");
        registrations.Count(method => string.Equals(method.Name, "AddLuiOutbox", StringComparison.Ordinal)).ShouldBe(2, "the interval, or the options (ADR-0076)");
        registrations.ShouldAllBe(method => method.ReturnType == typeof(IServiceCollection));
        // and the package extends nothing else: an extension under another name — a GetLuiIndex on the provider, a MapLui on the
        // endpoints — is not an Add, and the count above does not see it (issue #406). Every public method of a static class of
        // the package is read, so a property of an extension block and a helper that is called by its class are seen as well.
        hosting
            .Where(type => type.IsAbstract && type.IsSealed)
            .SelectMany(type => type.GetMethods(declared))
            .Where(method => !(method.Name is "AddLui" or "AddLuiOutbox"
                && method.GetParameters() is [var first, ..] && first.ParameterType == typeof(IServiceCollection)))
            .Select(method => method.Name)
            .ShouldBeEmpty("the hosting package extends the service collection with AddLui and AddLuiOutbox, and nothing else");
    }
}
