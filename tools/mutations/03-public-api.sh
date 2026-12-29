# The public API: the rules of its design, its page, and the members that are gone.
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# The retired word returns to the public surface (ADR-0023, issue #41): a
# public member is named "Owned…" again — renamed everywhere, so the tree
# still builds and only the guard of the vocabulary can react.
expect_caught "the-old-word-returns-to-the-public-surface" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Embedded_and_Linked" \
  "grep -rl --include=*.cs --include=PublicAPI.Shipped.txt TypoDictionaryNotReady src tests | xargs sed -i 's/TypoDictionaryNotReady/OwnedSkipped/g'"

# A setting of the query exists only on one side (review of 2026-11-04, B.2):
# LuiQueryOptions gets a property that LuiQuery has no method for.
expect_caught "an-option-without-a-method-on-the-query" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_option_of_a_query_can_be_set_on_the_query" \
  "sed -i 's|    public bool TrackTimings { get; init; }|    public bool TrackTimings { get; init; }\n\n    /// <summary>x</summary>\n    public bool Extra { get; init; }|' src/Nordmann.LUI/LuiQueryOptions.cs && declare_public_api 'Nordmann.LUI.LuiQueryOptions.Extra.get -> bool' 'Nordmann.LUI.LuiQueryOptions.Extra.init -> void'"

# A member joins the base of the handles that only reads (B.3, ADR-0073). The tree builds, and only the guard can react.
expect_caught "a-member-joins-the-read-interface" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_read_side_of_a_handle_only_reads" \
  "perl -0pi -e 's|(    internal Database Database => _database;)|    /// <summary>x</summary>\n    public void Extra() { }\n\n\$1|' src/Nordmann.LUI/LuiIndexOfKey.cs && declare_public_api 'Nordmann.LUI.LuiIndex<TKey>.Extra() -> void'"

# An event joins the base of the handles that only reads (review of pull request 47, M5): an event
# is neither a property nor a method without a special name, so the guard has to ask for events.
expect_caught "an-event-joins-the-read-interface" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_read_side_of_a_handle_only_reads" \
  "perl -0pi -e 's|(    internal Database Database => _database;)|    /// <summary>x</summary>\n    public event System.EventHandler? Extra { add { } remove { } }\n\n\$1|' src/Nordmann.LUI/LuiIndexOfKey.cs && declare_public_api 'Nordmann.LUI.LuiIndex<TKey>.Extra -> System.EventHandler?'"

# The base of the handles loses a maintenance member (B.3): the engine keeps the method, so the tree builds.
expect_caught "a-write-interface-loses-a-maintenance-member" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_read_side_of_a_handle_only_reads" \
  "sed -i 's|    public void Optimize()|    internal void Optimize()|' src/Nordmann.LUI/LuiIndexOfKey.cs && declare_public_api '*REMOVED*Nordmann.LUI.LuiIndex<TKey>.Optimize() -> void'"

# The hit of a handle without a payload type gets a payload property (ADR-0074): a hit has a payload only where
# the type of the payload is declared. It builds; the guard of the public API reacts.
expect_caught "the-key-hit-gets-a-payload-property" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_hit_carries_its_payload_only_when_the_handle_knows_its_type" \
  "sed -i 's|    /// <summary>The weight of the entry.</summary>|    /// <summary>x</summary>\n    public object? Payload => null;\n\n    /// <summary>The weight of the entry.</summary>|' src/Nordmann.LUI/LuiHitOfKey.cs && declare_public_api 'Nordmann.LUI.LuiHit<TKey>.Payload.get -> object?'"

# The index layer holds a type parameter (ADR-0035, ADR-0073): the way an application type enters it. The tree builds, and only the
# guard of the layer can react.
expect_caught "the-index-layer-gets-a-type-parameter" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_index_layer_references_no_application_types" \
  "printf 'namespace Nordmann.LUI.Indexes;\n\ninternal sealed class PayloadHolder<TPayload>\n{\n    internal TPayload? Value { get; set; }\n}\n' > src/Nordmann.LUI/Indexes/PayloadHolder.cs"

# The index layer names a serializer (ADR-0072, ADR-0073): a field of the registry in a type of the layer.
expect_caught "the-index-layer-names-a-serializer" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_index_layer_references_no_application_types" \
  "sed -i 's|^internal sealed record IndexRuntime(IMaintainedIndex Index, IndexGuard Guard);|internal sealed record IndexRuntime(IMaintainedIndex Index, IndexGuard Guard)\n{\n    internal LuiPayloadRegistry? Registry { get; init; }\n}|' src/Nordmann.LUI/Indexes/IndexRuntime.cs"

