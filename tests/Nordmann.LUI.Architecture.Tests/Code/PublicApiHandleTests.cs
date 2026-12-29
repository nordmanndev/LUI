using System.Reflection;
using Shouldly;
using static Nordmann.LUI.Architecture.Tests.Code.PublicApiSurface;

namespace Nordmann.LUI.Architecture.Tests.Code;

/// <summary>
/// The way to an index in the public API (ADR-0062, ADR-0072, ADR-0073, ADR-0076): the catalog is the only way to a handle, a
/// definition declares an index once, and a handle has the operations of its kind and no others.
/// </summary>
public sealed class PublicApiHandleTests
{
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
    public void A_call_by_name_takes_no_piece_of_a_definition()
    {
        // ADR-0076, decision 3: an index is "used as it is stored" — a call by name declares no definition. A Check(name, LuiKeyType)
        // would declare a piece of one: the guard above lets an enum through, because a switch of the call is an enum too. What
        // describes an index is what LuiIndexInfo has, so no call by name takes a type of the library that one of its properties has
        // (issue #406).
        string[] maintenance = ["Indexes", "Count", "Check", "Optimize", "Rebuild"];
        var describing = typeof(LuiIndexInfo).GetProperties()
            .Select(property => Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType)
            .Where(type => type.Assembly == LibraryAssembly)
            .ToHashSet();
        describing.ShouldContain(typeof(LuiKeyType), "the guard reads the types that describe an index");

        typeof(LuiCatalog).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => maintenance.Contains(method.Name, StringComparer.Ordinal))
            .Where(method => method.GetParameters().Any(parameter =>
                describing.Contains(Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType)))
            .Select(method => method.Name)
            .ShouldBeEmpty("by name: no key type, kind, source or typo setting — the index is used as it is stored");
    }

    [Fact]
    public void The_catalog_has_its_named_members_and_none_of_them_writes_an_entry()
    {
        // ADR-0076, decision 1: "a typed handle is still the only way to write an entry". The guard of the maintenance above reads the
        // five calls it names; a Write(name, key, text) under a new name is none of them. So the members of the catalog are named here,
        // as the ones of a linked handle are: a member that joins them is named in its pull request, with the reason that it writes no
        // entry (issue #406). The signatures are the compiler's to check (ADR-0089).
        const BindingFlags declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        typeof(LuiCatalog).GetProperties(declared).Select(property => property.Name)
            .Concat(typeof(LuiCatalog).GetMethods(declared).Where(method => !method.IsSpecialName).Select(method => method.Name))
            .Concat(typeof(LuiCatalog).GetEvents(declared).Select(@event => @event.Name))
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()
            .ShouldBe(
            [
                "ApplyPending", "Check", "Count", "Create", "Dispose", "DropIndex", "Index", "Indexes", "Initialize", "IsReadOnly", "Open",
                "OpenOrCreate", "OpenReadOnly", "Optimize", "Path", "Rebuild", "WarmUpTypoDictionaries",
            ],
            "the members of LuiCatalog: it opens, creates, describes and maintains — an entry is written through a typed handle");
        // and under one of these names: no member of the catalog takes an entry
        typeof(LuiCatalog).GetMethods(declared)
            .Where(method => method.GetParameters().Any(parameter => Mentions(parameter.ParameterType, typeof(LuiEntry<>)) || Mentions(parameter.ParameterType, typeof(LuiEntry<,>))))
            .Select(method => method.Name)
            .ShouldBeEmpty("no entry reaches the catalog");
    }

    [Fact]
    public void A_builder_only_describes_it_is_made_by_the_library_and_every_method_hands_back_a_builder()
    {
        // ADR-0073, decision 11: a definition is its name and the builder of its kind, and a builder describes — the catalog creates.
        // The members of the builders are the compiler's to check (ADR-0089); what a line of the API file does not stop is a builder
        // that does or hands out something: so no builder has a public constructor (the lambda of a definition gets the first one),
        // none has a property, an event or a field to read, and every method hands back a builder — the next step of the description
        // (issue #406). Whether an option reaches the stored definition is the test of that option, not a rule of the shape.
        const BindingFlags declared = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        Type[] builders = [typeof(LuiIndexKindBuilder), typeof(LuiEmbeddedIndexBuilder), typeof(LuiLinkedIndexBuilder), typeof(LuiLinkedIndexBuilder<>)];
        LibraryAssembly.GetExportedTypes().Where(type => type.Name.Contains("Builder", StringComparison.Ordinal))
            .ShouldBe(builders, ignoreOrder: true, "the guard names every builder");
        static bool IsBuilder(Type type, Type[] builders) =>
            builders.Contains(type.IsGenericType ? type.GetGenericTypeDefinition() : type);

        foreach (var builder in builders)
        {
            builder.GetConstructors().ShouldBeEmpty($"{builder.Name} is made by the library");
            builder.GetMethods(declared).Where(method => method.IsStatic).Select(method => method.Name)
                .ShouldBeEmpty($"{builder.Name} is made by the library: a static factory is a constructor under another name");
            builder.GetProperties(declared).Select(property => property.Name)
                .Concat(builder.GetEvents(declared).Select(@event => @event.Name))
                .Concat(builder.GetFields(declared).Select(field => field.Name))
                .ShouldBeEmpty($"{builder.Name} describes: it has nothing to read");
            builder.GetMethods(declared).Where(method => !method.IsSpecialName && !IsBuilder(method.ReturnType, builders))
                .Select(method => method.Name)
                .ShouldBeEmpty($"every method of {builder.Name} hands back a builder");
        }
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
        // keys and texts would be the payload-less Sync of ADR-0073, decision 13. A text is a string or characters under another
        // shape (a span or a memory of char, issue #406). This is wider than the decision: a string that is no text (a prefix, a
        // name) is refused too, so a member that takes one changes this guard in its pull request, with its ADR.
        embedded.GetMethods(declared)
            .Where(method => method.GetParameters().Any(parameter => CarriesText(parameter.ParameterType)))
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
                .Where(method => method.GetParameters().Any(parameter => CarriesText(parameter.ParameterType)))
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
        // and no check of the keys under any type (ADR-0073, decision 15: "There is no CheckKeys()") — a line in the API file
        // would not stop one
        PackageAssemblies.SelectMany(assembly => assembly.GetExportedTypes())
            .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(method => string.Equals(method.Name, "CheckKeys", StringComparison.Ordinal))
            .Select(method => $"{method.DeclaringType!.Name}.{method.Name}")
            .ShouldBeEmpty("there is no CheckKeys()");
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
}
