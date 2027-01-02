# Check, Rebuild, Optimize and CheckPayloads.
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# An entry whose payload is not stored is read as a payload (ADR-0074): the null check is skipped for stored bytes.
expect_caught "a-payload-that-is-not-stored-is-no-failure" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~CheckPayloadsTests" \
  "sed -i -e 's|^        if (stored is null)\$|        if (stored is null \&\& !serialized)|' -e 's|stored.GetType()|stored!.GetType()|' -e 's|(byte\[\])stored,|(byte[])stored!,|' src/Nordmann.LUI/Querying/PayloadSource.cs"

# CheckPayloads converts the key only of an unreadable payload (ADR-0074, #268): a damaged stored key of a readable entry is reported healthy,
# while the query throws a LuiKeyException. The test of the damaged key has to notice.
expect_caught "check-payloads-skips-the-key-of-a-readable-entry" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~CheckPayloadsTests.A_damaged_stored_key_fails_CheckPayloads" \
  "sed -i 's|                    var typedKey = KeyConversion.FromText<TKey>(key, call.Self.Name);|                    var typedKey = default(TKey)!;|' src/Nordmann.LUI/LuiEmbeddedIndexOfKeyAndPayload.cs"

# CheckPayloads reads without the guard of the handle (ADR-0075, ADR-0074): an index that was created again with
# another definition is read as if it were the old one.
expect_caught "check-payloads-skips-the-guard" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~CheckPayloadsTests" \
  "perl -0pi -e 's|(using var snapshot = connection.BeginTransaction\(deferred: true\);\n)        guard\?\.Check\(connection, snapshot\);\n(\n        using var command = Command\(connection, snapshot, source.Statements.Payloads\))|\$1\$2|' src/Nordmann.LUI/Indexes/EmbeddedCheck.cs"

# CheckPayloads stops at the first entry it cannot read (ADR-0074): the list is not every entry.
expect_caught "check-payloads-stops-at-the-first-unreadable-entry" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~CheckPayloadsTests" \
  "sed -i 's|                        unreadable.Add(new LuiUnreadablePayload<TKey> { Key = typedKey, Message = failure.Message });|                        if (unreadable.Count == 0) { unreadable.Add(new LuiUnreadablePayload<TKey> { Key = typedKey, Message = failure.Message }); }|' src/Nordmann.LUI/LuiEmbeddedIndexOfKeyAndPayload.cs"

# CheckPayloads throws the exception of an entry it cannot read, and catches it (issue #440): on an index whose payload type
# changed, one exception of the library for every entry, beside the one of the serializer.
expect_caught "check-payloads-throws-for-every-unreadable-entry" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~CheckPayloadsTests.CheckPayloads_throws_no_exception_of_its_own_for_an_entry_it_cannot_read" \
  "perl -0pi -e 's|if \(payloads\.Failure<TPayload>\(bytes, key\) is \{ \} failure\)|LuiPayloadException? failure = null; try { _ = payloads.Require<TPayload>(bytes, key); } catch (LuiPayloadException thrown) { failure = thrown; } if (failure is not null)|' src/Nordmann.LUI/LuiEmbeddedIndexOfKeyAndPayload.cs"

# The removal at the end of an embedded sync begins after the empty key instead of before every key (issue #338):
# the table of the run has no rowid, the removal goes through it by the key, and the empty key is a key. Or a
# batch of the removal takes every key that is left out of the table, and the next batch finds none.
expect_caught "the-removal-of-an-embedded-sync-begins-after-the-empty-key" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~SyncCheckRebuildTests.The_keys_the_source_did_not_have_are_removed_a_batch_at_a_time_in_the_order_of_the_keys" \
  "sed -i \"s/=> \\\$\\\"SELECT key FROM {start} ORDER BY key LIMIT \\\$n;\\\";/=> \\\$\\\"SELECT key FROM {start} WHERE key > '' ORDER BY key LIMIT \\\$n;\\\";/\" src/Nordmann.LUI/Schema/EmbeddedStatements.cs"

expect_caught "a-batch-of-the-removal-forgets-every-key-that-is-left" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~SyncCheckRebuildTests.The_keys_the_source_did_not_have_are_removed_a_batch_at_a_time_in_the_order_of_the_keys" \
  "sed -i 's/WHERE key IN (SELECT key FROM {start} ORDER BY key LIMIT \$n);\";/WHERE key IN (SELECT key FROM {start});\";/' src/Nordmann.LUI/Schema/EmbeddedStatements.cs"

