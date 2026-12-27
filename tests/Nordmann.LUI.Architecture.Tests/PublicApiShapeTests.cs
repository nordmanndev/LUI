using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using NetArchTest.Rules;
using Nordmann.LUI.Testing;
using Shouldly;
using TestResult = NetArchTest.Rules.TestResult;

namespace Nordmann.LUI.Architecture.Tests;

/// <summary>
/// The shape of the public API is a promise: a library that talks to the web
/// stack or hands out <c>Task</c>s the caller never had to await is a library
/// that misleads its consumers (ADR-0016).
/// </summary>
public sealed class PublicApiShapeTests
{
    private static Assembly LibraryAssembly => Assembly.Load("Nordmann.LUI");

    /// <summary>Both packages: the core and the hosting (ADR-0018) — they share the rules of the public API.</summary>
    private static Assembly[] PackageAssemblies => [LibraryAssembly, Assembly.Load("Nordmann.LUI.Hosting")];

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
    public void The_results_and_options_have_named_properties_not_positions()
    {
        // A positional record breaks every caller when a field is added — and two fields of the same type
        // that swap places do not even fail to compile (ADR-0013).
        string[] named =
        [
            "LuiHit", "LuiResult", "LuiTimings", "LuiQueryOptions", "LuiCatalogOptions",
            "LuiLinkedSyncReport", "LuiSyncOptions", "LuiSyncReport", "LuiIntegrityReport",
            "LuiIndexInfo", "LuiExplanation", "LuiCorrectionExplanation", "LuiCorrectionVariant",
            "LuiPayloadCheck", "LuiUnreadablePayload",
        ];

        // LuiHit and LuiResult have two generic forms each (ADR-0073: without and with a payload; the non-generic forms went with #268): the guard counts all forms of a name
        const int genericForms = 2;

        // the name without the arity: the runtime appends it to a generic type, the list names the type
        var offenders = LibraryAssembly
            .GetExportedTypes()
            .Where(type => named.Contains(TypeNames.Of(type), StringComparer.Ordinal))
            .Where(type => type.GetConstructors().Any(constructor =>
                constructor.GetParameters().Length > 0
                && !(constructor.GetParameters().Length == 1 && constructor.GetParameters()[0].ParameterType == type)))
            .Select(type => type.Name)
            .ToArray();

        offenders.ShouldBeEmpty("The results and options are built with named properties.");
        LibraryAssembly.GetExportedTypes().Count(type => named.Contains(TypeNames.Of(type), StringComparer.Ordinal)).ShouldBe(named.Length + genericForms);
        LibraryAssembly.GetExportedTypes().Where(type => type.IsGenericTypeDefinition && TypeNames.Of(type) is "LuiHit" or "LuiResult")
            .Select(TypeNames.Of).Order(StringComparer.Ordinal).ShouldBe(["LuiHit", "LuiHit", "LuiResult", "LuiResult"]);
    }