# The index layer names a JSON serializer (ADR-0072, ADR-0073): the untyped shape that #268 removed — a payload read with a context in the layer.
expect_caught "the-index-layer-names-a-json-serializer" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_index_layer_references_no_application_types" \
  "printf 'using System.Text.Json;\nusing System.Text.Json.Serialization;\n\nnamespace Nordmann.LUI.Indexes;\n\ninternal static class JsonReading\n{\n    internal static object? Read(byte[] bytes, Type type, JsonSerializerContext context) => JsonSerializer.Deserialize(bytes, type, context);\n}\n' > src/Nordmann.LUI/Indexes/JsonReading.cs"

# The index layer names a JSON serializer in a nested internal type (ADR-0073): NetArchTest's namespace selection does not see a nested type that is
# not private; the guard reads every type with Cecil.
expect_caught "the-index-layer-names-a-json-serializer-in-a-nested-type" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_index_layer_references_no_application_types" \
  "printf 'using System.Text.Json;\nusing System.Text.Json.Serialization;\n\nnamespace Nordmann.LUI.Indexes;\n\ninternal sealed class NestedReading\n{\n    internal static class Inner\n    {\n        internal static object? Read(byte[] bytes, Type type, JsonSerializerContext context) => JsonSerializer.Deserialize(bytes, type, context);\n    }\n}\n' > src/Nordmann.LUI/Indexes/NestedReading.cs"

# The index layer gets a generic method (ADR-0073, #268): the guard of the layer reads the methods too, not only the types.
expect_caught "the-index-layer-gets-a-generic-method" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_index_layer_references_no_application_types" \
  "printf 'namespace Nordmann.LUI.Indexes;\n\ninternal static class PayloadReading\n{\n    internal static TPayload? Read<TPayload>(byte[] bytes) => default;\n}\n' > src/Nordmann.LUI/Indexes/PayloadReading.cs"

# A page that names a member the type does not have (issue #130): the page named `TypoTolerance` on a type
# that has `TypoDistance`, and the guard of the types accepted it — it compared types, not members.
expect_caught "a-page-that-names-a-member-the-type-does-not-have" "${ARCHITECTURE_PROJECT}" \
  "The_page_names_no_member_that_the_type_does_not_have" \
  "sed -i 's|LuiTypoDistance TypoDistance { get; }|LuiTypoDistance TypoTolerance { get; }|' docs/api.md"

# The registry gets a catch-all (issue #260, ADR-0072): a method that takes any serializer (an `object`, since the untyped serializer interface is gone) registers one serializer for
# every type — the owner's rule is that there is none. It builds; only the guard of the shape can react.
expect_caught "the-registry-gets-a-catch-all" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~The_payload_registry_has_no_catch_all_and_binds_the_serializer_to_the_type" \
  "sed -i 's|    /// <summary>The copy the catalog works on: what is registered now, and nothing that is registered later.</summary>|    /// <summary>x</summary>\n    public LuiPayloadRegistry Use(object serializer) => this;\n\n    /// <summary>The copy the catalog works on: what is registered now, and nothing that is registered later.</summary>|' src/Nordmann.LUI/LuiPayloadRegistry.cs && declare_public_api 'Nordmann.LUI.LuiPayloadRegistry.Use(object! serializer) -> Nordmann.LUI.LuiPayloadRegistry!'"

# A removed member is named in a page of the documentation (issue #263, criterion 2): the README teaches the warm-up service of 0.3.0, which 0.4.0 removed. Only the CHANGELOG
# and the before half of a before / after example may name it.
expect_caught "a-removed-member-in-a-page-of-the-documentation" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~RemovedMembersTests.No_removed_member_is_named_in_the_documentation_outside_the_changelog_and_the_before_halves" \
  "sed -i '0,/^## Licence\$/s//Add the warm-up with AddLuiWarmup().\n\n## Licence/' README.md"

# A check of the keys comes to the catalog (ADR-0073, decision 15: "There is no CheckKeys()"). It builds, and its line is
# in the API file; only the guard of the design reacts (review of pull request 461).
expect_caught "a-check-of-the-keys-comes-to-the-catalog" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Only_an_embedded_index_with_a_payload_can_check_its_payloads" \
  "sed -i 's|    /// <summary>The path of the file the catalog was opened with (ADR-0066).</summary>|    /// <summary>x</summary>\n    public int CheckKeys() => Path.Length;\n\n    /// <summary>The path of the file the catalog was opened with (ADR-0066).</summary>|' src/Nordmann.LUI/LuiCatalog.cs && declare_public_api 'Nordmann.LUI.LuiCatalog.CheckKeys() -> int'"
