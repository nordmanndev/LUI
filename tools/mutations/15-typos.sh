# The typo tolerance: the distance, the reach, the dictionary.
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# Two indexes share one typo dictionary (ADR-0025, owner's requirement in #48):
# the registry is keyed by a constant, not by the name of the index — a search
# among tags would be corrected towards names.
expect_caught "two-indexes-share-one-typo-dictionary" "${UNIT_PROJECT}" \
  "FullyQualifiedName~TypoDictionaryStateTests" \
  "sed -i 's|^            indexName,\$|            \"shared\",|' src/Nordmann.LUI/Typos/TypoDictionaries.cs"

# The bulk build of the typo dictionary forgets to commit its staging area
# (ADR-0025): SymSpell has the words, and none of them is searchable.
expect_caught "a-build-never-commits-its-staging-area" "${UNIT_PROJECT}" \
  "FullyQualifiedName~TypoDictionaryStateTests" \
  "sed -i 's|symSpell.CommitStaged(stage);|_ = stage;|' src/Nordmann.LUI/Typos/TypoDictionary.cs"

# A batch written during a build of the typo dictionary is not queued (issue #107): the words of a Sync during a
# rebuild would be lost with the swap.
expect_caught "a-batch-lost-with-the-swap" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_batch_written_during_a_rebuild_is_not_lost_with_the_swap" \
  "sed -i 's|                    pending.Enqueue(text);|                    _ = text;|' src/Nordmann.LUI/Typos/TypoDictionary.cs"

# The distance of the index is not the distance of its definition (ADR-0054): an opened index forgets how its
# dictionary was built, and a query has to ask for the correction again. The test that opens the catalog a
# second time has to notice.
expect_caught "the-distance-does-not-survive-a-restart" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~An_opened_index_keeps_its_distance_and_corrects_without_the_query_asking_for_it" \
  "sed -i 's|typoDistance: entry.Definition.TypoDistance,|typoDistance: LuiTypoDistance.None,|' src/Nordmann.LUI/Indexes/IndexRuntimes.cs"

# The distance of the index never reaches its dictionary (ADR-0054): every index forgives one error, whatever
# its definition says. The index that forgives nothing would build a dictionary — and pay for it.
expect_caught "the-distance-of-the-index-never-reaches-its-dictionary" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~An_index_that_forgives_nothing_builds_no_dictionary" \
  "sed -i 's|Distance: distance, Reach: reach));|Distance: LuiTypoDistance.OneError, Reach: reach));|' src/Nordmann.LUI/Typos/TypoDictionaries.cs"

# The correction always forgives one error (ADR-0054): the enumeration is a number again, and the index that
# forgives two errors forgives one. The typo of two errors has to stay uncorrected.
expect_caught "the-correction-always-forgives-one-error" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_typo_of_two_errors_is_corrected_by_the_index_that_forgives_two_and_by_no_other" \
  "sed -i 's|suggestions.Add(Suggest(symSpell, search.AsSpan(word.Start, word.Length), (int)_distance, _longestBeginning, edits));|suggestions.Add(Suggest(symSpell, search.AsSpan(word.Start, word.Length), 1, _longestBeginning, edits));|' src/Nordmann.LUI/Typos/TypoDictionary.cs"

# The guard of the distance None sits in the caller that asks, not in the thing that builds
# (ADR-0054, review of pull request #126, I1): the guard fires only when the dictionary is already
# built — and it never is, while a build starts. A rebuild of an index that forgives nothing builds
# the dictionary: 138 MB for a correction that is never made.
expect_caught "a-rebuild-that-forgives-nothing-builds-a-dictionary" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_rebuild_of_an_index_that_forgives_nothing_builds_no_dictionary" \
  "sed -i 's|        if (_distance == LuiTypoDistance.None)|        if (IsBuilt \&\& _distance == LuiTypoDistance.None)|' src/Nordmann.LUI/Typos/TypoDictionary.cs"