    [Fact]
    public void Nothing_is_handed_out_to_be_changed()
    {
        // "init, not set" and "a definition is immutable" (ADR-0013; ADR-0073, decision 2) hold for what a getter hands out as well: a
        // get-only IList is a setter by another door — a definition with Tags.Add, or a registry with Resolvers.Add(_ => serializer),
        // the catch-all of ADR-0072, decision 1. So no public member of the library hands out an array or a collection that can be
        // changed; it hands out an IReadOnly* (or an immutable collection).
        static bool Changeable(Type type) =>
            !string.Equals(type.Namespace, "System.Collections.Immutable", StringComparison.Ordinal)
            && (type.IsArray
                || typeof(System.Collections.IList).IsAssignableFrom(type) || typeof(System.Collections.IDictionary).IsAssignableFrom(type)
                || (type.IsInterface && type.IsGenericType && IsChangeableCollection(type.GetGenericTypeDefinition()))
                || type.GetInterfaces().Any(contract => contract.IsGenericType && IsChangeableCollection(contract.GetGenericTypeDefinition())));
        static bool IsChangeableCollection(Type definition) =>
            definition == typeof(ICollection<>) || definition == typeof(IList<>) || definition == typeof(IDictionary<,>) || definition == typeof(ISet<>);
        // An interface the application implements is the other way round: ILuiPayloadSerializer<T>.Serialize hands fresh bytes to LUI.
        LibraryAssembly.GetExportedTypes()
            .Where(type => !type.IsInterface)
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => Changeable(method.ReturnType))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}")
            .ShouldBeEmpty("nothing is handed out to be changed: an IReadOnly* or an immutable collection");
    }

    [Fact]
    public void Nothing_is_set_after_init_and_nothing_is_built_or_taken_apart_by_position()
    {
        // A result, a hit, an entry, an option or a report is read and written by name: a property can be set once, with init, and
        // never again (ADR-0013: "init properties"; docs/api.md for the types of Initialize and the weight and priority of an entry).
        // The library has no public setter at all — not on a handle, a catalog or a registry either — so the guard takes every type of
        // it. The members are the compiler's to check since ADR-0089; a setter with its line in PublicAPI.Unshipped.txt would still build.
        LibraryAssembly.GetExportedTypes()
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(property => property.SetMethod is { IsPublic: true } setter
                && !setter.ReturnParameter.GetRequiredCustomModifiers().Contains(typeof(System.Runtime.CompilerServices.IsExternalInit)))
            .Select(property => $"{property.DeclaringType!.Name}.{property.Name}")
            .ShouldBeEmpty("init, not set");
        LibraryAssembly.GetExportedTypes()
            .Where(type => !type.IsEnum)
            .SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(field => !field.IsInitOnly && !field.IsLiteral)
            .Select(field => $"{field.DeclaringType!.Name}.{field.Name}")
            .ShouldBeEmpty("no field can be written either");

        // An entry has its one constructor: the key and the text, and the payload where there is one (ADR-0013: `LuiEntry(Key, Text)
        // { Weight, Priority, Payload }`). The rest is named; a second constructor with a position more would be a new positional
        // parameter, a break (CONTRIBUTING.md), even with its line in the file.
        typeof(LuiEntry<>).GetConstructors().ShouldHaveSingleItem().GetParameters().Select(parameter => parameter.Name).ShouldBe(["key", "text"]);
        typeof(LuiEntry<,>).GetConstructors().ShouldHaveSingleItem().GetParameters().Select(parameter => parameter.Name).ShouldBe(["key", "text", "payload"]);
        // nor a factory or a conversion that builds one by position: an Of(key, text, weight) or a tuple that turns into an entry
        foreach (var entry in new[] { typeof(LuiEntry<>), typeof(LuiEntry<,>) })
        {
            entry.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Where(method => method.ReturnType.IsGenericType && method.ReturnType.GetGenericTypeDefinition() == entry)
                .Select(method => method.Name)
                .ShouldBeEmpty($"{entry.Name} is made by its one constructor");
        }

        // No public type is taken apart by position: an entry is built from its key and its text, and a hit, a result or a report is
        // read by name — a Deconstruct would hand the caller the positions. PublicAPI.Shipped.txt lists one if it comes, and its line in
        // the file still hands them out (ADR-0089).
        PackageAssemblies.SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Any(method => string.Equals(method.Name, "Deconstruct", StringComparison.Ordinal)))
            .Select(type => type.Name)
            .ShouldBeEmpty("named properties, not positions");
        // nor through a conversion to or from a tuple: (key, text) = hit would hand out the positions, and five TimeSpans that turn into
        // timings would swap places without a compiler error (ADR-0013)
        static bool IsTuple(Type type) =>
            type.IsGenericType && type.GetGenericTypeDefinition().FullName?.StartsWith("System.ValueTuple`", StringComparison.Ordinal) == true;
        PackageAssemblies.SelectMany(assembly => assembly.GetExportedTypes())
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.Name is "op_Implicit" or "op_Explicit"
                && (IsTuple(method.ReturnType) || method.GetParameters().Any(parameter => IsTuple(parameter.ParameterType))))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}")
            .ShouldBeEmpty("named properties, not positions: no conversion to or from a tuple");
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
    public void The_catalogue_has_no_second_read_only_notion_and_no_connection_string()
    {
        // ADR-0068: the way a catalogue was opened is its only read-only notion; SQLite refuses a write and LUI translates
        // the refusal. A bool and a guard beside it would be a second answer to the same question.
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        var database = LibraryAssembly.GetType("Nordmann.LUI.Storage.Database").ShouldNotBeNull();

        database.GetProperty("ReadOnly", all).ShouldBeNull("Database.ReadOnly is the second read-only notion");
        database.GetMethod("ThrowIfReadOnly", all).ShouldBeNull("the refusal comes from SQLite, not from a guard of LUI");
        typeof(LuiCatalog).GetProperty("ConnectionString", all).ShouldBeNull("the application never sees a connection string");
    }

    [Fact]
    public void Every_exception_the_library_exposes_is_a_LuiException()
    {
        // One type for "something LUI says about an index or its environment", still an InvalidOperationException
        // (review of 2026-11-04, A.8). A fourth exception that forgets the base fails here.
        typeof(LuiException).IsAbstract.ShouldBeTrue("the library throws the three, never the base itself");
        typeof(InvalidOperationException).IsAssignableFrom(typeof(LuiException)).ShouldBeTrue();

        var exceptions = PackageAssemblies
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => typeof(Exception).IsAssignableFrom(type))
            .ToArray();

        exceptions.Where(type => !typeof(LuiException).IsAssignableFrom(type)).Select(type => type.Name)
            .ShouldBeEmpty("Every public exception derives from LuiException.");
        exceptions.Select(type => type.Name).Order(StringComparer.Ordinal)
            .ShouldBe(
            [
                "LuiCatalogNotFoundException", "LuiConfigurationException", "LuiDefinitionMismatchException", "LuiEnvironmentException",
                "LuiException", "LuiFormatException",
                "LuiIndexNotFoundException", "LuiInitializeException", "LuiKeyException", "LuiLinkedTableException", "LuiPayloadException", "LuiReadOnlyException",
                "LuiSyncInProgressException",
            ]);
    }

    [Fact]
    public void The_key_and_format_exceptions_are_sealed_and_only_the_library_throws_them()
    {
        // ADR-0073, issue #270: `LuiKeyType` is the key type a definition stores, exactly; `LuiKeyKind` (numbers or texts) went with the old
        // calls (#268). The names and the numbers of `LuiKeyType` and the properties of the two exceptions (the stored key and its index; the
        // file and the two formats) are the compiler's to check since ADR-0089 (PublicAPI.Shipped.txt); what the file does not record stays
        // here: sealed, the base type, and that no constructor and no static factory is public — one the file lists is still one a caller
        // could use.
        foreach (var exception in new[] { typeof(LuiKeyException), typeof(LuiFormatException) })
        {
            exception.IsSealed.ShouldBeTrue(exception.Name);
            exception.BaseType.ShouldBe(typeof(LuiException), exception.Name);
            OnlyTheLibraryThrows(exception);
        }
    }

    [Fact]
    public void The_linked_sync_report_is_a_sealed_record_and_only_the_library_throws_the_sync_in_progress_exception()
    {
        // ADR-0077, issue #271: the linked sync works in batches and one sync of an index runs at a time. The report says how many batches
        // it took, how many entries it removed and how long the write lock of the file was held at most; the refusal of a second sync
        // names the index, the owner of the lease and its expiry. Those properties are the compiler's to check since ADR-0089
        // (PublicAPI.Shipped.txt); what the file does not record stays here: sealed, the base type, and that only the library throws it.
        typeof(LuiSyncInProgressException).IsSealed.ShouldBeTrue();
        typeof(LuiSyncInProgressException).BaseType.ShouldBe(typeof(LuiException));
        OnlyTheLibraryThrows(typeof(LuiSyncInProgressException));

        typeof(LuiLinkedSyncReport).IsSealed.ShouldBeTrue();
        typeof(LuiLinkedSyncReport).GetMethod("<Clone>$").ShouldNotBeNull("a record: it compares by value");
        Required(typeof(LuiLinkedSyncReport)).ShouldBeEmpty("the library fills the report");
    }

    [Fact]
    public void The_catalog_maintains_every_index_by_name_without_a_handle_and_describes_it_in_a_sealed_record()
    {
        // ADR-0076, issue #273: a tool inspects and maintains every index without its definition and without a payload type. The
        // signatures of `Indexes`, `Count`, `Check`, `Optimize` and `Rebuild`, the properties of `LuiIndexInfo` and the names of
        // `LuiIndexSource` are the compiler's to check since ADR-0089 (PublicAPI.Shipped.txt); what the file does not record stays here:
        // nothing the maintenance returns is a handle, no entry reaches it, it takes no type argument (neither a key type nor a payload
        // type), the record is sealed, and which of its properties a caller has to set (docs/api.md: "None of them returns a handle or
        // can write an entry").
        string[] maintenance = ["Indexes", "Count", "Check", "Optimize", "Rebuild"];
        var methods = typeof(LuiCatalog).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => maintenance.Contains(method.Name, StringComparer.Ordinal))
            .ToArray();
        methods.Select(method => method.Name).Distinct(StringComparer.Ordinal).Count().ShouldBe(maintenance.Length, "every maintenance call is there");
        static bool IsHandle(Type type) =>
            (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(LuiIndex<>) || type.GetGenericTypeDefinition() == typeof(LuiIndex<,>)))
            || IsSubclassOfGeneric(type, typeof(LuiIndex<>)) || IsSubclassOfGeneric(type, typeof(LuiIndex<,>))
            || (type.IsGenericType && type.GetGenericArguments().Any(IsHandle))
            || (type.IsArray && IsHandle(type.GetElementType()!));
        methods.Where(method => IsHandle(method.ReturnType)
                || method.GetParameters().Any(parameter => parameter.ParameterType.IsByRef && IsHandle(parameter.ParameterType.GetElementType()!)))
            .Select(method => method.Name)
            .ShouldBeEmpty("a tool gets a description, never a handle");
        methods.Where(method => method.IsGenericMethodDefinition
                || method.GetParameters().Any(parameter => Mentions(parameter.ParameterType, typeof(LuiEntry<>)) || Mentions(parameter.ParameterType, typeof(LuiEntry<,>))))
            .Select(method => method.Name)
            .ShouldBeEmpty("by name: no definition, no payload type and no entry");
        // nor content under another shape: after the name, a call by name takes only a value that carries nothing — a number, a
        // switch, an enum, a span of time or a token. No texts, no stream, no reader and no delegate, so no Rebuild(name, texts) writes
        // content past the typed handle ("a typed handle is still the only way to write an entry")
        static bool CarriesNothing(Type type) =>
            type.IsPrimitive || type.IsEnum || type == typeof(TimeSpan) || type == typeof(CancellationToken)
            || (Nullable.GetUnderlyingType(type) is { } underlying && CarriesNothing(underlying));
        methods.Where(method => !method.GetParameters().Skip(1).All(parameter => CarriesNothing(parameter.ParameterType)))
            .Select(method => method.Name)
            .ShouldBeEmpty("by name: the name and nothing that carries content");
        // and the first is the name: a Count(definition) would declare a definition, and a call by name declares none (ADR-0076,
        // decision 3: an index is "used as it is stored")
        // (Indexes takes no name: a filter of it declares no definition either, so the pin is on the four calls by name)
        methods.Where(method => method.Name is not "Indexes")
            .Where(method => !(method.GetParameters() is [var first, ..] && first.ParameterType == typeof(string) && first.Name is "name"))
            .Select(method => method.Name)
            .ShouldBeEmpty("by name: the first parameter is the name, never a definition");

        typeof(LuiIndexInfo).IsSealed.ShouldBeTrue();
        typeof(LuiIndexInfo).GetMethod("<Clone>$").ShouldNotBeNull("a record: it compares by value");
        Required(typeof(LuiIndexInfo)).ShouldBe(
            ["KeyType", "Kind", "Name", "NeedsInitialization", "Source", "TypoDictionaryState", "TypoDistance"],
            "the definition fields, the state of the typo dictionary and what the index needs at its start (#266); the payload type and format only where there is a payload");
        // and its properties are named (ADR-0076, decision 5): a count or the state of the triggers is a rejected alternative — one
        // statement per index for a list that is called often. A property that joins them is named here in its pull request, with its ADR.
        typeof(LuiIndexInfo).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(property => property.Name).Order(StringComparer.Ordinal).ToArray()
            .ShouldBe(["KeyType", "Kind", "Name", "NeedsInitialization", "PayloadFormat", "PayloadType", "Source", "TypoDictionaryState", "TypoDistance", "TypoReach"],
                "the properties of LuiIndexInfo; TypoReach with ADR-0095 (issue #437), not required");
    }

    [Fact]
    public void The_options_of_Initialize_are_sealed_and_switch_every_step_on_by_default()
    {
        // ADR-0076, issue #266: `catalog.Initialize()` is the one explicit start call. It is synchronous (there is no InitializeAsync), it takes the
        // options and a token, and it returns the report. The signature of Initialize and the members of its types are the compiler's to
        // check since ADR-0089 (PublicAPI.Shipped.txt); what the file does not record stays here: that there is this one call, sealed,
        // required and the defaults. A second overload or an InitializeAsync with its line in the file would still be a second start.
        // Every name that starts with Initialize counts: an InitializeIndexes or an InitializeAsync is a second start call. The single
        // steps stay public under their own names (CreateTriggers, Sync, ApplyPending, WarmUpTypoDictionary; docs/api.md).
        typeof(LuiCatalog).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => method.Name.StartsWith("Initialize", StringComparison.Ordinal))
            .Select(method => method.Name)
            .ShouldBe(["Initialize"], "one call, synchronous, no InitializeAsync, no second start under another name");
        typeof(LuiInitializeOptions).IsSealed.ShouldBeTrue();
        Required(typeof(LuiInitializeOptions)).ShouldBeEmpty("every option has a default");
        var defaults = new LuiInitializeOptions();
        (defaults.InstallTriggers, defaults.InitialSync, defaults.ApplyPending, defaults.WarmUpTypoDictionaries, defaults.Indexes, defaults.Sync, defaults.Progress)
            .ShouldBe((true, true, true, true, null, null, null), "every step on, every index, nothing told");
        // every option switches one step off (ADR-0076, decision 8): a switch that joins them is a bool and on by default as well —
        // a bool?, an enum or flags that start off would be a step that is off until an option switches it on. An option that is no
        // switch (as Indexes, Sync and Progress) joins the named ones here in its pull request, with its ADR.
        typeof(LuiInitializeOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.Name is not ("Indexes" or "Sync" or "Progress" or "EqualityContract"))
            .Where(property => property.PropertyType != typeof(bool) || !(bool)property.GetValue(defaults)!)
            .Select(property => property.Name)
            .ShouldBeEmpty("every step is on until an option switches it off");
    }

    [Fact]
    public void The_report_the_progress_and_the_exception_of_Initialize_are_sealed_and_say_what_is_required()
    {
        // ADR-0076, issue #266: what the call tells while it runs, what it returns and what it throws — and the flags that say what an
        // index needs. Their members, the names and the values of the two enums are the compiler's to check since ADR-0089
        // (PublicAPI.Shipped.txt); what the file does not record stays here: sealed, required, the base type and the flags.
        typeof(LuiInitializeProgress).IsSealed.ShouldBeTrue();
        Required(typeof(LuiInitializeProgress)).ShouldBe(["IndexName", "Step"], "the index and the step are always told");

        typeof(LuiInitializeReport).IsSealed.ShouldBeTrue();
        Required(typeof(LuiInitializeReport)).ShouldBe(["Indexes"]);
        typeof(LuiInitializeIndexReport).IsSealed.ShouldBeTrue();
        Required(typeof(LuiInitializeIndexReport)).ShouldBe(["Name"]);

        typeof(LuiInitializeException).IsSealed.ShouldBeTrue();
        typeof(LuiInitializeException).BaseType.ShouldBe(typeof(LuiException));
        OnlyTheLibraryThrows(typeof(LuiInitializeException));

        // the needs are flags: a value is a set of steps (CONTRIBUTING.md)
        typeof(LuiInitializationNeeds).GetCustomAttributes(typeof(FlagsAttribute), inherit: false).ShouldNotBeEmpty();
        Enum.GetValues<LuiInitializationNeeds>().Select(value => (int)value).Where(value => value != 0)
            .ShouldAllBe(value => (value & (value - 1)) == 0, "every need is one step: one bit each");
    }

    /// <summary>Only the library makes the exception: no public constructor and no public static method.</summary>
    private static void OnlyTheLibraryThrows(Type exception)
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
    private static bool Carries(Type type, Type carried) =>
        type == carried
        || (type.HasElementType && Carries(type.GetElementType()!, carried))
        || (type.IsGenericType && type.GetGenericArguments().Any(argument => Carries(argument, carried)));

    /// <summary>The names of the <c>required</c> properties a type declares, sorted — PublicAPI.Shipped.txt does not record the modifier.</summary>
    private static string[] Required(Type type) =>
    [
        .. type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(property => property.GetCustomAttributes(typeof(System.Runtime.CompilerServices.RequiredMemberAttribute), inherit: false).Length > 0)
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal),
    ];

    [Fact]
    public void Every_option_of_a_query_can_be_set_on_the_query_and_every_setting_of_the_query_is_an_option()
    {
        // The settings of a query exist twice, as the properties of LuiQueryOptions and as the methods of LuiQuery<TKey>. Nothing
        // but this test says that the two sets are the same (review of 2026-11-04, B.2). The one name that differs is Take.
        const BindingFlags declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var renamed = new Dictionary<string, string>(StringComparer.Ordinal) { ["MaxResults"] = "Take" };

        var options = typeof(LuiQueryOptions).GetProperties(declared)
            .Select(property => renamed.GetValueOrDefault(property.Name, property.Name))
            .Order(StringComparer.Ordinal)
            .ToArray();
        options.ShouldNotBeEmpty();

        // the query of an index definition has a method for every property of LuiQueryOptions, and no method without one (ADR-0073)
        var typedSettings = typeof(LuiQuery<>).GetMethods(declared)
            .Where(method => method.ReturnType.IsGenericType && method.ReturnType.GetGenericTypeDefinition() == typeof(LuiQuery<>))
            .Select(method => method.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();
        typedSettings.ShouldBe(options, "LuiQuery<TKey> has a method for every property of LuiQueryOptions, and no other.");

        // and so has the query of an index with a payload (issue #269)
        var payloadSettings = typeof(LuiQuery<,>).GetMethods(declared)
            .Where(method => method.ReturnType.IsGenericType && method.ReturnType.GetGenericTypeDefinition() == typeof(LuiQuery<,>))
            .Select(method => method.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();
        payloadSettings.ShouldBe(options, "LuiQuery<TKey, TPayload> has the settings of LuiQuery<TKey>, and no other.");
    }

    [Fact]
    public void The_read_side_of_a_handle_only_reads_and_carries_the_maintenance_and_the_writes_are_on_the_derived_handles()
    {
        // What keeps an index in order is on the base of the handles (review of 2026-11-04, B.3; ADR-0073): LuiIndex<TKey> reads and
        // maintains, and writes nothing — the writes are members of the embedded and the linked handle.
        const BindingFlags declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        static string[] Members(Type type) =>
        [
            .. type.GetProperties(declared).Select(property => property.Name),
            .. type.GetMethods(declared).Where(method => !method.IsSpecialName).Select(method => method.Name),
            .. type.GetEvents(declared).Select(@event => @event.Name),
        ];

        Members(typeof(LuiIndex<>)).Order(StringComparer.Ordinal)
            .ShouldBe(
            [
                "Check", "Count", "Kind", "Name", "Optimize", "Query", "RebuildTypoDictionary", "Search", "TypoDictionaryState", "TypoDistance",
                "TypoReach", "WarmUpTypoDictionary",
            ]);
        Members(typeof(LuiIndex<,>)).Order(StringComparer.Ordinal).ShouldBe(Members(typeof(LuiIndex<>)).Order(StringComparer.Ordinal).ToArray());

        foreach (var write in new[] { typeof(LuiEmbeddedIndex<>), typeof(LuiLinkedIndex<>) })
        {
            Members(write).ShouldNotBeEmpty(write.Name);
        }

        Members(typeof(LuiEmbeddedIndex<>)).ShouldContain(name => string.Equals(name, "Upsert", StringComparison.Ordinal));
        Members(typeof(LuiLinkedIndex<>)).ShouldContain(name => string.Equals(name, "ApplyPending", StringComparison.Ordinal));
    }

    [Fact]
    public void The_content_sources_are_called_Embedded_and_Linked_and_the_old_word_is_gone_from_the_public_surface()
    {
        // In .NET "owned" is the vocabulary of lifetime (Autofac's Owned<T>, an owned IDisposable); the index of LUI's own
        // table is a singleton that is never disposed. The content source is called Embedded (ADR-0023, issue #41).
        var types = PackageAssemblies.SelectMany(assembly => assembly.GetExportedTypes()).ToArray();

        var offenders = types
            .SelectMany(SurfaceNames)
            .Where(name => name.Contains("Owned", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        offenders.ShouldBeEmpty("No public type, member or parameter says 'Owned' — the content source is 'Embedded'.");
        types.ShouldContain(type => string.Equals(type.Name, "LuiEmbeddedIndex`1", StringComparison.Ordinal), "the guard sees the renamed type");
    }

    [Fact]
    public void The_catalog_creates_an_index_and_opens_one_that_is_there()
    {
        // ADR-0033: `Create` is the write path — it was called `Ensure`, and that name is gone (ADR-0026 allows a change of
        // a name before 0.1.0). `Index` and `LinkedIndex` are the read path: they open an index that is there and write
        // nothing. ADR-0035: none of them names a type of the application — the map of a linked index is the one type
        // argument, and the compiler infers it from the lambda. ADR-0062: the route is named in the call — `Create`
        // creates an embedded index, `CreateLinked` a linked one; the compiler does not choose it.
        const BindingFlags declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        MethodInfo[] Named(string name) =>
            [.. typeof(LuiCatalog).GetMethods(declared).Where(method => string.Equals(method.Name, name, StringComparison.Ordinal))];

        // ADR-0073: a definition is the single declaration. `Create` and `Index` take one — an embedded definition gives an
        // embedded handle, a linked definition a linked handle — and `Create(params …)` creates several in one transaction.
        // The calls by name are gone (#268).
        var created = Named("Create");
        created.Length.ShouldBe(5, "one per definition type (four: with and without payload), and the many");

        var definitions = created.ToArray();
        var many = definitions.Single(method => method.ReturnType == typeof(void));
        many.IsGenericMethodDefinition.ShouldBeFalse();
        many.GetParameters().Single().ParameterType.ShouldBe(typeof(LuiIndexDefinitionBase[]));
        many.GetParameters().Single().IsDefined(typeof(ParamArrayAttribute), inherit: false).ShouldBeTrue("`Create(a, b, c)`");
        Handle(definitions, typeof(LuiIndexDefinition<>), typeof(LuiEmbeddedIndex<>));
        Handle(definitions, typeof(LuiLinkedIndexDefinition<>), typeof(LuiLinkedIndex<>));
        HandleWithPayload(definitions, typeof(LuiIndexDefinition<,>), typeof(LuiEmbeddedIndex<,>));
        HandleWithPayload(definitions, typeof(LuiLinkedIndexDefinition<,>), typeof(LuiLinkedIndex<,>));

        Named("CreateLinked").ShouldBeEmpty("`CreateLinked` is gone: `Create` takes the definition of a linked index");

        // the factory of the catalog stays: `Open` opens the catalog, `Index` opens the index (ADR-0033)
        typeof(LuiCatalog).GetMethod(
            "Open",
            BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly,
            [typeof(string), typeof(LuiCatalogOptions)]).ShouldNotBeNull();
    }

    [Fact]
    public void The_catalog_opens_an_index_by_its_definition()
    {
        // ADR-0033 and ADR-0073: `Index` is the read path, one name for both sources. A definition gives the handle of its
        // source; there is no `LinkedIndex(definition)`, and no call by name (#268).
        const BindingFlags declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        MethodInfo[] Named(string name) =>
            [.. typeof(LuiCatalog).GetMethods(declared).Where(method => string.Equals(method.Name, name, StringComparison.Ordinal))];

        var opened = Named("Index");
        opened.Length.ShouldBe(4, "an index is opened by its definition (four of them: with and without payload) — one name for both sources");
        opened.ShouldAllBe(method => method.GetParameters().Single().ParameterType != typeof(string), "there is no `Index(name)`");
        Handle(opened, typeof(LuiIndexDefinition<>), typeof(LuiEmbeddedIndex<>));
        Handle(opened, typeof(LuiLinkedIndexDefinition<>), typeof(LuiLinkedIndex<>));
        HandleWithPayload(opened, typeof(LuiIndexDefinition<,>), typeof(LuiEmbeddedIndex<,>));
        HandleWithPayload(opened, typeof(LuiLinkedIndexDefinition<,>), typeof(LuiLinkedIndex<,>));

        Named("LinkedIndex").ShouldBeEmpty("`LinkedIndex` is gone: `Index` takes the definition of a linked index");
    }

    /// <summary>The type of the key is the one type argument of the method, and the compiler infers it from the definition.</summary>
    private static void Handle(MethodInfo[] methods, Type definition, Type handle)
    {
        var method = methods.Single(candidate => candidate.IsGenericMethodDefinition
            && candidate.GetParameters().Single().ParameterType.GetGenericTypeDefinition() == definition);
        method.GetGenericArguments().Length.ShouldBe(1);
        method.ReturnType.GetGenericTypeDefinition().ShouldBe(handle);
        method.ReturnType.GetGenericArguments().Single().ShouldBe(method.GetGenericArguments().Single());
    }

    /// <summary>The types of the key and of the payload are the two type arguments of the method, and the compiler infers them from the definition.</summary>
    private static void HandleWithPayload(MethodInfo[] methods, Type definition, Type handle)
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

    [Fact]
    public void No_builder_holds_a_catalog()
    {
        // ADR-0073: a builder describes, the catalog creates — a builder that holds the catalog (or a name) is a builder
        // that creates. The guard reads every field and every property of every builder, the private ones too.
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var builders = LibraryAssembly.GetTypes()
            .Where(type => type.Name.Contains("Builder", StringComparison.Ordinal) && !type.Name.StartsWith('<'))
            .ToArray();
        builders.Length.ShouldBeGreaterThanOrEqualTo(3, "the guard sees the three builders");

        var offenders = builders
            .SelectMany(type => type.GetFields(all).Select(field => (Member: $"{type.Name}.{field.Name}", Type: field.FieldType))
                .Concat(type.GetProperties(all).Select(property => (Member: $"{type.Name}.{property.Name}", Type: property.PropertyType)))
                .Concat(type.GetConstructors(all).SelectMany(constructor => constructor.GetParameters()
                    .Select(parameter => (Member: $"{type.Name}..ctor({parameter.Name})", Type: parameter.ParameterType)))))
            .Where(member => member.Type == typeof(LuiCatalog))
            .Select(member => member.Member)
            .ToArray();

        offenders.ShouldBeEmpty("No builder holds a LuiCatalog: the catalog creates from the description.");
    }

    [Fact]
    public void A_definition_takes_no_serializer_the_registry_binds_it_to_the_type()
    {
        // ADR-0072: the serializer is bound to the payload type in the registry of the catalog options. A serializer per index — a
        // parameter of the definition — is the rejected alternative B. So no constructor and no method of a definition takes or hands
        // out a serializer or the registry, at any depth — nor what a serializer is made of: a type of System.Text.Json (a context, the
        // options, a resolver or a converter) is what Use(context) registers.
        static bool Serializer(Type type) =>
            type == typeof(LuiPayloadRegistry)
            || type.Namespace?.StartsWith("System.Text.Json", StringComparison.Ordinal) == true
            || (type.IsGenericType && !type.IsGenericTypeDefinition && type.GetGenericTypeDefinition() == typeof(ILuiPayloadSerializer<>))
            || (type.HasElementType && Serializer(type.GetElementType()!))
            || (type.IsGenericType && type.GetGenericArguments().Any(Serializer));
        const BindingFlags all = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        LibraryAssembly.GetExportedTypes()
            .Where(type => type == typeof(LuiIndexDefinitionBase) || type.IsSubclassOf(typeof(LuiIndexDefinitionBase)))
            .SelectMany(type => type.GetConstructors(all).Cast<MethodBase>().Concat(type.GetMethods(all)))
            .Where(method => method.GetParameters().Any(parameter => Serializer(parameter.ParameterType))
                || (method is MethodInfo info && Serializer(info.ReturnType)))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}")
            .ShouldBeEmpty("a definition knows no serializer: the registry binds it to the payload type");
        // and what a definition is made of is its name and its builder: every parameter of a constructor is one of the two, so what
        // joins it later joins the builder of its kind (ADR-0073, decision 11)
        LibraryAssembly.GetExportedTypes()
            .Where(type => type.IsSubclassOf(typeof(LuiIndexDefinitionBase)))
            .SelectMany(type => type.GetConstructors(all))
            .Where(constructor => !constructor.GetParameters().All(parameter =>
                (parameter.ParameterType == typeof(string) && parameter.Name is "name")
                || (parameter.ParameterType.IsGenericType && parameter.ParameterType.GetGenericTypeDefinition() == typeof(Func<,>)
                    && parameter.ParameterType.GetGenericArguments()[0] == typeof(LuiIndexKindBuilder))))
            .Select(constructor => constructor.DeclaringType!.Name)
            .ShouldBeEmpty("a definition takes its name and its builder, nothing else");
    }

    [Fact]
    public void No_type_outside_LUI_can_derive_from_the_definition_base()
    {
        // ADR-0073: the two kinds of definition are the whole family — the overloads of Create and Index rely on it
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var @base = typeof(LuiIndexDefinitionBase);

        @base.IsAbstract.ShouldBeTrue();
        @base.GetConstructors(all).ShouldNotBeEmpty();
        @base.GetConstructors(all).ShouldAllBe(
            constructor => !(constructor.IsPublic || constructor.IsFamily || constructor.IsFamilyOrAssembly),
            "a constructor that another assembly can call is a way to derive");

        LibraryAssembly.GetTypes()
            .Where(type => type.IsSubclassOf(@base))
            .Select(type => type.Name)
            .Order(StringComparer.Ordinal)
            .ShouldBe(["LuiIndexDefinition`1", "LuiIndexDefinition`2", "LuiLinkedIndexDefinition`1", "LuiLinkedIndexDefinition`2"]);
        LibraryAssembly.GetTypes().Where(type => type.IsSubclassOf(@base)).ShouldAllBe(type => type.IsSealed, "a definition type does not derive from another");

        // a definition is immutable (ADR-0073, decision 2): no property of the base or of a definition type can be set, not even once
        // with init — the members are the compiler's to check since ADR-0089, and a setter with its line in the file would still build
        LibraryAssembly.GetTypes().Where(type => type == @base || type.IsSubclassOf(@base))
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(property => property.SetMethod is { IsPublic: true } or { IsFamily: true } or { IsFamilyOrAssembly: true })
            .Select(property => $"{property.DeclaringType!.Name}.{property.Name}")
            .ShouldBeEmpty("a definition is immutable");

        // The type does the checking (ADR-0073, decision 11): the builder of a definition is the one of its kind — an embedded
        // definition takes the embedded builder, a linked one the linked builder, and a linked one with a payload only the builder that
        // ends in that payload type. An overload may come (ADR-0026, decision 1), but one with another builder would undo the compile error.
        (Type Definition, Type Builder)[] constructors =
        [
            (typeof(LuiIndexDefinition<>), typeof(LuiEmbeddedIndexBuilder)),
            (typeof(LuiIndexDefinition<,>), typeof(LuiEmbeddedIndexBuilder)),
            (typeof(LuiLinkedIndexDefinition<>), typeof(LuiLinkedIndexBuilder)),
            (typeof(LuiLinkedIndexDefinition<,>), typeof(LuiLinkedIndexBuilder<>).MakeGenericType(typeof(LuiLinkedIndexDefinition<,>).GetGenericArguments()[1])),
        ];
        foreach (var (definition, builder) in constructors)
        {
            definition.GetConstructors().ShouldNotBeEmpty(definition.Name);
            definition.GetConstructors()
                .Any(constructor => constructor.GetParameters().Select(parameter => parameter.ParameterType)
                    .SequenceEqual([typeof(string), typeof(Func<,>).MakeGenericType(typeof(LuiIndexKindBuilder), builder)]))
                .ShouldBeTrue($"{definition.Name} is made from a name and the builder of its kind");
            definition.GetConstructors()
                .SelectMany(constructor => constructor.GetParameters())
                .Where(parameter => parameter.ParameterType.IsGenericType && parameter.ParameterType.GetGenericTypeDefinition() == typeof(Func<,>)
                    && parameter.ParameterType.GetGenericArguments()[0] == typeof(LuiIndexKindBuilder))
                .ShouldAllBe(parameter => parameter.ParameterType.GetGenericArguments()[1] == builder, $"{definition.Name} takes only the builder of its kind");
        }

        // the handles are closed in the same way: no constructor of the abstract read side can be called from outside
        typeof(LuiIndex<>).IsAbstract.ShouldBeTrue();
        typeof(LuiIndex<>).GetConstructors(all).ShouldAllBe(
            constructor => !(constructor.IsPublic || constructor.IsFamily || constructor.IsFamilyOrAssembly));
        typeof(LuiIndex<,>).IsAbstract.ShouldBeTrue();
        typeof(LuiIndex<,>).GetConstructors(all).ShouldAllBe(
            constructor => !(constructor.IsPublic || constructor.IsFamily || constructor.IsFamilyOrAssembly));
    }

    [Fact]
    public void The_typed_handles_are_sealed_their_equality_is_the_one_of_the_release_and_their_keys_are_not_null()
    {
        // ADR-0073 and issue #261: the modifiers, the equality and the constraints of the typed handles, as the tables of the
        // issue name them. Their members are the compiler's to check since ADR-0089: PublicAPI.Shipped.txt lists every one,
        // and a change of the surface fails the build until the file says it. What the file does not record stays here.
        typeof(LuiIndex<>).IsAbstract.ShouldBeTrue();
        typeof(LuiEmbeddedIndex<>).BaseType!.GetGenericTypeDefinition().ShouldBe(typeof(LuiIndex<>));
        typeof(LuiLinkedIndex<>).BaseType!.GetGenericTypeDefinition().ShouldBe(typeof(LuiIndex<>));
        new[] { typeof(LuiEmbeddedIndex<>), typeof(LuiLinkedIndex<>), typeof(LuiQuery<>), typeof(LuiResult<>), typeof(LuiHit<>), typeof(LuiEntry<>) }
            .ShouldAllBe(type => type.IsSealed && type.IsClass);
        new[] { typeof(LuiEntry<>), typeof(LuiHit<>) }.ShouldAllBe(type => type.GetMethod("<Clone>$") != null, "records: value equality");
        new[] { typeof(LuiIndex<>), typeof(LuiEmbeddedIndex<>), typeof(LuiLinkedIndex<>), typeof(LuiQuery<>), typeof(LuiResult<>) }
            .ShouldAllBe(type => IsReferenceEqual(type), "reference equality");
        // a definition is immutable and has reference equality (ADR-0073, decision 2): no Equals by name
        new[] { typeof(LuiIndexDefinition<>), typeof(LuiLinkedIndexDefinition<>), typeof(LuiIndexDefinition<,>), typeof(LuiLinkedIndexDefinition<,>), typeof(LuiIndexDefinitionBase) }
            .ShouldAllBe(type => IsReferenceEqual(type), "a definition has reference equality");
        new[] { typeof(LuiIndex<>), typeof(LuiEmbeddedIndex<>), typeof(LuiLinkedIndex<>), typeof(LuiEntry<>), typeof(LuiQuery<>), typeof(LuiResult<>), typeof(LuiHit<>), typeof(LuiIndexDefinition<>), typeof(LuiLinkedIndexDefinition<>) }
            .ShouldAllBe(type => HasNotNullConstraint(type.GetGenericArguments().Single()), "where TKey : notnull");

        // the payload variants (ADR-0073, issue #269): the same shape, with a payload
        typeof(LuiIndex<,>).IsAbstract.ShouldBeTrue();
        typeof(LuiEmbeddedIndex<,>).BaseType!.GetGenericTypeDefinition().ShouldBe(typeof(LuiIndex<,>));
        typeof(LuiLinkedIndex<,>).BaseType!.GetGenericTypeDefinition().ShouldBe(typeof(LuiIndex<,>));
        Type[] payloadTypes = [typeof(LuiEmbeddedIndex<,>), typeof(LuiLinkedIndex<,>), typeof(LuiQuery<,>), typeof(LuiResult<,>), typeof(LuiHit<,>), typeof(LuiEntry<,>), typeof(LuiLinkedIndexBuilder<>)];
        payloadTypes.ShouldAllBe(type => type.IsSealed && type.IsClass);
        new[] { typeof(LuiEntry<,>), typeof(LuiHit<,>) }.ShouldAllBe(type => type.GetMethod("<Clone>$") != null, "records: value equality");
        new[] { typeof(LuiIndex<,>), typeof(LuiEmbeddedIndex<,>), typeof(LuiLinkedIndex<,>), typeof(LuiQuery<,>), typeof(LuiResult<,>) }
            .ShouldAllBe(type => IsReferenceEqual(type), "reference equality");
        new[] { typeof(LuiIndex<,>), typeof(LuiEmbeddedIndex<,>), typeof(LuiLinkedIndex<,>), typeof(LuiEntry<,>), typeof(LuiQuery<,>), typeof(LuiResult<,>), typeof(LuiHit<,>), typeof(LuiIndexDefinition<,>), typeof(LuiLinkedIndexDefinition<,>) }
            .ShouldAllBe(
                type => HasNotNullConstraint(type.GetGenericArguments()[0]) && HasNotNullConstraint(type.GetGenericArguments()[1]),
                "where TKey : notnull where TPayload : notnull");
        HasNotNullConstraint(typeof(LuiLinkedIndexBuilder<>).GetGenericArguments().Single()).ShouldBeTrue("where TPayload : notnull");

        // the type relations: the variants with a payload are other types, not subtypes of the ones without (a shared base can come later without a break)
        IsSubclassOfGeneric(typeof(LuiIndex<,>), typeof(LuiIndex<>)).ShouldBeFalse();
        IsSubclassOfGeneric(typeof(LuiHit<,>), typeof(LuiHit<>)).ShouldBeFalse();
        IsSubclassOfGeneric(typeof(LuiEntry<,>), typeof(LuiEntry<>)).ShouldBeFalse();
        typeof(LuiLinkedIndexBuilder<>).BaseType.ShouldBe(typeof(object), "the typed builder does not derive from LuiLinkedIndexBuilder");
        typeof(LuiIndexDefinition<,>).BaseType.ShouldBe(typeof(LuiIndexDefinitionBase));
        typeof(LuiLinkedIndexDefinition<,>).BaseType.ShouldBe(typeof(LuiIndexDefinitionBase));
    }

    [Fact]
    public void A_handle_with_a_payload_has_no_write_without_a_payload()
    {
        // issue #269: no entry without a payload can reach an index with a payload — no `Upsert(key, text, weight)`, no
        // `LuiEntry<TKey>` and no payload-less `Sync` on the handle. With `TPayload = int`, `Upsert(1, "x", 5)` means the payload.
        const BindingFlags declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var embedded = typeof(LuiEmbeddedIndex<,>);
        var payload = embedded.GetGenericArguments()[1];

        embedded.GetMethods(declared).ShouldAllBe(method => !method.GetParameters().Any(parameter => Mentions(parameter.ParameterType, typeof(LuiEntry<>))),
            "no write takes an entry without a payload");
        embedded.GetMethods(declared).Where(method => string.Equals(method.Name, "Upsert", StringComparison.Ordinal)).ShouldAllBe(
            method => method.GetParameters().Any(parameter => parameter.ParameterType == payload)
                      || method.GetParameters().Any(parameter => Mentions(parameter.ParameterType, typeof(LuiEntry<,>))),
            "every Upsert takes the payload or an entry that has one");
        var upsert = embedded.GetMethods(declared).Single(method => string.Equals(method.Name, "Upsert", StringComparison.Ordinal) && method.GetParameters().Length == 6);
        upsert.GetParameters().Select(parameter => parameter.Name).Take(3).ShouldBe(["key", "text", "payload"], "the payload comes right after the text, in the order of the entry");
        // any name, not only Upsert: a method that takes a text takes the payload with it, or an entry that has one — a Sync of
        // keys and texts would be the payload-less Sync of ADR-0073, decision 13. This is wider than the decision: a string that is no
        // text (a prefix, a name) is refused too, so a member that takes one changes this guard in its pull request, with its ADR.
        embedded.GetMethods(declared)
            .Where(method => method.GetParameters().Any(parameter => Carries(parameter.ParameterType, typeof(string))))
            .Where(method => !method.GetParameters().Any(parameter => Carries(parameter.ParameterType, payload) || Mentions(parameter.ParameterType, typeof(LuiEntry<,>))))
            .Select(method => method.Name)
            .ShouldBeEmpty("no text reaches an index with a payload without its payload");
        typeof(LuiLinkedIndex<,>).GetMethods(declared).ShouldAllBe(method => !method.GetParameters().Any(parameter => Mentions(parameter.ParameterType, typeof(LuiEntry<>)) || Mentions(parameter.ParameterType, typeof(LuiEntry<,>))),
            "a linked index writes nothing: the application's table is the content");
    }

    [Fact]
    public void A_linked_handle_has_none_of_the_writes_of_an_embedded_one()
    {
        // ADR-0013, ADR-0014, ADR-0016: a linked index reads the application's table; it has no Upsert, no Remove and no weight or
        // priority to set — those are columns of the application's table, named in the definition.
        // The write names are the ones of the embedded handles, so a write that joins them later is barred here too. Only Sync is on
        // both: on a linked handle it reads the table, and no entry reaches it (below). Check is on the read side of every handle. A
        // linked index has no Rebuild: it has no content of its own to rebuild from (ADR-0076, decision 6). A read that both handles
        // get later is named here in the same pull request, with its reason. The members are the compiler's to check since ADR-0089;
        // a write with its line in PublicAPI.Unshipped.txt would still build.
        const BindingFlags declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        string[] readsTheTable = ["Sync", "Check"];

        // A write can look like a read: an Evict(key, transaction) has the signature of Refresh(key, transaction). So the members of the
        // two linked handles are named here, as the read side is: a member that joins them is named in the same pull request, with
        // the reason that it reads the table (ADR-0013, ADR-0014: "no write methods"; docs/api.md: "the write path belongs to the
        // application").
        string[] linkedMembers =
        [
            "ApplyPending", "CreateTriggers", "DropTriggers", "NeedsInitialSync", "Pending", "Refresh", "RefreshMany", "Sync", "TriggerScript",
            "Triggers",
        ];
        foreach (var linked in new[] { typeof(LuiLinkedIndex<>), typeof(LuiLinkedIndex<,>) })
        {
            linked.GetProperties(declared).Select(property => property.Name)
                .Concat(linked.GetMethods(declared).Where(method => !method.IsSpecialName).Select(method => method.Name))
                .Concat(linked.GetEvents(declared).Select(@event => @event.Name))
                .Order(StringComparer.Ordinal)
                .ToArray()
                .ShouldBe(linkedMembers, $"the members of {linked.Name}: each one reads the application's table or keeps the index in step with it");
        }
        var writes = new[] { typeof(LuiEmbeddedIndex<>), typeof(LuiEmbeddedIndex<,>) }
            .SelectMany(type => type.GetMethods(declared))
            .Where(method => !method.IsSpecialName)
            .Select(method => method.Name)
            .Except(readsTheTable, StringComparer.Ordinal)
            .ToHashSet(StringComparer.Ordinal);
        writes.Contains("Upsert").ShouldBeTrue("the guard reads the writes of the embedded handle");

        foreach (var linked in new[] { typeof(LuiLinkedIndex<>), typeof(LuiLinkedIndex<,>) })
        {
            linked.GetMethods(declared).Select(method => method.Name).Where(writes.Contains).Distinct(StringComparer.Ordinal)
                .ShouldBeEmpty($"{linked.Name} has a method of the embedded handle: a write (the application's table is the content), or a read that belongs in readsTheTable");
            linked.GetMethods(declared).ShouldAllBe(
                method => !method.GetParameters().Any(parameter => Mentions(parameter.ParameterType, typeof(LuiEntry<>)) || Mentions(parameter.ParameterType, typeof(LuiEntry<,>))),
                $"no entry reaches {linked.Name}");
            // under any name: a text that a caller hands in would be content that is not the application's table
            linked.GetMethods(declared)
                .Where(method => method.GetParameters().Any(parameter => Carries(parameter.ParameterType, typeof(string))))
                .Select(method => method.Name)
                .ShouldBeEmpty($"no text reaches {linked.Name}: it reads the texts from the application's table");
            linked.GetMethods(declared)
                .Where(method => method.GetParameters().Any(parameter => parameter.ParameterType == typeof(LuiPriority)
                    || string.Equals(parameter.Name, "weight", StringComparison.Ordinal) || string.Equals(parameter.Name, "priority", StringComparison.Ordinal)))
                .Select(method => method.Name)
                .ShouldBeEmpty($"{linked.Name} sets no weight and no priority: the application's table holds them");
        }
    }

    [Fact]
    public void The_typed_linked_builder_has_the_option_methods_of_the_untyped_one()
    {
        // issue #269: `WithPayload` returns the typed builder, which does not derive from the untyped one — so the options must
        // be on both, or the order of `WithPayload` and the options would not be free
        const BindingFlags declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        string[] Options(Type type) =>
            [.. type.GetMethods(declared).Where(method => !method.IsSpecialName && method.ReturnType.Name.StartsWith("LuiLinkedIndexBuilder", StringComparison.Ordinal))
                .Select(method => $"{method.Name}({string.Join(", ", method.GetParameters().Select(parameter => parameter.ParameterType.Name))})")
                .Order(StringComparer.Ordinal)];

        var untyped = Options(typeof(LuiLinkedIndexBuilder)).Where(option => !option.StartsWith("WithPayload", StringComparison.Ordinal)).ToArray();
        untyped.ShouldNotBeEmpty();
        Options(typeof(LuiLinkedIndexBuilder<>)).ShouldBe(untyped, "the typed builder offers the options of the untyped one, and nothing else");

        var withPayload = typeof(LuiLinkedIndexBuilder).GetMethods(declared).Single(method => string.Equals(method.Name, "WithPayload", StringComparison.Ordinal));
        withPayload.IsGenericMethodDefinition.ShouldBeTrue();
        withPayload.ReturnType.GetGenericTypeDefinition().ShouldBe(typeof(LuiLinkedIndexBuilder<>));
        withPayload.ReturnType.GetGenericArguments().ShouldBe(withPayload.GetGenericArguments());
        HasNotNullConstraint(withPayload.GetGenericArguments().Single()).ShouldBeTrue("where TPayload : notnull");
        typeof(LuiLinkedIndexBuilder<>).GetMethods(declared).ShouldNotContain(method => string.Equals(method.Name, "WithPayload", StringComparison.Ordinal), "the payload is declared once");
    }

    private static bool IsSubclassOfGeneric(Type type, Type generic)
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
    private static bool Mentions(Type type, Type generic) =>
        type.IsGenericType && (type.GetGenericTypeDefinition() == generic || type.GetGenericArguments().Any(argument => Mentions(argument, generic)));

    /// <summary>Whether a type is no record and keeps the equality of <see cref="object"/> — two handles are the same only when they are one.</summary>
    private static bool IsReferenceEqual(Type type)
    {
        var equals = type.GetMethod("Equals", [typeof(object)]);
        return type.GetMethod("<Clone>$") is null && equals?.DeclaringType == typeof(object);
    }

    /// <summary>
    /// Whether a type parameter is declared <c>where T : notnull</c>. The compiler writes no attribute for it: the parameter
    /// has no <c>Nullable(2)</c> (that marks an unconstrained one) and its type is in a non-nullable context (<c>NullableContext(1)</c>).
    /// </summary>
    private static bool HasNotNullConstraint(Type parameter)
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

    private static string Parameters(MethodBase method) =>
        string.Join(", ", method.GetParameters().Select(parameter =>
            $"{TypeText(parameter.ParameterType)} {parameter.Name}{(parameter.IsOptional ? " = default" : string.Empty)}"));

    /// <summary>A type as C# writes it: keywords for the simple types, the name without the arity, the arguments in angle brackets.</summary>
    private static string TypeText(Type type)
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

    private static IEnumerable<Type> NamedTypes(Type type)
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

    private static bool OfTheLibraryOrItsProviders(Type type) =>
        type.IsGenericParameter
        || type.Assembly.GetName().Name is { } name
            && (name.StartsWith("System", StringComparison.Ordinal) || name.StartsWith("Microsoft", StringComparison.Ordinal)
                || string.Equals(name, "netstandard", StringComparison.Ordinal) || string.Equals(name, "mscorlib", StringComparison.Ordinal)
                || string.Equals(name, "Nordmann.LUI", StringComparison.Ordinal));

    private static readonly string[] SerializerNames =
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
    private static IEnumerable<(string Type, string Dependency)> DependenciesOfTheLayers(string[] layers)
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

    private static IEnumerable<string> ReferencesOf(Mono.Cecil.TypeDefinition type)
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

    private static IEnumerable<Mono.Cecil.TypeReference> Flatten(Mono.Cecil.TypeReference type)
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
    public void The_hit_carries_its_payload_only_when_the_handle_knows_its_type()
    {
        // ADR-0074: the hit that knows its payload type carries the payload as a plain value, set when the query returns — and a hit
        // that does not know one has none
        typeof(LuiHit<>).GetProperty("Payload").ShouldBeNull("a hit without a payload type has no payload (ADR-0074)");
        var payload = typeof(LuiHit<,>).GetProperty("Payload").ShouldNotBeNull("the hit of an index with a payload carries it (ADR-0074)");
        payload.PropertyType.ShouldBe(typeof(LuiHit<,>).GetGenericArguments()[1]);
        payload.GetMethod!.IsPublic.ShouldBeTrue();
        payload.SetMethod!.ReturnParameter.GetRequiredCustomModifiers().ShouldContain(typeof(System.Runtime.CompilerServices.IsExternalInit), "init only: the payload never changes");

        // the serializer is bound to the payload type through the registry (ADR-0072)
        typeof(LuiCatalogOptions).GetProperty(nameof(LuiCatalogOptions.Payloads))!.PropertyType
            .ShouldBe(typeof(LuiPayloadRegistry));
    }

    [Fact]
    public void Only_an_embedded_index_with_a_payload_can_check_its_payloads()
    {
        // ADR-0074: the payload of a linked index is not stored, so there is nothing to read; the structural check reads none
        typeof(LuiPayloadCheck<>).IsSealed.ShouldBeTrue();
        typeof(LuiPayloadCheck<>).GetMethod("<Clone>$").ShouldBeNull("a class with reference equality: it holds a list");
        typeof(LuiUnreadablePayload<>).IsSealed.ShouldBeTrue();
        typeof(LuiUnreadablePayload<>).GetMethod("<Clone>$").ShouldNotBeNull("a record");
        new[] { typeof(LuiPayloadCheck<>), typeof(LuiUnreadablePayload<>) }
            .ShouldAllBe(type => HasNotNullConstraint(type.GetGenericArguments().Single()), "where TKey : notnull");

        var withCheck = LibraryAssembly.GetExportedTypes()
            .Where(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance).Any(method => string.Equals(method.Name, "CheckPayloads", StringComparison.Ordinal)))
            .Select(type => type.Name)
            .ToArray();
        withCheck.ShouldBe(["LuiEmbeddedIndex`2"]);
        // under any name: nothing but the embedded handle with a payload hands out a LuiPayloadCheck (ADR-0074, decisions 2 and 6)
        PackageAssemblies.SelectMany(assembly => assembly.GetExportedTypes())
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => method.DeclaringType != typeof(LuiEmbeddedIndex<,>) && Mentions(method.ReturnType, typeof(LuiPayloadCheck<>)))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}")
            .ShouldBeEmpty("only an embedded index with a payload checks its payloads");
    }

    [Fact]
    public void The_payload_registry_has_no_catch_all_and_binds_the_serializer_to_the_type()
    {
        // ADR-0072: a serializer is bound to ONE payload type; the registry has no way to register one for every type. The members are
        // the compiler's to check since ADR-0089 (PublicAPI.Shipped.txt); here is what a list of signatures cannot say.
        typeof(ILuiPayloadSerializer<>).IsInterface.ShouldBeTrue();
        typeof(ILuiPayloadSerializer<>).GetInterfaces().ShouldBeEmpty("the typed serializer has no untyped base: there is no catch-all");
        typeof(LuiPayloadRegistry).IsSealed.ShouldBeTrue();
        typeof(LuiPayloadRegistry).GetConstructors().ShouldHaveSingleItem().GetParameters().ShouldBeEmpty();

        // Use counts static as well: a static Use(JsonSerializerOptions) is the catch-all under the name of the way in
        var registrations = typeof(LuiPayloadRegistry).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => string.Equals(method.Name, nameof(LuiPayloadRegistry.Use), StringComparison.Ordinal))
            .ToArray();
        registrations.Length.ShouldBe(2, "a context, or a serializer for one type");
        // Use is the only way in. No other method fills the registry or takes a serializer or an object at any depth — an explicit
        // serializer for object is the catch-all registered by hand (ADR-0072, decision 11). The setters of properties count: a
        // property a serializer is set on is a way in too. A read that asks for a type, or hands a serializer out, is allowed — and that
        // is all another member takes: a Type, or an out parameter. A Fallback(JsonSerializerOptions) is a catch-all by another door.
        typeof(LuiPayloadRegistry).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => !string.Equals(method.Name, nameof(LuiPayloadRegistry.Use), StringComparison.Ordinal))
            .Where(method => !method.GetParameters().All(parameter => parameter.IsOut || parameter.ParameterType == typeof(Type))
                || method.ReturnType == typeof(object) || typeof(Delegate).IsAssignableFrom(method.ReturnType))
            .Select(method => method.Name)
            .ShouldBeEmpty("a member other than Use takes a Type or an out parameter, nothing else, and hands out no object and no delegate");
        registrations.ShouldAllBe(method => !method.IsStatic, "Use is called on the registry of the options");
        static bool Registers(Type type) =>
            type == typeof(object)
            || (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ILuiPayloadSerializer<>))
            || (type.HasElementType && Registers(type.GetElementType()!))
            || (type.IsGenericType && type.GetGenericArguments().Any(Registers));
        typeof(LuiPayloadRegistry).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => !string.Equals(method.Name, nameof(LuiPayloadRegistry.Use), StringComparison.Ordinal))
            .Where(method => method.ReturnType == typeof(LuiPayloadRegistry) || method.GetParameters().Any(parameter => !parameter.IsOut && Registers(parameter.ParameterType)))
            .Select(method => method.Name)
            .ShouldBeEmpty("Use is the only way in: no catch-all under another name");
        registrations.ShouldAllBe(method => method.ReturnType == typeof(LuiPayloadRegistry), "the registry is filled by chaining");
        registrations.Where(method => method.IsGenericMethodDefinition).ShouldHaveSingleItem()
            .GetParameters().Single().ParameterType.GetGenericTypeDefinition().ShouldBe(typeof(ILuiPayloadSerializer<>));
        HasNotNullConstraint(registrations.Single(method => method.IsGenericMethodDefinition).GetGenericArguments().Single()).ShouldBeTrue("where TPayload : notnull");

        var typedJson = typeof(LuiPayloadSerializer).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(method => method.IsGenericMethodDefinition && string.Equals(method.Name, nameof(LuiPayloadSerializer.Json), StringComparison.Ordinal));
        typedJson.ReturnType.GetGenericTypeDefinition().ShouldBe(typeof(ILuiPayloadSerializer<>));
        HasNotNullConstraint(typedJson.GetGenericArguments().Single()).ShouldBeTrue("where TPayload : notnull");
        // the untyped Json(context) went with #268 (ADR-0072, decision 2): every factory of a serializer makes one for exactly one
        // type (decision 1) — a type parameter or a named type, never object
        typeof(LuiPayloadSerializer).GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => !(method.ReturnType.IsGenericType && method.ReturnType.GetGenericTypeDefinition() == typeof(ILuiPayloadSerializer<>)
                && method.ReturnType.GetGenericArguments()[0] != typeof(object)))
            .Select(method => method.Name)
            .ShouldBeEmpty("a serializer is made for one payload type, never untyped and never for object");

        var usage = typeof(LuiPayloadNameAttribute).GetCustomAttribute<AttributeUsageAttribute>()!;
        usage.ValidOn.ShouldBe(AttributeTargets.Class | AttributeTargets.Struct | AttributeTargets.Interface | AttributeTargets.Enum);
        usage.AllowMultiple.ShouldBeFalse();
        usage.Inherited.ShouldBeFalse("a derived payload class is another type with its own name");
    }

    [Fact]
    public void LUI_delivers_no_found_positions()
    {
        // ADR-0028, decision 1: "There is no LuiHit.Highlight, no .Highlight(…) on the query, no property on LuiQueryOptions." The
        // members are the compiler's to check since ADR-0089; a Highlight with its line in PublicAPI.Unshipped.txt would still build.
        PackageAssemblies.SelectMany(assembly => assembly.GetExportedTypes())
            .SelectMany(type => type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(member => member.Name.Contains("Highlight", StringComparison.Ordinal))
            .Select(member => $"{member.DeclaringType!.Name}.{member.Name}")
            .ShouldBeEmpty("no found positions: an application that wants them marks the text itself");
    }

    [Fact]
    public void The_catalog_is_the_only_way_to_a_handle()
    {
        // ADR-0073, decision 5: "The catalog is the only way to a handle: Create(definition) and Index(definition)"; decision 2 and
        // docs/api.md: a definition "knows no catalog". So no handle has a public constructor, and no member of a definition takes a
        // catalog or hands out a handle. The members are the compiler's to check since ADR-0089; a constructor or an Open(catalog)
        // with its line in PublicAPI.Unshipped.txt would still build.
        foreach (var handle in new[] { typeof(LuiEmbeddedIndex<>), typeof(LuiEmbeddedIndex<,>), typeof(LuiLinkedIndex<>), typeof(LuiLinkedIndex<,>) })
        {
            handle.GetConstructors().ShouldBeEmpty($"{handle.Name} comes from the catalog");
        }

        static bool IsHandleOrCatalog(Type type) =>
            type == typeof(LuiCatalog)
            || (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(LuiIndex<>) || type.GetGenericTypeDefinition() == typeof(LuiIndex<,>)))
            || IsSubclassOfGeneric(type, typeof(LuiIndex<>)) || IsSubclassOfGeneric(type, typeof(LuiIndex<,>))
            || (type.HasElementType && IsHandleOrCatalog(type.GetElementType()!))
            || (type.IsGenericType && type.GetGenericArguments().Any(IsHandleOrCatalog));
        var definitions = LibraryAssembly.GetTypes().Where(type => type == typeof(LuiIndexDefinitionBase) || type.IsSubclassOf(typeof(LuiIndexDefinitionBase)));
        definitions
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Cast<MethodBase>()
                .Concat(type.GetConstructors()))
            .Where(method => (method is MethodInfo info && IsHandleOrCatalog(info.ReturnType))
                || method.GetParameters().Any(parameter => IsHandleOrCatalog(parameter.ParameterType)))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}")
            .ShouldBeEmpty("a definition knows no catalog and opens no handle");

        // nor anywhere else: an extension Open(definition, catalog) or a GetLuiIndex on the container would be a second way, and the
        // container holds the catalog and nothing else (ADR-0033). Only Create and Index of the catalog hand out a handle.
        PackageAssemblies.SelectMany(assembly => assembly.GetExportedTypes())
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => !(method.DeclaringType == typeof(LuiCatalog) && method.Name is "Create" or "Index"))
            .Where(method => IsHandle(method.ReturnType)
                || method.GetParameters().Any(parameter => parameter.ParameterType.IsByRef && IsHandle(parameter.ParameterType.GetElementType()!)))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}")
            .ShouldBeEmpty("the catalog is the only way to a handle: Create(definition) and Index(definition)");

        static bool IsHandle(Type type) =>
            (type.IsGenericType && (type.GetGenericTypeDefinition() == typeof(LuiIndex<>) || type.GetGenericTypeDefinition() == typeof(LuiIndex<,>)))
            || IsSubclassOfGeneric(type, typeof(LuiIndex<>)) || IsSubclassOfGeneric(type, typeof(LuiIndex<,>))
            || (type.HasElementType && IsHandle(type.GetElementType()!))
            || (type.IsGenericType && type.GetGenericArguments().Any(IsHandle));
    }

    [Fact]
    public void A_hit_has_its_named_members_and_nothing_untyped_reaches_a_handle_without_a_payload_type()
    {
        // A hit carries what LUI found and nothing else: no found positions under any name (ADR-0028, decision 1), and a hit without a
        // payload type no payload (ADR-0074, decision 2). So its members are named here, as the read side is; a member that joins them
        // is named in its pull request, with its ADR. Equals, GetHashCode, ToString and <Clone>$ are the ones a record has.
        string[] recordMembers = ["<Clone>$", "Equals", "GetHashCode", "ToString"];
        static string[] Members(Type type) =>
        [
            .. type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Select(property => property.Name),
            .. type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Where(method => !method.IsSpecialName).Select(method => method.Name),
            .. type.GetEvents(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).Select(@event => @event.Name),
        ];
        Members(typeof(LuiHit<>)).Except(recordMembers, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()
            .ShouldBe(["AtWordStart", "Key", "Priority", "Similarity", "Text", "Weight"], "the members of a hit without a payload type");
        Members(typeof(LuiHit<,>)).Except(recordMembers, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()
            .ShouldBe(["AtWordStart", "Key", "Payload", "Priority", "Similarity", "Text", "Weight"], "the members of a hit with a payload type");
        // and the result around the hits carries no positions either: its members are named the same way
        foreach (var result in new[] { typeof(LuiResult<>), typeof(LuiResult<,>) })
        {
            Members(result).Except(recordMembers, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()
                .ShouldBe(["CandidatesConsidered", "CorrectedTo", "Explanation", "Hits", "Query", "Timings", "Truncated", "TypoDictionaryNotReady"], $"the members of {result.Name}");
        }

        // ADR-0072, decision 10: "there is no untyped payload — an entry of an index without a declared payload type cannot carry one".
        // So nothing untyped reaches or leaves the handles without a payload type, their entries included: no object, no bytes and no
        // type argument of a method. Nor the handles with one: their payload is one concrete type (decision 11), and a ReadPayload<T> of
        // another type would be the untyped payload under another name — "a payload is read only through the handle of its definition".
        static bool Untyped(Type type) =>
            type == typeof(object) || type == typeof(byte[]) || type.IsGenericMethodParameter
            || type == typeof(ReadOnlyMemory<byte>) || type == typeof(Memory<byte>) || type == typeof(ArraySegment<byte>)
            || type == typeof(ReadOnlySpan<byte>)
            || (type.HasElementType && Untyped(type.GetElementType()!))
            || (type.IsGenericType && !type.IsGenericTypeDefinition && type.GetGenericArguments().Any(Untyped));
        new[]
            {
                typeof(LuiEmbeddedIndex<>), typeof(LuiLinkedIndex<>), typeof(LuiIndex<>), typeof(LuiQuery<>), typeof(LuiHit<>), typeof(LuiResult<>), typeof(LuiEntry<>),
                typeof(LuiEmbeddedIndex<,>), typeof(LuiLinkedIndex<,>), typeof(LuiIndex<,>), typeof(LuiQuery<,>), typeof(LuiHit<,>), typeof(LuiResult<,>), typeof(LuiEntry<,>),
                typeof(LuiPayloadCheck<>), typeof(LuiUnreadablePayload<>), // the report of CheckPayloads names the key and the message, not the bytes (ADR-0074, decision 6)
            }
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => !(method.Name is "Equals" && method.GetParameters() is [{ ParameterType: var only }] && only == typeof(object)))
            .Where(method => method.IsGenericMethodDefinition || Untyped(method.ReturnType) || method.GetParameters().Any(parameter => Untyped(parameter.ParameterType)))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}")
            .ShouldBeEmpty("no untyped payload: a payload is read only through the handle of its definition");
    }

    [Fact]
    public void An_entry_gets_its_key_its_text_and_its_payload_once_in_its_constructor()
    {
        // docs/api.md: LuiEntry<TKey> has "Key and Text (read-only)"; LuiEntry<TKey, TPayload> "Key, Text and Payload (read-only, no
        // init)". The text is set once, in the constructor: there is no later place where it could be emptied. An init with its line in
        // PublicAPI.Unshipped.txt would still build.
        foreach (var entry in new[] { typeof(LuiEntry<>), typeof(LuiEntry<,>) })
        {
            entry.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .Where(property => property.Name is "Key" or "Text" or "Payload")
                .Where(property => property.SetMethod is not null)
                .Select(property => property.Name)
                .ShouldBeEmpty($"{entry.Name}: key, text and payload come with the constructor");
        }

        // and no method hands out or takes a tuple that stands for a library type: the positions would come back through it
        // (ADR-0013). The conversion operators are barred in Nothing_is_set_after_init_and_nothing_is_built_or_taken_apart_by_position.
        static bool IsTuple(Type type) =>
            type.IsGenericType && type.GetGenericTypeDefinition().FullName?.StartsWith("System.ValueTuple`", StringComparison.Ordinal) == true;
        PackageAssemblies.SelectMany(assembly => assembly.GetExportedTypes())
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => IsTuple(method.ReturnType)
                || (method.GetParameters().Any(parameter => IsTuple(parameter.ParameterType)) && method.ReturnType.Assembly == LibraryAssembly))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}")
            .ShouldBeEmpty("named properties, not positions: no tuple in or out");
    }

    [Fact]
    public void The_retired_names_are_gone_from_the_public_surface()
    {
        // ADR-0033 and ADR-0026: before 0.1.0 a name may change — `Ensure` became `Create`, `OpenIndex` became `Index`,
        // and the untyped facade (`ILuiDocumentIndex`, `LuiDocumentHit`) is gone: one interface per capability.
        const BindingFlags declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

        var retired = PackageAssemblies
            .SelectMany(assembly => assembly.GetExportedTypes())
            .SelectMany(type => type.GetMethods(declared))
            .Where(method => method.Name is "Ensure" or "OpenIndex" or "AddIndex" or "AddLinkedIndex" or "AddOpenIndex")
            .Select(method => $"{method.DeclaringType?.Name}.{method.Name}")
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        retired.ShouldBeEmpty("the retired names are gone, not deprecated");

        var facade = PackageAssemblies
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => type.Name is "ILuiDocumentIndex" or "LuiDocumentHit")
            .Select(type => type.Name)
            .ToArray();
        facade.ShouldBeEmpty("the untyped facade is gone");

        // ADR-0035: the placeholder of "no payload" and the typed JSON serialiser are gone with the type parameters.
        // `ILuiPayloadSerializer`1` is not in this list any more: ADR-0072 brings the generic serializer back on purpose — one per
        // payload type, with a `Format`, in the registry of the catalog — and its own guard is
        // PublicAPI.Shipped.txt (the members, ADR-0089) and `The_payload_registry_has_no_catch_all_and_binds_the_serializer_to_the_type`.
        PackageAssemblies
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => type.Name is "LuiNoPayload" or "LuiJsonPayloadSerializer`1" or "LuiEmbeddedIndexBuilderExtensions")
            .Select(type => type.Name)
            .ShouldBeEmpty("the placeholder and the typed JSON serialiser are gone");

        // ADR-0073 (#268): the types the typed handles replaced are removed, not deprecated (the list is not filtered)
        PackageAssemblies
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Select(type => type.Name)
            .Where(name => name is "ILuiIndex" or "ILuiEmbeddedIndex" or "ILuiLinkedIndex" or "LuiHit" or "LuiResult" or "LuiEntry" or "LuiQuery"
                or "LuiTypedIndex`1" or "LuiTypedResult`1" or "LuiTypedHit`1" or "LuiIndexExtensions" or "LuiKey" or "LuiKeyKind" or "ILuiPayloadSerializer"
                or "LuiWarmupOptions")
            .ShouldBeEmpty("the interfaces, the untyped handles, the typed views, LuiKey and LuiKeyKind, the untyped serializer and the warm-up options are gone");

        // ... and so are their members: the calls by name, the builder's Create() and WithKey, the untyped payload, the serializer option, the warm-up,
        // and CheckKeys() under any type (ADR-0073, decision 15: "There is no CheckKeys()")
        var members = PackageAssemblies
            .SelectMany(assembly => assembly.GetExportedTypes())
            .SelectMany(type => type.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Select(member => (Type: TypeNames.Of(type), member.Name)))
            .Where(member => (member.Type is "LuiCatalog" && member.Name is "CreateLinked" or "LinkedIndex")
                || (member.Type is "LuiEmbeddedIndexBuilder" or "LuiLinkedIndexBuilder" && member.Name is "Create" or "WithKey")
                || (member.Type is "LuiHit" && member.Name is "GetPayload" or "TryGetPayload" or "HasPayload")
                || (member.Type is "LuiCatalogOptions" && member.Name is "PayloadSerializer")
                || member.Name is "AddLuiWarmup" or "CheckKeys")
            .Select(member => $"{member.Type}.{member.Name}")
            .ToArray();
        members.ShouldBeEmpty("the removed members are gone");
        typeof(LuiCatalog).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => (method.Name is "Create" or "Index") && method.GetParameters().Any(parameter => parameter.ParameterType == typeof(string)))
            .ShouldBeEmpty("Create(name, …) and Index(name) are gone: an index is created and opened with its definition");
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
    }

    [Fact]
    public void The_outbox_options_are_sealed_and_wait_thirty_seconds_and_back_off_five_minutes_at_most()
    {
        // ADR-0076, issue #266: AddLuiOutbox takes an interval (30 s) and a longest backoff (5 min). The members are the
        // compiler's to check since ADR-0089 (PublicAPI.Shipped.txt of the hosting); sealed and the defaults stay here.
        var type = Assembly.Load("Nordmann.LUI.Hosting").GetType("Nordmann.LUI.LuiOutboxOptions").ShouldNotBeNull();

        type.IsSealed.ShouldBeTrue();
        var defaults = Activator.CreateInstance(type)!;
        type.GetProperty("Interval")!.GetValue(defaults).ShouldBe(TimeSpan.FromSeconds(30));
        type.GetProperty("MaxBackoff")!.GetValue(defaults).ShouldBe(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void The_guard_of_the_vocabulary_reads_the_public_surface_and_only_that()
    {
        // Review of pull request 46: the first version missed the parameters of a public constructor and tripped over a
        // private property. A guard that reads the wrong surface is worse than none — it feigns a promise.
        var names = new[] { typeof(PublicSurfaceProbe), typeof(PrivateSurfaceProbe) }.SelectMany(SurfaceNames).ToArray();

        // public: the type, a constructor parameter, a method and its parameter, a property, a protected member, a field
        names.ShouldContain(name => name.EndsWith("PublicSurfaceProbe..ctor(owned)", StringComparison.Ordinal), "a public constructor parameter");
        names.ShouldContain(name => name.EndsWith("PublicSurfaceProbe.Ask(owned)", StringComparison.Ordinal), "a public method parameter");
        names.ShouldContain(name => name.EndsWith("PublicSurfaceProbe.OwnedProperty", StringComparison.Ordinal), "a public property");
        names.ShouldContain(name => name.EndsWith("PublicSurfaceProbe.OwnedProtected", StringComparison.Ordinal), "a protected property of an open class");
        names.ShouldContain(name => name.EndsWith("PublicSurfaceProbe.OwnedField", StringComparison.Ordinal), "a public field");

        // not public: nothing of the private members, however they are named
        names.ShouldNotContain(name => name.Contains("OwnedCache", StringComparison.Ordinal), "a private property");
        names.ShouldNotContain(name => name.Contains("OwnedSecret", StringComparison.Ordinal), "a private method");
        names.ShouldNotContain(name => name.Contains("hidden", StringComparison.Ordinal), "the parameter of a private constructor");
        names.ShouldNotContain(name => name.Contains("OwnedInternal", StringComparison.Ordinal), "an internal member");
    }

    /// <summary>
    /// The names a consumer can see on a public type: the type, its public and protected members, and the parameters of its
    /// public and protected methods and constructors. A protected member of a sealed class is not visible, but the C#
    /// compiler does not let one be declared there either.
    /// </summary>
    private static IEnumerable<string> SurfaceNames(Type type)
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
    private static bool Visible(MethodBase? method) => method is { IsPublic: true } or { IsFamily: true } or { IsFamilyOrAssembly: true };

#pragma warning disable CA1051, CA1822, CA1823, CA1812, CS0169, CS0414, IDE0051, IDE0052, IDE0060, S1144, S4487, S1450
    /// <summary>A type with a retired word in every place a consumer can see — for the guard of the guard.</summary>
    public class PublicSurfaceProbe
    {
        public int OwnedField;

        public PublicSurfaceProbe(string owned)
        {
        }

        public string OwnedProperty { get; set; } = string.Empty;

        protected string OwnedProtected { get; set; } = string.Empty;

        internal string OwnedInternal { get; set; } = string.Empty;

        public void Ask(string owned)
        {
        }
    }

    /// <summary>A type whose retired words are all out of sight.</summary>
    public sealed class PrivateSurfaceProbe
    {
        private PrivateSurfaceProbe(int hidden)
        {
        }

        private string OwnedCache { get; set; } = string.Empty;

        private void OwnedSecret(string hidden)
        {
        }
    }
#pragma warning restore CA1051, CA1822, CA1823, CA1812, CS0169, CS0414, IDE0051, IDE0052, IDE0060, S1144, S4487, S1450

    private static string Describe(TestResult result) =>
        result.FailingTypeNames is { Count: > 0 } names
            ? string.Join(", ", names)
            : "none";
}