# A call by name that takes a stale snapshot for the truth (issue #273, ADR-0076): the index that another process created again with another definition is
# a mismatch for a caller that declared no definition — a false exception, thrown from a snapshot that the file has left.
expect_caught "a-call-by-name-throws-a-mismatch-from-a-stale-snapshot" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.An_index_that_was_created_again_with_another_definition_is_used_as_it_is_stored_and_throws_no_mismatch" \
  "sed -i 's|LuiDefinitionMismatchException \&\& runtime.Guard.HasFailed)|LuiDefinitionMismatchException \&\& runtime.Guard.HasFailed \&\& exception is null)|' src/Nordmann.LUI/CatalogMaintenance.cs"

# Indexes() reads the definitions from the file at every call (issue #273, ADR-0076): the definition fields come from memory, and only a move of the
# schema counter reads lui_meta again.
expect_caught "indexes-reads-the-definitions-from-the-file-at-every-call" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.Indexes_executes_no_SQL_for_the_definition_fields" \
  "sed -i 's|        _ = StoredIndexes.ReloadIfChanged();|        _ = StoredIndexes.Reload();|' src/Nordmann.LUI/CatalogMaintenance.cs"

# Indexes() lists the memory of the catalog without asking whether the file moved (issue #273, ADR-0076): an index that another process created or dropped is
# not in the list — a stale list.
expect_caught "indexes-lists-a-stale-snapshot" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.Indexes_finds_an_index_that_another_catalog_created_after_the_open" \
  "sed -i 's|        _ = StoredIndexes.ReloadIfChanged();|        _ = StoredIndexes.Current;|' src/Nordmann.LUI/CatalogMaintenance.cs"

# Rebuild of a linked index is not refused (issue #273, ADR-0076): the cast of the runtime fails instead of the message of the issue.
expect_caught "rebuild-of-a-linked-index-is-not-refused" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.Rebuild_of_a_linked_index_throws_with_the_message" \
  "sed -i 's|            entry => string.Equals(entry.Source, LinkedSource.SourceName, StringComparison.Ordinal)|            entry => entry is null|' src/Nordmann.LUI/CatalogMaintenance.cs"

# The refusal of Rebuild is thrown from a snapshot that the file has not been asked about (issue #273, ADR-0076): a linked name that another process
# created again as an embedded index is refused for what it was.
expect_caught "rebuild-is-refused-on-the-word-of-a-stale-snapshot" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.A_linked_name_that_another_catalog_created_again_as_an_embedded_index_is_rebuilt_and_not_refused" \
  "perl -0pi -e 's|                if \(StoredIndexes.Refresh\(snapshot\)\)\n                \{\n                    continue;\n                \}\n\n                throw refusal;|                throw refusal;|' src/Nordmann.LUI/CatalogMaintenance.cs"

# A missing name reloads the definitions twice (issue #273, ADR-0076): the name that a user types on an admin endpoint costs two reads of lui_meta,
# and the memory of the missing name does not save the second one.
expect_caught "a-missing-name-reloads-twice" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.A_missing_name_asked_twice_reloads_once" \
  "perl -0pi -e 's|(FindStoredByName\(string name, out StoredIndexes.Snapshot snapshot\)\n    \{\n        while \(true\)\n        \{\n)|\$1            _ = StoredIndexes.Reload();\n|' src/Nordmann.LUI/CatalogMaintenance.cs"

# The state of a typo dictionary in the list is the one of a dictionary of another definition (issue #273, ADR-0076): the index was created again under the same name,
# and the dictionary of the old definition is reported as the dictionary of the new one.
expect_caught "indexes-reports-the-dictionary-of-another-definition" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.The_dictionary_of_another_definition_is_not_the_dictionary_of_the_stored_one" \
  "sed -i 's|_byIndex.TryGetValue(indexName, out var entry) \&\& string.Equals(entry.Fingerprint, fingerprint, StringComparison.Ordinal)|_byIndex.TryGetValue(indexName, out var entry)|' src/Nordmann.LUI/Typos/TypoDictionaries.cs"

# The runtime by name knows no payload columns (issue #273, review of pull request 292, B1): Check(name) of a linked index says healthy after the application dropped a column the payload is
# built from.
expect_caught "check-by-name-ignores-the-payload-columns" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.Check_by_name_finds_a_payload_column_that_is_gone_from_the_table_without_a_map" \
  "sed -i 's|entry, counter, byName: true);|entry, counter);|' src/Nordmann.LUI/Indexes/IndexRuntimes.cs"

