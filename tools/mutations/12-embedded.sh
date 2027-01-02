# An embedded index: the writes, the batches, the payload, the weights.
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# UpdateWeightMany (issue #339, ADR-0094) counts every pair, whether its key is there or not; takes a weight
# out of its range; or commits what it wrote before it was cancelled.
expect_caught "update-weight-many-counts-a-key-that-is-not-there" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~UpdateWeightManyTests.A_key_that_is_not_there_changes_nothing_and_is_not_counted" \
  "sed -i '/private static int UpdateWeights(/,/return updated;/ s/if (statements.UpdateWeight(key, weight, transaction))/if (statements.UpdateWeight(key, weight, transaction) || true)/' src/Nordmann.LUI/Indexes/EmbeddedIndex.cs"

expect_caught "update-weight-many-takes-a-weight-out-of-its-range" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~UpdateWeightManyTests.A_weight_out_of_its_range_changes_nothing_in_the_own_transaction_of_the_call" \
  "sed -i '/private static int UpdateWeights(/,/return updated;/ s/RowId.ValidateWeight(weight);//' src/Nordmann.LUI/Indexes/EmbeddedIndex.cs"

expect_caught "update-weight-many-is-not-cancelled" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~UpdateWeightManyTests.A_cancelled_call_changes_nothing" \
  "sed -i '/private static int UpdateWeights(/,/return updated;/ s/cancellationToken.ThrowIfCancellationRequested();//' src/Nordmann.LUI/Indexes/EmbeddedIndex.cs"

# The merge of an embedded index is one transaction again, or its steps do not end where they should (issue #337,
# ADR-0093): one optimize holds the write lock for the whole search index and writes all of it to the log, whatever
# the number of entries that changed. A merge in steps that ends early leaves segments, and every segment is one
# more look-up for every query; one that ends only with a step that finds nothing left does not end while two
# threads write.
expect_caught "an-embedded-sync-merges-with-one-optimize" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.No_step_of_the_merge_writes_more_than_a_part_of_the_search_index_to_the_log" \
  "sed -i 's/                _merge.Run(writer);/                Write(writer, source.Statements.Optimize);/' src/Nordmann.LUI/Indexes/EmbeddedSync.cs"
expect_caught "optimize-of-an-embedded-index-is-one-transaction" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.Optimize_merges_in_steps_down_to_one_segment" \
  "sed -i 's/        new EmbeddedMerge(database, source, guard).Run(writer);/        using (database.EnterWriter()) { Execute(writer, null, source.Statements.Optimize); }/' src/Nordmann.LUI/Indexes/EmbeddedCheck.cs"
expect_caught "a-step-of-the-embedded-merge-ignores-its-pages" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.The_merge_of_a_sync_runs_in_steps_each_in_a_transaction_of_its_own" \
  "sed -i 's/            merge.Parameters.AddWithValue(\"\$pages\", pages);/            merge.Parameters.AddWithValue(\"\$pages\", 1_000_000);/' src/Nordmann.LUI/Indexes/MergeSteps.cs"
expect_caught "the-embedded-merge-stops-after-one-step" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.A_sync_that_changed_one_entry_merges_its_segment_and_the_merged_index_into_one" \
  "sed -i 's/        return Total(connection, transaction) - before <= 1;/        return Total(connection, transaction) - before <= 1_000_000_000;/' src/Nordmann.LUI/Indexes/MergeSteps.cs"
expect_caught "the-embedded-merge-holds-the-write-lock-between-its-steps" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.A_write_of_another_thread_between_the_steps_of_the_merge_gets_the_lock_and_the_merge_ends" \
  "sed -i 's/        var steps = new MergeSteps(source.Statements, database.Seams.MergePages ?? DefaultPages);/        using var held = database.EnterWriter();\n        var steps = new MergeSteps(source.Statements, database.Seams.MergePages ?? DefaultPages);/' src/Nordmann.LUI/Indexes/EmbeddedMerge.cs"
expect_caught "the-embedded-merge-starts-over-on-every-step" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.A_write_of_another_thread_between_the_steps_of_the_merge_gets_the_lock_and_the_merge_ends" \
  "sed -i 's/_first ? statements.Merge : statements.LevelMerge/statements.Merge/' src/Nordmann.LUI/Indexes/MergeSteps.cs"
expect_caught "the-embedded-merge-leaves-usermerge-as-it-is" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.A_merge_of_two_segments_that_two_writes_come_beside_is_gone_on_with_to_its_end" \
  "sed -i '/            Execute(connection, transaction, statements.UserMerge);/d' src/Nordmann.LUI/Indexes/MergeSteps.cs"
expect_caught "the-embedded-merge-counts-its-steps-by-the-pages-of-the-file" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.A_merge_goes_to_its_end_in_a_file_of_any_page_size" \
  "sed -i 's/\"PRAGMA page_count;\") \* Scalar(connection, transaction, \"PRAGMA page_size;\");/\"PRAGMA page_count;\") * LeafBytes;/' src/Nordmann.LUI/Indexes/MergeSteps.cs"

