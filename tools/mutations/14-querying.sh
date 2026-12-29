# A query: the candidates, the ranking, the prefix path, the explanation.
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# The lazy similarity of ADR-0008 — the ranking measures every candidate
# again, and the promise that a group that cannot reach the hits costs
# nothing is gone.
expect_caught "the-lazy-similarity-is-gone" "${UNIT_PROJECT}" \
  "A_group_that_cannot_reach_the_hits_never_has_its_similarity_computed" \
  "sed -i 's|for (var g = 0; g < GroupCount \&\& result.Count < take; g++)|for (var g = 0; g < GroupCount; g++)|' src/Nordmann.LUI/Querying/Ranker.cs"

# The payload is not loaded with the query (ADR-0074): the hit holds the default of its type, where the payload was to
# be. It builds; the test that reads the payload of a hit has to see the value.
expect_caught "the-payload-is-not-loaded-with-the-query" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~HitPayloadTests" \
  "sed -i 's|Payload = hit.RequirePayload<TPayload>(),|Payload = default!,|' src/Nordmann.LUI/LuiHitOfKeyAndPayload.cs"

# A map that returns null is no failure (ADR-0074): the null check is skipped for a payload that was built.
expect_caught "a-map-that-returns-null-is-no-failure" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~HitPayloadTests" \
  "sed -i -e 's|^        if (stored is null)\$|        if (stored is null \&\& serialized)|' -e 's|stored.GetType()|stored!.GetType()|' -e 's|(byte\[\])stored,|(byte[])stored!,|' src/Nordmann.LUI/Querying/PayloadSource.cs"

# A map that throws escapes as it threw (ADR-0074): the query does not name the index, the key and the type.
expect_caught "a-throwing-map-is-not-wrapped" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~HitPayloadTests" \
  "sed -i 's|when (_payloadType is not null && exception is not (OperationCanceledException or LuiPayloadException))|when (_payloadType is not null \&\& exception.Message.Length < 0)|' src/Nordmann.LUI/Querying/ColumnPayload.cs"

# The runtime of a handle without a payload type selects the payload column again (ADR-0074): the bytes that the old
# calls stored are copied for every hit of a query that has no use for them.
expect_caught "a-handle-without-a-payload-type-reads-the-payload-column" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~HitPayloadTests" \
  "sed -i 's|hitPayload: codec is null ? new NoPayload(name) : null),|hitPayload: null),|' src/Nordmann.LUI/Indexes/IndexRuntimes.cs"

# The hits of a query that the weight alone orders do not get their text (issue #344): the candidates carry none, so
# the hits have to read it.
expect_caught "the-hits-of-a-query-by-the-weight-alone-get-no-text" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~WeightOnlyCandidateTests.A_query_by_the_weight_alone_answers_what_the_statement_with_the_texts_answers_field_by_field" \
  "sed -i 's/textFromHits: !_candidates.CarriesText(query, wordStarts),/textFromHits: !_candidates.CarriesText(query, wordStarts: true),/' src/Nordmann.LUI/Querying/QueryRunner.cs"

# The names of the parameters of the hits statement are made anew for every query (issue #336): 20 strings, up to 1,000.
expect_caught "a-query-makes-the-names-of-the-hit-parameters-anew" "${UNIT_PROJECT}" \
  "FullyQualifiedName~HitParameterNameTests" \
  "sed -i 's#internal static string ParameterName(int index) => ParameterNames\[index\];#internal static string ParameterName(int index) => \$\"\$d{index}\";#' src/Nordmann.LUI/Querying/HitReader.cs"

# A query that asks for an explanation gets none (#380, ADR-0085): the switch is read nowhere.
expect_caught "a-query-that-asks-for-an-explanation-gets-none" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~ExplanationTests" \
  "sed -i 's#^        options.Explain\$#        false#' src/Nordmann.LUI/Querying/QueryRunner.cs"

# The distance of a correction of several words is the distance of its last word, not their sum (#380).
expect_caught "the-distance-of-a-correction-is-not-summed-over-its-words" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~The_distance_of_a_query_of_several_words_is_the_sum_of_its_words" \
  "sed -i 's#distance += edits is null#distance = edits is null#' src/Nordmann.LUI/Typos/TypoDictionary.cs"
