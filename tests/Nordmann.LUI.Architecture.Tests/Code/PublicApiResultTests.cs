using System.Reflection;
using Shouldly;
using static Nordmann.LUI.Architecture.Tests.Code.PublicApiSurface;

namespace Nordmann.LUI.Architecture.Tests.Code;

/// <summary>
/// What the public API hands out and takes in (ADR-0013): results, options, reports and exceptions are sealed, have
/// named members, and nothing of them is changed after it was made.
/// </summary>
public sealed class PublicApiResultTests
{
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
    public void The_integrity_report_counts_and_names_no_key()
    {
        // docs/api.md: "the report has no keys". A check compares the whole index; a list of the keys that differ would be as long as
        // the index is wrong, and the report would need the key type that a check by name does not have (ADR-0076). So the report is
        // no generic type, and its properties are numbers, a switch and the problems as sentences (issue #406).
        typeof(LuiIntegrityReport).IsGenericType.ShouldBeFalse("the report has no key type");
        typeof(LuiIntegrityReport).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(property => !(property.PropertyType == typeof(long) || property.PropertyType == typeof(bool)
                || (property.Name is "Problems" && property.PropertyType == typeof(IReadOnlyList<string>))))
            .Select(property => property.Name)
            .ShouldBeEmpty("the report counts and says what is wrong: no keys, under no type");
        // nor through a method: the record has the methods the compiler writes for it, and no other — a DifferentKeys() would
        // hand out what the properties may not
        typeof(LuiIntegrityReport).GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(method => !method.IsSpecialName)
            .Select(method => method.Name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray()
            .ShouldBe(["<Clone>$", "Equals", "GetHashCode", "ToString"], "the report has no method of its own");
    }

    [Fact]
    public void What_a_report_computes_cannot_be_set()
    {
        // A report says whether it is healthy, ready or failed from what it holds: IsHealthy is "no problem", Ready is "no index
        // failed". With init such a property could be set against its own content — a healthy report with problems. So what a report
        // computes has no setter at all (issue #406); the API file would record an init as one more line.
        (Type Type, string Property)[] computed =
        [
            (typeof(LuiIntegrityReport), "IsHealthy"),
            (typeof(LuiPayloadCheck<>), "IsHealthy"),
            (typeof(LuiInitializeReport), "Ready"),
            (typeof(LuiInitializeReport), "Failed"),
        ];
        foreach (var (type, name) in computed)
        {
            var property = type.GetProperty(name).ShouldNotBeNull($"{type.Name}.{name}");
            property.SetMethod.ShouldBeNull($"{type.Name}.{name} is computed from the report, never set");
        }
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
}