expect_caught "the-embedded-merge-takes-a-quarter-of-its-steps" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.A_merge_goes_to_its_end_when_the_search_index_is_a_large_part_of_the_file" \
  "sed -i 's|return (bytes / LeafBytes / pages) + StepsBeside;|return (bytes / LeafBytes / pages / 4) + StepsBeside;|' src/Nordmann.LUI/Indexes/MergeSteps.cs"

expect_caught "the-embedded-merge-ends-only-with-a-step-that-finds-nothing-left" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedMergeTests.A_merge_ends_while_threads_write_single_entries_without_a_pause" \
  "sed -i 's/|| ++_steps >= _most;/|| ++_steps >= long.MaxValue;/' src/Nordmann.LUI/Indexes/MergeSteps.cs"

# The format is not part of the stored definition (issue #260, ADR-0072): the same type in another format is read silently.
expect_caught "the-format-is-not-part-of-the-fingerprint" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~PayloadFingerprintTests.The_same_type_in_another_format_throws_a_mismatch_naming_both_formats" \
  "sed -i 's|PayloadFormat: payload?.Format,|PayloadFormat: null,|' src/Nordmann.LUI/Schema/IndexDescription.cs"

# A second way to serialize appears in the options (issue #260, ADR-0072, #268): a catalog has one way to serialize payloads, the registry.
expect_caught "a-second-serializer-option-appears" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~PayloadFingerprintTests.The_registry_is_the_only_way_to_serialize_payloads" \
  "sed -i 's|    public LuiPragmas Pragmas { get; init; } = new();|    public LuiPragmas Pragmas { get; init; } = new();\n\n    /// <summary>x</summary>\n    public object? PayloadSerializer { get; init; }|' src/Nordmann.LUI/LuiCatalogOptions.cs && declare_public_api 'Nordmann.LUI.LuiCatalogOptions.PayloadSerializer.get -> object?' 'Nordmann.LUI.LuiCatalogOptions.PayloadSerializer.init -> void'"

# A payload that cannot be read is made a configuration error (issue #260, ADR-0072): a payload error is not a configuration error.
# (The other direction — a type the registry does not know wrapped as a payload error — cannot happen any more: the type is
# asked of the registry when the index is created or opened.)
expect_caught "a-payload-error-is-made-a-configuration-error" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~PayloadFingerprintTests.A_payload_that_cannot_be_read_is_a_payload_exception_and_not_a_configuration_exception" \
  "perl -0pi -e 's|failure = new LuiPayloadException\(indexName, key, typeof\(T\), exception.Message, exception\);\n            return default;|throw new LuiConfigurationException(exception.Message, exception);|' src/Nordmann.LUI/Querying/PayloadSource.cs"

# The unique index on fts_rowid comes back in an embedded index (issue #331, ADR-0082): 3.7 MB of 46 that no statement reads.
expect_caught "an-embedded-index-keeps-a-unique-index-on-the-packed-rowid" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedSchemaTests" \
  "sed -i 's|\$\"CREATE INDEX {ContentTable(indexName)}_prefix_1 ON|\$\"CREATE UNIQUE INDEX {ContentTable(indexName)}_rowid ON {ContentTable(indexName)}(fts_rowid);\",\n        \$\"CREATE INDEX {ContentTable(indexName)}_prefix_1 ON|' src/Nordmann.LUI/Schema/EmbeddedStatements.cs"

# FTS5 keeps the length of every entry again in an embedded index (issue #332, ADR-0082): 3.1 MB of 46 that no statement reads.
expect_caught "an-embedded-search-index-keeps-the-sizes-of-its-entries" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedSchemaTests" \
  "sed -i \"s|content_rowid = 'fts_rowid', columnsize = 0,|content_rowid = 'fts_rowid',|\" src/Nordmann.LUI/Schema/EmbeddedStatements.cs"

# The normalised text is stored again beside the text (issue #333, ADR-0082): a copy of every title that the triggers can compute.
expect_caught "an-embedded-index-stores-the-normalised-text-a-second-time" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedSchemaTests" \
  "sed -i 's|) VIRTUAL{CompactColumn(rules)},|) STORED{CompactColumn(rules)},|' src/Nordmann.LUI/Schema/EmbeddedStatements.cs"

# The same for the compact text of a multi-word index.
expect_caught "a-multi-word-index-stores-the-compact-text-a-second-time" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedSchemaTests" \
  "sed -i 's|SqlNormalizer.Compact(\"search_text\")}) VIRTUAL\";|SqlNormalizer.Compact(\"search_text\")}) STORED\";|' src/Nordmann.LUI/Schema/MultiWordRules.cs"
