# The normalisation as SQL and as C#.
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# The noncharacters U+FFFE and U+FFFF (issue #416, ADR-0091): the SQL side leaves them to the tokenizer again, the probe asks for them again
# or forgets U+FFFD, a sync keeps the prefix keys of 0.7.0, and the table loses one of them — its fingerprint would refuse every index that exists.
expect_caught "the-sql-side-leaves-the-noncharacters-to-the-tokenizer" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~NoncharacterTests.The_sql_side_and_the_normalizer_fold_them_to_the_replacement_character" \
  "sed -i 's|var folded = .*;|var folded = expression;|' src/Nordmann.LUI/Normalization/SqlNormalizer.cs"
expect_caught "the-probe-asks-for-the-noncharacters" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~NoncharacterTests.The_probe_does_not_ask_the_tokenizer_for_them" \
  "sed -i '/probes.RemoveWhere(TokenizerFold.IsFoldedByLui);/d' src/Nordmann.LUI/Normalization/FoldProbe.cs"
expect_caught "the-probe-forgets-the-replacement-character" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~NoncharacterTests.The_probe_asks_for_the_replacement_character" \
  "sed -i '/probes.Add(0xFFFD);/d' src/Nordmann.LUI/Normalization/FoldProbe.cs"
expect_caught "a-sync-keeps-a-noncharacter-in-the-prefix-keys" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.An_entry_of_0_7_0_that_begins_with_a_noncharacter_is_written_again_once&DisplayName~textKeys: False" \
  "sed -i 's| OR {p.HasOldPrefixKeys}||' src/Nordmann.LUI/Schema/LinkedStatements.cs"
expect_caught "a-sync-of-text-keys-keeps-a-noncharacter-in-the-prefix-keys" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.An_entry_of_0_7_0_that_begins_with_a_noncharacter_is_written_again_once&DisplayName~textKeys: True" \
  "sed -i 's| OR {p.HasOldPrefixKeys}||' src/Nordmann.LUI/Schema/LinkedStatements.cs"
expect_caught "a-sync-asks-for-the-character-and-not-whether-the-folding-changes-the-key" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_sync_of_texts_that_begin_with_the_replacement_character_or_a_noncharacter_writes_them_once" \
  "sed -i 's/s.prefix_2 IS NOT {SqlNormalizer.Transliteration(\"s.prefix_2\", germanTransliteration: false)}/instr(s.prefix_2, char(65533)) > 0/; s/ AND s.prefix_2 IS NOT substr({Prefix}, 1, 2))/ AND {Prefix} IS NOT NULL)/' src/Nordmann.LUI/Schema/LinkedParts.cs"
expect_caught "a-sync-does-not-ask-what-the-row-gives" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_sync_of_a_broken_text_whose_prefix_becomes_a_noncharacter_writes_it_once" \
  "sed -i 's/ AND s.prefix_2 IS NOT substr({Prefix}, 1, 2))/ AND {Prefix} IS NOT NULL)/' src/Nordmann.LUI/Schema/LinkedParts.cs"
expect_caught "the-fold-table-loses-a-noncharacter" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~NoncharacterTests.The_fingerprint_of_the_table_is_the_one_the_files_since_0_5_0_hold" \
  "sed -i '/^FFFE FFFD\$/d' src/Nordmann.LUI/Normalization/tokenizer-fold.txt"