# The query path drops a duplicate again (ADR-0055): the uniqueness of a text belongs to the data, so the
# library answers with one hit per entry — a candidate whose search form was seen is dropped again, and the
# four restated tests notice.
expect_caught "a-duplicate-of-a-text-is-dropped-again" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~Two_spellings_of_one_text_are_two_hits|FullyQualifiedName~The_priority_leads_the_hits|FullyQualifiedName~The_correction_is_not_swallowed|FullyQualifiedName~The_input_and_its_correction_keep" \
  "sed -i 's|        var read = 0;|        var seen = new HashSet<string>(StringComparer.Ordinal);\\n        var read = 0;|' src/Nordmann.LUI/Querying/CandidateReader.cs && sed -i 's|            candidates\\[count++\\] = new Scored { RowId = reader.GetInt64(0), Text = text, WordStart = start, Variant = variant };|            if (seen.Add(Normalizer.ToSearchForm(text, _normalization))) { candidates[count++] = new Scored { RowId = reader.GetInt64(0), Text = text, WordStart = start, Variant = variant }; }|' src/Nordmann.LUI/Querying/CandidateReader.cs"

# A count threshold that drops the light words (issue #44): the contract with SymSpell says that a word with the
# weight zero is a word — SymSpell drops a count of 0, so LUI adds one. A threshold of two would drop the light
# words, and the correction of them would be gone.
expect_caught "a-count-threshold-that-drops-the-light-words" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoContractTests.The_count_threshold_is_one" \
  "sed -i 's|countThreshold: 1|countThreshold: 2|' src/Nordmann.LUI/Typos/TypoDictionary.cs"

# The distance of the stored definition does not reach the embedded index that the typed way opens (issue #265, ADR-0054, review of
# pull request 286): the control the-distance-does-not-survive-a-restart bites on the old path only.
expect_caught "the-typed-path-forgets-the-distance-of-the-index" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~An_index_opened_through_its_definition_keeps_its_distance_and_corrects_without_the_query_asking_for_it" \
  "sed -i 's|^                    typoDistance: entry.Definition.TypoDistance,|                    typoDistance: LuiTypoDistance.None,|' src/Nordmann.LUI/Indexes/IndexRuntimes.cs"

# A letter left out of a long word is looked up by the head of ten letters only (#381): the shorter heads are never
# asked, and `zitrnenkuchen` finds nothing again.
expect_caught "a-letter-left-out-of-a-long-word-is-not-corrected" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_letter_left_out_of_a_long_word_is_corrected" \
  "sed -i 's#length >= longestBeginning - distance; length--#length >= longestBeginning; length--#' src/Nordmann.LUI/Typos/TypoDictionary.cs"

# A shorter head offers every beginning it finds (review of #386): a letter fixed in the head of nine, with a second typo kept in
# the rest, pushes the right correction of the head of ten out.
expect_caught "a-shorter-head-pushes-the-right-correction-out" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~Two_letters_wrong_in_a_long_word_are_not_pushed_out_by_a_shorter_head" \
  "sed -i 's#.FindAll(item => CodePointCount(item.term) == longestBeginning);#.FindAll(item => item.distance > 0);#' src/Nordmann.LUI/Typos/TypoDictionary.cs"

# At two errors the head of eight is never asked (review of #386): two letters left out of a long word are not corrected.
expect_caught "two-letters-left-out-are-not-corrected-at-two-errors" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~At_two_errors_two_letters_left_out_of_a_long_word_are_corrected" \
  "sed -i 's#length >= longestBeginning - distance; length--#length >= longestBeginning - 1; length--#' src/Nordmann.LUI/Typos/TypoDictionary.cs"

