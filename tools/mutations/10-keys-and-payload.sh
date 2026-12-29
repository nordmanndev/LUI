# The keys and the payload (unit).
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# A text that is no GUID in the form D is read as a GUID key (ADR-0073): a damaged key would read as another key instead of
# failing the read. (A key of the other kind can no longer be written: the type argument of the definition is the key type.)
expect_caught "a-damaged-guid-key-is-read-leniently" "${UNIT_PROJECT}" \
  "FullyQualifiedName~KeyCodecTests" \
  "sed -i 's|Guid.TryParseExact(text, \"D\", out var guid)|Guid.TryParse(text, out var guid)|' src/Nordmann.LUI/KeyConversion.cs"

# The JSON payload is read tolerantly again (review of PR 60, I1): a chip read as a recipe comes back as a recipe
# of defaults — wrong data that looks like right data — instead of an error.
expect_caught "the-json-payload-is-read-tolerantly" "${UNIT_PROJECT}" \
  "FullyQualifiedName~LuiPayloadSerializerTests" \
  "sed -i '/UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,/d; /RespectRequiredConstructorParameters = true,/d' src/Nordmann.LUI/LuiPayloadSerializer.cs"

# Two contexts that know a type: the first one wins (issue #260, ADR-0072): the order of the Use calls decides — the silent precedence the
# registry refuses.
expect_caught "two-contexts-that-know-a-type-the-first-wins" "${UNIT_PROJECT}" \
  "FullyQualifiedName~LuiPayloadRegistryTests.Two_contexts_that_know_a_type_throw_naming_both" \
  "sed -i 's|        switch (known.Count)|        switch (Math.Min(known.Count, 1))|' src/Nordmann.LUI/Querying/FrozenPayloadRegistry.cs"

# An explicit registration loses to a context (issue #260, ADR-0072): the lookup skips the registrations of Use<T>.
expect_caught "an-explicit-registration-loses-to-a-context" "${UNIT_PROJECT}" \
  "FullyQualifiedName~LuiPayloadRegistryTests.Use_of_T_wins_over_a_context" \
  "sed -i 's|if (_serializers.TryGetValue(type, out var registered))|if (_serializers.TryGetValue(typeof(void), out var registered))|' src/Nordmann.LUI/Querying/FrozenPayloadRegistry.cs"

# The registry is not frozen (issue #260, ADR-0072): the catalog works on the dictionary the application can still change.
expect_caught "the-registry-is-not-frozen" "${UNIT_PROJECT}" \
  "FullyQualifiedName~LuiPayloadRegistryTests.A_change_after_the_catalog_was_opened_has_no_effect" \
  "sed -i 's|new FrozenPayloadRegistry(new Dictionary<Type, PayloadCodec>(_serializers), _contexts)|new FrozenPayloadRegistry(_serializers, _contexts)|' src/Nordmann.LUI/LuiPayloadRegistry.cs"

# The name of a payload type carries the assembly version (issue #260, ADR-0072): a rebuild with another version is a changed definition.
expect_caught "the-name-of-a-payload-type-carries-the-assembly-version" "${UNIT_PROJECT}" \
  "FullyQualifiedName~PayloadTypeNameTests" \
  "sed -i 's|_ = builder.Append(arity < 0 ? name : name\[..arity\]);|_ = builder.Append(arity < 0 ? name : name[..arity]).Append(type.Assembly.GetName().Version);|' src/Nordmann.LUI/Schema/PayloadTypeName.cs"

# Object is a payload type (issue #260, review of pull request 288): a source-generated context answers for System.Object, and an index of
# object holds the payloads of any type — the catch-all that the registry refuses.
expect_caught "object-is-a-payload-type" "${UNIT_PROJECT}" \
  "FullyQualifiedName~LuiPayloadRegistryTests.A_payload_type_that_is_no_single_type_is_refused_also_when_a_context_answers_for_it" \
  "sed -i 's|type == typeof(object) ? \"object\"|type == typeof(void) ? \"object\"|' src/Nordmann.LUI/Schema/PayloadTypeName.cs"

# (The old write path by name ignored the fingerprint — the rule went with the calls by name (#268): a definition without a payload type
# does not open an index that stores a format, which `the-format-is-not-part-of-the-fingerprint` and the mismatch tests hold.)

# A context that fails is cached as the exception it threw (issue #260, review of pull request 288): the same instance on every use, without
# the name of the definition.
expect_caught "a-failing-context-is-cached-as-its-own-exception" "${UNIT_PROJECT}" \
  "FullyQualifiedName~LuiPayloadRegistryTests.A_context_that_fails_is_kept_as_a_failure_and_thrown_anew_naming_the_definition" \
  "sed -i 's|catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException or ThreadAbortException))|catch (LuiConfigurationException exception)|' src/Nordmann.LUI/Querying/FrozenPayloadRegistry.cs"