# A definition that is no JSON surfaces as the bare error of the parser (issue #273, review of pull request 292, B2): it names no index, and the operator of an admin endpoint cannot tell which one to drop.
expect_caught "a-malformed-definition-names-no-index" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.A_row_that_cannot_be_read_is_a_mismatch_that_names_the_index_on_every_path_and_spoils_no_other_index" \
  "sed -i 's|        catch (System.Text.Json.JsonException exception)\$|        catch (System.Text.Json.JsonException exception) when (json is null)|' src/Nordmann.LUI/Indexes/IndexStore.cs"

# A definition of 'null' is an InvalidOperationException that is no LuiException (issue #273, review of pull request 292, B2).
expect_caught "an-empty-definition-is-no-mismatch" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.A_row_that_cannot_be_read_is_a_mismatch_that_names_the_index_on_every_path_and_spoils_no_other_index" \
  "sed -i 's|throw new LuiDefinitionMismatchException(indexName, \"an empty definition\", \"a definition of this version\", advice)|throw new InvalidOperationException(\"empty\")|' src/Nordmann.LUI/Indexes/IndexStore.cs"

# The drop does not take a row it cannot read (issue #273, ADR-0076): the way out of a damaged row is closed.
expect_caught "the-drop-cannot-take-a-damaged-row" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.A_row_that_cannot_be_read_is_a_mismatch_that_names_the_index_on_every_path_and_spoils_no_other_index" \
  "sed -i 's|        catch (System.Text.Json.JsonException)\$|        catch (System.Text.Json.JsonException) when (indexName is null)|' src/Nordmann.LUI/Indexes/IndexStore.cs"

# A damaged row of a linked index is dropped as an embedded one (issue #273, review of pull request 292, round 2): the source column is not read, the outbox table stays and the next Create fails.
expect_caught "a-damaged-linked-row-is-dropped-as-an-embedded-index" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.A_damaged_row_of_a_linked_index_is_dropped_as_a_linked_index_and_its_triggers_go_only_with_the_flag" \
  "sed -i 's|        var source = stored?.Source ?? sourceName;|        var source = stored?.Source ?? EmbeddedSource.SourceName;|' src/Nordmann.LUI/Indexes/IndexStore.cs"

# The drop of a damaged linked row removes the triggers of the application without dropTriggers (issue #273, review of pull request 292, round 2).
expect_caught "a-damaged-linked-row-loses-its-triggers-without-the-flag" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.A_damaged_row_of_a_linked_index_is_dropped_as_a_linked_index_and_its_triggers_go_only_with_the_flag" \
  "sed -i 's|        if (!dropTriggers \&\& string.Equals(source, LinkedSource.SourceName, StringComparison.Ordinal) \&\& HasTriggers|        if (false \&\& string.Equals(source, LinkedSource.SourceName, StringComparison.Ordinal) \&\& HasTriggers|' src/Nordmann.LUI/Indexes/IndexStore.cs"

# A row whose source cannot be read is guessed instead of refused (issue #273, review of pull request 292, round 3): DropIndex runs the statements of an embedded index and takes the
# triggers of the application's table without dropTriggers.
expect_caught "a-row-of-an-unknown-source-is-dropped-by-a-guess" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.A_row_whose_source_cannot_be_read_is_refused_and_nothing_is_dropped" \
  "sed -i 's|        if (existed \&\& stored is null \&\& source is not (|        if (false \&\& existed \&\& stored is null \&\& source is not (|' src/Nordmann.LUI/Indexes/IndexStore.cs"

# The warm-up of all reads every definition before it builds the first dictionary (issue #351, review of pull request
# 482): it takes the way of the warm-up of a list of names, reads every definition twice, and an index that cannot be
# read stops the ones before it.
expect_caught "the-warm-up-of-all-reads-every-definition-first" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~MaintenanceByNameTests.The_warm_up_of_all_builds_the_indexes_before_one_that_cannot_be_read" \
  "sed -i 's|        WarmUpEach(IndexStore.ReadIndexNames(Database), cancellationToken);|        WarmUp(IndexStore.ReadIndexNames(Database), cancellationToken);|' src/Nordmann.LUI/CatalogMaintenance.cs"

# The check of a linked index says nothing about an entry that is not in its search index (issue #480): the count is
# read and the finding is not written, so the report is healthy while no search finds the entry.
expect_caught "an-entry-without-a-search-entry-is-no-finding" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~The_check_finds_an_entry_that_is_not_in_the_search_index_and_a_refresh_repairs_it" \
  "sed -i 's|        if (unsearchable > 0)|        if (unsearchable < 0)|' src/Nordmann.LUI/Indexes/LinkedIndex.cs"