# A shorter head keeps only its closest suggestions before the filter (review round 3 of #386): a beginning of another length one
# edit away hides the beginning of ten letters two edits away.
expect_caught "a-nearer-beginning-hides-the-beginning-of-ten" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~At_two_errors_two_letters_left_out_of_a_long_word_are_corrected" \
  "sed -i 's#symSpell.Lookup(shorter, SymSpell.Verbosity.All, distance)#symSpell.Lookup(shorter, SymSpell.Verbosity.Closest, distance)#' src/Nordmann.LUI/Typos/TypoDictionary.cs"

# The reach of the typo tolerance (issue #437, ADR-0095): the dictionary is built with ten letters whatever the index says;
# a single write learns ten letters; the head of a lookup stays at ten; the reach is not stored, or the default is; another
# reach is not a mismatch; the reach of an index that corrects nothing is stored; a value outside the steps is taken; the
# distance set again takes the reach back; the linked builders do not take it.
expect_caught "the-dictionary-is-built-with-ten-letters-whatever-the-reach" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.An_error_is_corrected_as_far_into_the_word_as_the_reach_goes" \
  "sed -i 's#_longestBeginning = (int)reach;#_longestBeginning = 10;#' src/Nordmann.LUI/Typos/TypoDictionary.cs"

expect_caught "the-words-of-the-dictionary-stop-at-ten-letters" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests" \
  "sed -i 's#if (++codePoints > _longestBeginning)#if (++codePoints > 10)#' src/Nordmann.LUI/Typos/TypoDictionary.cs"

expect_caught "the-head-of-a-lookup-stays-at-ten-letters" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests" \
  "sed -i 's#(int)_distance, _longestBeginning, edits)#(int)_distance, 10, edits)#' src/Nordmann.LUI/Typos/TypoDictionary.cs"

expect_caught "the-reach-does-not-reach-the-dictionary-of-an-embedded-index" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.A_single_write_is_learned_with_the_reach_of_the_index" \
  "sed -i 's#typoDistance, source.Definition.ToJson(), source.Definition.Reach);#typoDistance, source.Definition.ToJson());#' src/Nordmann.LUI/Indexes/EmbeddedIndex.cs"

expect_caught "the-reach-does-not-reach-the-dictionary-of-a-linked-index" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.A_linked_index_takes_the_reach" \
  "sed -i 's#typoDistance, source.Definition.ToJson(), source.Definition.Reach);#typoDistance, source.Definition.ToJson());#' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

expect_caught "a-dictionary-that-is-replaced-is-built-with-ten-letters" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.A_dictionary_that_replaces_one_of_another_definition_has_the_reach_of_its_own" \
  "sed -i 's#: new TypoDictionary(normalization, texts, distance, reach);#: new TypoDictionary(normalization, texts, distance);#' src/Nordmann.LUI/Typos/TypoDictionaries.cs"

# A stored definition is read into the form in which it is written (ADR-0095, decision 10; review of pull request #443).
expect_caught "a-stored-default-reach-is-another-definition" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.A_stored_definition_that_names_the_default_is_the_definition_without_a_reach" \
  "sed -i 's#return reach == LuiTypoReach.TenLetters || definition.TypoDistance == LuiTypoDistance.None#return definition.TypoDistance == LuiTypoDistance.None#' src/Nordmann.LUI/Schema/IndexDefinition.cs"

expect_caught "a-stored-reach-of-an-index-that-corrects-nothing-is-compared" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.A_stored_reach_of_an_index_that_corrects_nothing_is_not_compared" \
  "sed -i 's#return reach == LuiTypoReach.TenLetters || definition.TypoDistance == LuiTypoDistance.None#return reach == LuiTypoReach.TenLetters#' src/Nordmann.LUI/Schema/IndexDefinition.cs"

expect_caught "a-stored-reach-that-is-no-step-is-read" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.A_stored_reach_that_is_none_of_the_steps_is_no_definition_of_this_version" \
  "sed -i 's#if (reach is not (LuiTypoReach.TenLetters or LuiTypoReach.TwelveLetters or LuiTypoReach.FifteenLetters))#if (json.Length == 0 \&\& reach is not (LuiTypoReach.TenLetters or LuiTypoReach.TwelveLetters or LuiTypoReach.FifteenLetters))#' src/Nordmann.LUI/Schema/IndexDefinition.cs"

