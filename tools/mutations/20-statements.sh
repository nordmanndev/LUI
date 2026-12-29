# The recorded statements and their plans.
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# 26c-2c. The table of an embedded sync has a rowid again (issue #338): every key is stored twice, in the table and in the
# index of its primary key, and an unchanged sync of a million entries takes a second longer.
expect_caught "the-table-of-an-embedded-sync-stores-every-key-twice" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~StatementRecordTests" \
  "sed -i 's/(key TEXT PRIMARY KEY) WITHOUT ROWID;\";/(key TEXT PRIMARY KEY);\";/' src/Nordmann.LUI/Schema/EmbeddedSource.cs"

# 26c-2d. A query that the weight alone orders reads the text of every candidate again (issue #344), or the hits of such a
# query do not get their text.
expect_caught "a-query-by-the-weight-alone-reads-the-text-of-every-candidate" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~StatementRecordTests.The_statements_of_an_embedded" \
  "sed -i 's/query.IsPrefixPath ? _prefixReadsText : wordStarts || _candidateRowsSql is null;/query.IsPrefixPath ? _prefixReadsText : true;/' src/Nordmann.LUI/Querying/CandidateReader.cs"

expect_caught "update-weight-many-does-not-check-the-index-in-a-transaction-of-the-application" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~StatementRecordTests.The_statements_of_an_embedded" \
  "sed -i '/public int UpdateWeightMany(/,/return UpdateWeights(statements, weights, transaction, cancellationToken);/ s/CheckIn(transaction);//' src/Nordmann.LUI/Indexes/EmbeddedIndex.cs"

# A statement of LUI changes and no file shows it (issue #330): the record of the statements and their plans is what a reviewer reads, and
# a statement that is not the recorded one fails the test until the file is recorded anew.
expect_caught "a-statement-changes-and-the-record-does-not-show-it" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~StatementRecordTests.The_statements_of_an_embedded_single_word_index_are_the_recorded_ones" \
  "sed -i 's|FROM {ContentTable} ORDER BY doc_id;|FROM {ContentTable} ORDER BY key;|' src/Nordmann.LUI/Schema/EmbeddedSource.cs"

# The same for a linked index with text keys (issue #330): without the fixed order of CROSS JOIN the statements of the changed rows
# have another text, and SQLite is free to plan them another way.
expect_caught "a-statement-of-a-linked-index-changes-and-the-record-does-not-show-it" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~StatementRecordTests.The_statements_of_a_linked_index_with_text_keys_are_the_recorded_ones" \
  "sed -i 's|c CROSS JOIN|c JOIN|g' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# A statement is added to a content source for an operation the record does not run (issue #330): the record has a gap, and nobody sees it.
expect_caught "a-statement-of-a-source-that-no-operation-of-the-record-runs" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~StatementRecordTests.The_statements_of_a_linked_index_with_whole_number_keys_are_the_recorded_ones" \
  "sed -i 's|    internal string PendingCountSql => |    internal string NobodyRunsThisSql => \$\"SELECT max(rowid) FROM {PendingTable};\";\n\n    internal string PendingCountSql => |' src/Nordmann.LUI/Schema/LinkedSource.cs"

# The same for a statement the library holds as a constant, outside a content source (issue #330).
expect_caught "a-constant-statement-that-no-operation-of-the-records-runs" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~StatementRecordTests.Every_statement_the_library_holds_as_a_constant_is_in_a_record" \
  "sed -i 's|    internal const string GenerationSql = |    internal const string NobodyRunsThisSql = \"SELECT max(sync_generation) FROM lui_meta;\";\n\n    internal const string GenerationSql = |' src/Nordmann.LUI/Indexes/SyncLease.cs"