expect_caught "the-reach-is-not-stored" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.The_reach_is_part_of_the_stored_definition" \
  "sed -i 's#Options.TypoReach == LuiTypoReach.TenLetters ? null : Options.TypoReach;#Options.TypoReach == LuiTypoReach.TenLetters ? null : LuiTypoReach.TenLetters;#' src/Nordmann.LUI/Schema/IndexDescription.cs"

expect_caught "the-default-reach-is-stored" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.The_reach_is_part_of_the_stored_definition" \
  "sed -i 's#Options.TypoDistance == LuiTypoDistance.None || Options.TypoReach == LuiTypoReach.TenLetters ? null#Options.TypoDistance == LuiTypoDistance.None ? null#' src/Nordmann.LUI/Schema/IndexDescription.cs"

expect_caught "the-reach-of-an-index-that-corrects-nothing-is-stored" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests" \
  "sed -i 's#Options.TypoDistance == LuiTypoDistance.None || Options.TypoReach == LuiTypoReach.TenLetters ? null#Options.TypoReach == LuiTypoReach.TenLetters ? null#' src/Nordmann.LUI/Schema/IndexDescription.cs"

expect_caught "another-reach-is-not-a-mismatch" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests.An_index_that_exists_is_not_created_again_or_opened_with_another_reach" \
  "sed -i '/Add(fields, \"typoReach\", stored.Reach, declared.Reach);/d' src/Nordmann.LUI/Indexes/IndexStore.cs"

expect_caught "the-list-of-the-indexes-says-ten-letters-for-every-index" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypoReachTests" \
  "sed -i '/TypoReach = definition.Reach,/d' src/Nordmann.LUI/CatalogMaintenance.cs"

for builder in LuiEmbeddedIndexBuilder LuiLinkedIndexBuilder LuiLinkedIndexBuilderOfPayload; do
  expect_caught "a-reach-outside-the-steps-is-taken-${builder}" "${INTEGRATION_PROJECT}" \
    "FullyQualifiedName~TypoReachTests.A_reach_that_is_none_of_the_steps_is_refused" \
    "sed -i 's#if (reach is not (LuiTypoReach.TenLetters or LuiTypoReach.TwelveLetters or LuiTypoReach.FifteenLetters))#if (reach is (LuiTypoReach)(-1))#' src/Nordmann.LUI/${builder}.cs"

  expect_caught "the-builder-drops-the-reach-${builder}" "${INTEGRATION_PROJECT}" \
    "FullyQualifiedName~TypoReachTests" \
    "sed -i 's#_options = _options with { TypoReach = reach };#_ = reach;#' src/Nordmann.LUI/${builder}.cs"

  expect_caught "the-distance-set-again-takes-the-reach-back-${builder}" "${INTEGRATION_PROJECT}" \
    "FullyQualifiedName~TypoReachTests" \
    "sed -i 's#_options = _options with { TypoDistance = distance };#_options = _options with { TypoDistance = distance, TypoReach = LuiTypoReach.TenLetters };#' src/Nordmann.LUI/${builder}.cs"
done

# A query widens the distance of an index that forgives nothing, and is told that a dictionary that never comes is not ready (#380).
expect_caught "a-query-of-an-index-that-forgives-nothing-waits-for-a-dictionary" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_query_cannot_widen_the_distance_of_its_index" \
  "sed -i 's#=> _typoDefault != LuiTypoDistance.None \&\& (options.TypoTolerance ?? true);#=> options.TypoTolerance ?? _typoDefault != LuiTypoDistance.None;#' src/Nordmann.LUI/Querying/QueryRunner.cs"
