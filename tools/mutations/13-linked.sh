# A linked index: the sync, the triggers and the outbox, the keys.
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# The merge of a linked sync ends only with a step that finds nothing left, as the one of an embedded index does (issue #428): two refreshes between any two steps are work for every step. The test
# refreshes in the hook after a step, without threads: whether threads line their commits up that way is luck, and a mutation needs none.
expect_caught "the-merge-of-a-linked-sync-ends-only-with-a-step-that-finds-nothing-left" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncMergeTests.A_sync_ends_when_two_rows_are_refreshed_after_every_step_of_its_merge" \
  "sed -i 's/|| ++_steps >= _most;/|| ++_steps >= long.MaxValue;/' src/Nordmann.LUI/Indexes/MergeSteps.cs"

# The payload row reads an integer as an Int32 (issue #104): it compiles — an int widens to a long — and a count
# beyond Int32 would be lost in the payload of a linked index.
expect_caught "a-payload-integer-read-as-int32" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~The_payload_row_reads_a_column_in_the_type_the_mapping_asks_for" \
  "sed -i 's|Reader.GetInt64(Ordinal(column))|Reader.GetInt32(Ordinal(column))|' src/Nordmann.LUI/LuiPayloadRow.cs"

# The linked builder drops the transliteration it was given (issue #105): a setting made after LinkTo would be
# lost without a word, and the index would be another than the one described.
expect_caught "a-linked-setting-dropped" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~The_settings_made_after_LinkTo_reach_the_query_and_the_definition" \
  "sed -i 's|        _options = _options with { GermanTransliteration = enabled };||' src/Nordmann.LUI/LuiLinkedIndexBuilder.cs"

# The rebuild of a linked index only ensures a dictionary (issue #105): the frequencies would stay those of the
# first build, whatever the weights of the table say now. Only RebuildTypoDictionary — the line of the sync is 26r' (#287).
expect_caught "a-linked-rebuild-that-builds-nothing" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_linked_index_rebuilds_its_typo_dictionary_from_the_table_as_it_is_now" \
  "sed -i 's|^            _typos.Rebuild(cancellationToken);|            _typos.EnsureBuilt(cancellationToken);|' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# The sync of a linked index only ensures its dictionary after the batches (issue #105, #287): a built dictionary would not
# learn the words of the table as the sync left it.
expect_caught "a-linked-sync-that-rebuilds-no-dictionary" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~The_typo_dictionary_is_rebuilt_once_after_the_batches_and_not_while_they_run" \
  "sed -i 's|^                _typos.Rebuild(cancellationToken);|                _typos.EnsureBuilt(cancellationToken);|' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# Get<T> asks no type whether it can hold null (issue #111, ADR-0052): a NULL read as a long? would throw again, as
# it did before 0.1.0.
expect_caught "a-null-read-as-null-for-every-type-refused" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_null_column_is_null_for_a_type_that_can_hold_null_and_refused_for_one_that_cannot" \
  "sed -i 's|        return default(T) is null \&\& reader.IsDBNull(ordinal)|        return false \&\& reader.IsDBNull(ordinal)|' src/Nordmann.LUI/LuiPayloadRow.cs"

# The distance of the stored definition does not reach the linked index that the typed way opens (the twin of the control the-typed-path-forgets-the-distance-of-the-index).
expect_caught "the-typed-path-forgets-the-distance-of-the-linked-index" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TypedLinkedPayloadTests.WithPayload_and_options_in_any_order" \
  "sed -i 's|^                typoDistance: entry.Definition.TypoDistance,|                typoDistance: LuiTypoDistance.None,|' src/Nordmann.LUI/Indexes/IndexRuntimes.cs"

# The first sync clears the flag before it has run (issue #272, ADR-0077; the sync of #271 in LinkedSync): a sync that is cancelled after some batches would leave the
# index reporting that it is synced — an index that is half filled, which the application believes it need not fill.
expect_caught "a-cancelled-sync-clears-the-initial-sync-flag" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncCancelTests.A_cancelled_sync_keeps_its_batches_leaves_NeedsInitialSync_true_and_releases_the_lease" \
  "sed -i 's|            _taken = true;|            _taken = true;\n            IndexStore.MarkSynced(connection, transaction, _name);|' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# A complete sync does not clear the flag (issue #272, ADR-0077): the application would sync at every start.
expect_caught "a-complete-sync-leaves-the-initial-sync-flag" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedStateTests.It_becomes_false_after_a_complete_sync" \
  "sed -i 's|        IndexStore.MarkSynced(connection, transaction, _name);||' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# The state is read without the check of the guard (issue #272, ADR-0075, ADR-0077): an index that was created again with
# another definition would answer as if nothing had happened.
expect_caught "the-initial-sync-flag-is-read-without-the-guard" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedStateTests.The_state_of_an_index_that_was_created_again_with_another_definition_is_a_mismatch" \
  "perl -0pi -e 's|        _guard\\?\\.Check\\(connection, snapshot\\);\\n        return IndexStore.ReadNeedsInitialSync|        return IndexStore.ReadNeedsInitialSync|' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# CreateTriggers drops and creates the triggers that are current (issue #272, ADR-0077): the triggers an application installed
# itself would be rewritten by a call that has nothing to do.
expect_caught "create-triggers-on-current-drops-and-recreates" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTriggerTests.CreateTriggers_does_nothing_on_Current" \
  "sed -i -e 's|            if (state == LuiTriggerState.Current)|            if (state == (LuiTriggerState)(-1))|' -e 's|            if (state == LuiTriggerState.Stale)|            if (state != LuiTriggerState.None)|' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# Create installs the triggers of a linked index (issue #272, ADR-0077): LUI would change the application's table on its own
# (ADR-0015).
expect_caught "create-installs-the-triggers-of-a-linked-index" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTriggerTests.Create_of_a_linked_index_installs_no_triggers" \
  "perl -0pi -e 's|(                WriteDefinition\\(connection, transaction, name, definition, createdAt\\);\\n)|\$1                if (source is LinkedSource linked)\\n                {\\n                    Execute(connection, transaction, linked.Statements.TriggerScript());\\n                }\\n|' src/Nordmann.LUI/Indexes/IndexStore.cs"

# The sync does not look at its lease (issue #271, ADR-0077): a sync that was stopped for longer than the lease and whose lease another sync took over would
# write its next batch beside the new owner — two syncs of one index, and the removal of the first would delete what the second wrote.
expect_caught "a-batch-does-not-check-the-lease" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncLeaseTests.A_lease_that_was_taken_over_stops_the_old_owner_and_the_old_owner_leaves_the_lease_of_the_new_one_alone" \
  "sed -i '/Renew(writer, transaction, throwWhenLost: true);/d' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# A sync takes a lease that another sync still holds (issue #271, ADR-0077): two syncs of one index at once.
expect_caught "a-sync-takes-a-lease-that-is-still-valid" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncLeaseTests.A_second_concurrent_sync_throws_sync_in_progress_naming_the_owner_and_the_expiry" \
  "sed -i 's/ AND (sync_lease_owner IS NULL OR sync_lease_expires IS NULL OR sync_lease_expires <= \$now)//' src/Nordmann.LUI/Indexes/SyncLease.cs"

# A sync releases a lease that is not its own (issue #271, ADR-0077): the old owner that was taken over would free the lease of the new one in its finally.
expect_caught "a-release-frees-a-lease-of-another-owner" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncLeaseTests.A_lease_that_was_taken_over_stops_the_old_owner_and_the_old_owner_leaves_the_lease_of_the_new_one_alone" \
  "sed -i 's/ WHERE index_name = \$name AND sync_lease_owner = \$owner;\";/ WHERE index_name = \$name;\";/' src/Nordmann.LUI/Indexes/SyncLease.cs"

# The removal of the old generation runs before the batches (issue #271, ADR-0077): a sync that is cancelled would have deleted the previous state
# before the new one is complete.
expect_caught "the-old-generation-is-removed-before-the-batches-are-done" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncCancelTests.A_cancelled_sync_deletes_no_row_of_the_previous_generation" \
  "perl -0pi -e 's|(                WriteBatches\\(writer, options, cancellationToken\\);\\n)(                RemoveWhatIsOld\\(writer, options, cancellationToken\\);\\n)|\$2\$1|' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# The removal takes the current generation with the old ones (issue #271, ADR-0077): everything the batches wrote is removed again.
expect_caught "the-removal-takes-the-current-generation-too" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncBatchTests.After_the_sync_the_index_holds_exactly_the_rows_of_the_table" \
  "sed -i 's/WHERE sync_generation > -\$gen AND sync_generation < \$gen ORDER BY/WHERE sync_generation > -\$gen AND sync_generation <= \$gen ORDER BY/' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# A batch does not set FTS5's automerge back (issue #271, ADR-0077, ADR-0016): the index would not merge on its own after the sync.
expect_caught "a-batch-leaves-the-automerge-off" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncMergeTests.The_automatic_merge_of_FTS5_is_back_on_after_every_batch_and_every_step_of_the_removal" \
  "sed -i '0,/        Execute(connection, transaction, _source.Statements.AutomergeOn);/{//d}' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# A step of the removal does not set automerge back (issue #271, ADR-0077).
expect_caught "a-removal-step-leaves-the-automerge-off" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncMergeTests.The_automatic_merge_of_FTS5_is_back_on_after_every_batch_and_every_step_of_the_removal" \
  "perl -0pi -e 's|        Execute\\(connection, transaction, _source.Statements.AutomergeOn\\);\\n        return stale.Count;|        return stale.Count;|' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# A batch is not guarded (issue #271, ADR-0075, ADR-0077): the index that another process created again between two batches would be written with the old definition's statements.
expect_caught "a-batch-of-the-sync-is-not-guarded" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncRecreatedIndexTests.An_index_created_again_with_another_definition_between_two_batches_is_a_definition_mismatch" \
  "sed -i '/            _guard?.Check(writer, transaction);/d' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# The merge ends after its first step (issue #271, ADR-0077): an index that was written in a hundred segments stays in a hundred segments, and the flag is cleared by a step that was not the last.
expect_caught "the-merge-stops-after-one-step" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncMergeTests.The_merge_is_done_when_the_sync_returns_and_the_flag_is_cleared_by_its_last_step" \
  "sed -i 's/        return Total(connection, transaction) - before <= 1;/        return Total(connection, transaction) - before <= 1_000_000_000;/' src/Nordmann.LUI/Indexes/MergeSteps.cs"

# A single refresh writes generation 0 (issue #271, ADR-0077): the row that a refresh wrote beside a sync is removed with the old generation at its end.
expect_caught "a-refresh-writes-the-wrong-generation" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncBatchTests.A_row_that_a_refresh_wrote_beside_the_sync_stays_when_the_old_generation_is_removed" \
  "sed -i 's|substr({p.Prefix}, 1, 2), {p.CurrentGeneration}, \$hash \"|substr({p.Prefix}, 1, 2), 0, \$hash \"|' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# The lease reads the system clock and not the one of the catalog (issue #271, ADR-0077): a test — and an application that fakes its time — cannot say when a lease expires.
expect_caught "the-lease-ignores-the-clock-of-the-catalog" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncLeaseTests.A_lease_is_a_row_of_lui_meta_in_utc_and_it_is_renewed_with_every_batch" \
  "sed -i 's/private long Now() => _database.TimeProvider.GetUtcNow().ToUnixTimeMilliseconds();/private long Now() => _database.TimeProvider is null ? 0 : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();/' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# The keys a batch brought in step stay in the outbox (issue #271, ADR-0077): ApplyPending would do the work of the sync again.
expect_caught "a-batch-leaves-its-keys-in-the-outbox" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTriggerTests.A_refresh_and_a_sync_take_their_rows_out_of_the_outbox" \
  "sed -i 's/, _source.Statements.BatchForgetPending//' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# The statement that takes the keys of a batch out of the outbox goes through the index on the generation again
# (issue #321): with text keys that index holds no key, so every batch reads every entry the sync reached so far.
expect_caught "the-outbox-step-of-text-keys-reads-every-entry-of-the-generation" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.The_statement_that_takes_the_keys_of_a_batch_out_of_the_outbox_reads_only_the_entries_of_its_range" \
  "sed -i 's/AND EXISTS (SELECT 1 FROM {p.Entries} s WHERE s.key = {p.Pending}.key AND +s.sync_generation = \$gen);\"/AND key IN (SELECT key FROM {p.Entries} WHERE {LinkedParts.OfTheBatch(\"key\")} AND sync_generation = \$gen);\"/' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# The statements with which a batch of text keys drops what very many refreshes wrote beside the sync go through the index on
# the generation (issue #430): every batch reads every entry written beside the sync.
expect_caught "the-drop-of-a-batch-of-text-keys-by-the-key-goes-through-the-generation" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.The_statements_that_drop_what_a_refresh_wrote_beside_the_sync_read_only_the_entries_of_the_range_of_their_batch" \
  "sed -i 's/AND +s.sync_generation = -\$gen \"/AND s.sync_generation = -\$gen \"/; s/AND +sync_generation = -\$gen \"/AND sync_generation = -\$gen \"/' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# A batch of text keys never takes the statements that read its range by the key (issue #430).
expect_caught "a-batch-of-text-keys-always-drops-by-the-generation" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyBesideSyncTests.A_batch_drops_what_a_refresh_wrote_beside_the_sync_with_the_statements_that_read_fewer_entries" \
  "sed -i 's/        : writtenBeside < size ? \[BatchDropUnreachedFts,/        : writtenBeside < long.MaxValue ? [BatchDropUnreachedFts,/' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# A batch of text keys takes the statements that read its range by the key beside a single refresh (issue #430): some ten
# thousand entries are read for one.
expect_caught "a-batch-of-text-keys-always-drops-by-the-key" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyBesideSyncTests.A_batch_drops_what_a_refresh_wrote_beside_the_sync_with_the_statements_that_read_fewer_entries" \
  "sed -i 's/        : writtenBeside < size ? \[BatchDropUnreachedFts,/        : writtenBeside < 0 ? [BatchDropUnreachedFts,/' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# A batch of text keys runs its two statements although no entry was written beside the sync (issue #430).
expect_caught "a-batch-of-text-keys-drops-although-nothing-was-written-beside-the-sync" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyBesideSyncTests.A_batch_drops_what_a_refresh_wrote_beside_the_sync_with_the_statements_that_read_fewer_entries" \
  "sed -i 's/        : writtenBeside == 0 ? \[\]/        : writtenBeside < 0 ? []/' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# Beside very many refreshes a batch of text keys drops nothing (issue #430): the entry of a row that is gone stays.
expect_caught "a-batch-of-text-keys-drops-nothing-beside-many-refreshes" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyBesideSyncTests.A_batch_drops_what_a_refresh_wrote_beside_the_sync_with_the_statements_that_read_fewer_entries" \
  "sed -i 's/        : \[BatchDropUnreachedFtsByKey!, BatchDropUnreachedEntriesByKey!\];/        : [];/' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# The count of the entries written beside the sync counts every entry (issue #430): a batch takes the statements by the key
# although nothing was refreshed.
expect_caught "the-count-of-the-entries-written-beside-the-sync-counts-every-entry" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyBesideSyncTests.A_batch_drops_what_a_refresh_wrote_beside_the_sync_with_the_statements_that_read_fewer_entries" \
  "sed -i 's/(SELECT 1 FROM {p.Entries} WHERE sync_generation = -\$gen LIMIT \$size);/(SELECT 1 FROM {p.Entries} WHERE sync_generation <> -\$gen LIMIT \$size);/' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# The generation column has no index (issue #271, ADR-0077): every step of the removal would read the whole table of the index.
expect_caught "the-generation-column-has-no-index" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncBatchTests.The_table_of_LUI_has_a_generation_column_that_cannot_be_null_and_an_index_on_it" \
  "sed -i '/CREATE INDEX {p.Entries}_sync_generation ON {p.Entries}(sync_generation);/d' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# The linked sync clears the table before it fills it (issue #271, ADR-0077): a search during the sync would see an empty index.
expect_caught "the-linked-sync-clears-the-index-first" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncBatchTests.A_search_during_the_sync_never_sees_an_empty_index" \
  "perl -0pi -e 's|            _taken = true;\\n|            _taken = true;\\n            Execute(connection, transaction, \\x22DELETE FROM lui_\\x22 + _name + \\x22; INSERT INTO lui_\\x22 + _name + \\x22_fts(lui_\\x22 + _name + \\x22_fts) VALUES (\\x27delete-all\\x27);\\x22);\\n|' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# A batch does not remove the entry that a refresh wrote for a row that is gone before its batch (issue #271, review of pull request 291, B1): the row stays in the
# index, and the removal at the end leaves it too.
expect_caught "a-batch-keeps-the-entry-of-a-row-that-is-gone" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncBatchTests.A_row_that_a_refresh_wrote_beside_the_sync_and_that_is_deleted_before_its_batch_is_gone_after_the_sync" \
  "sed -i 's/(string\\[\\])\\[.. drop, _source.Statements.BatchChanged,/(string[])[_source.Statements.BatchChanged,/' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# The removal takes the entries that a refresh wrote beside the sync (issue #271, ADR-0077): a row refreshed in a range that is done would go with the old generation.
expect_caught "the-removal-takes-the-entries-a-refresh-wrote" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncBatchTests.A_row_that_a_refresh_wrote_beside_the_sync_stays_when_the_old_generation_is_removed" \
  "sed -i 's/WHERE sync_generation > -\$gen AND sync_generation < \$gen ORDER BY/WHERE sync_generation < \$gen ORDER BY/' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# The sync does not give the write-ahead log back before a transaction (issue #271, review of pull request 291, B2): with another writer committing between the batches the log
# is not started over and grows to the size of the whole index.
expect_caught "the-sync-does-not-give-the-log-back" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncLogAndLockTests.The_write_ahead_log_is_not_the_whole_index_when_another_writer_commits_between_the_batches" \
  "sed -i '/^            ResetTheLog(writer);/d' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# The sync leaves the busy timeout of its connection at 0 after its checkpoint (issue #271, ADR-0077 decision 13, review of pull request 291, round 2): the connection goes back to the pool
# configured, and every later write of LUI on it fails at once under contention for the life of the pool.
expect_caught "the-sync-leaves-the-busy-timeout-at-zero" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncLogAndLockTests.The_connection_of_a_sync_goes_back_to_the_pool_with_the_busy_timeout_of_the_catalog" \
  "sed -i 's/PRAGMA busy_timeout = {_database.BusyTimeoutMilliseconds};/PRAGMA busy_timeout = {_database.BusyTimeoutMilliseconds * 0};/' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# The same mutation, seen from a write: a write of LUI after the sync fails after the retry of the provider instead of waiting for a lock that is held for a while.
expect_caught "a-write-after-the-sync-does-not-wait-for-the-lock" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncLogAndLockTests.A_write_of_LUI_after_a_sync_waits_for_a_lock_that_is_held_for_a_while_and_does_not_fail_at_once" \
  "sed -i 's/PRAGMA busy_timeout = {_database.BusyTimeoutMilliseconds};/PRAGMA busy_timeout = {_database.BusyTimeoutMilliseconds * 0};/' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# The checkpoint of the sync waits for a reader that holds a snapshot of the log (issue #271, ADR-0077 decision 13, review of pull request 291, round 3): it takes SQLite's writer lock and
# waits the busy timeout in every transaction of the sync, and the writers of the application are locked out.
expect_caught "the-checkpoint-waits-for-a-reader" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncLogAndLockTests.The_checkpoint_of_the_sync_does_not_wait_for_a_reader_that_holds_a_snapshot_of_the_log" \
  "sed -i '/Execute(writer, null, \"PRAGMA busy_timeout = 0;\");/d' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# The sync starts the log over and sets no limit for it (issue #342): the file keeps the size of the largest transaction of the sync for good.
expect_caught "the-sync-sets-no-limit-for-the-log" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncLogAndLockTests.A_sync_leaves_no_more_of_the_write_ahead_log_than_its_limit_however_large_its_largest_transaction_was" \
  "sed -i '/^            SetTheLimitOfTheLog(writer, LogLimitBytes);/d' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# The sync leaves its limit of the log on the connection (issue #342): the connection goes back to the pool configured, and every later write of LUI on it
# cuts the log of the application.
expect_caught "the-sync-leaves-its-limit-of-the-log-on-the-connection" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncLogAndLockTests.The_connection_of_a_sync_goes_back_to_the_pool_with_the_limit_of_the_log_it_had" \
  "sed -i '/^                GiveTheLimitOfTheLogBack(writer, limitOfTheLog);/d' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# LongestLock counts the time the sync waited for the lock of the application (issue #271, review of pull request 291, round 3, B2): it is no time that the sync held it.
expect_caught "longest-lock-counts-the-wait-for-the-lock" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncLogAndLockTests.LongestLock_does_not_count_the_time_the_sync_waited_for_the_lock_of_the_application" \
  "sed -i 's/var held = Stopwatch.StartNew();/var held = checkpoint;/' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# The text keys of a linked index (issue #267, ADR-0080).
# A refresh removes the entry and writes it again: the row would take a new document id with every refresh, and the ids of an index are finite.
expect_caught "a-refresh-of-a-text-key-takes-a-new-document-id" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.A_refresh_follows_an_insert_an_update_and_a_delete_and_keeps_the_document_id" \
  "sed -i 's/WHERE key = \$id AND NOT EXISTS (SELECT 1 FROM {p.Content} h WHERE {p.Key} = \$id AND {p.Indexable}); \"/WHERE key = \$id; \"/' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# A trigger notes a row that has no key: nothing takes the note out of the outbox again.
expect_caught "a-trigger-notes-a-row-without-a-key" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.The_triggers_note_the_text_keys_and_the_outbox_brings_them_in" \
  "sed -i \"s/SELECT {id} WHERE typeof({id}) = 'text' AND {id} COLLATE BINARY <> '';/SELECT {id};/\" src/Nordmann.LUI/Schema/LinkedStatements.cs"

# The last batch of a sync ends at a text instead of after every text: the keys behind it would never be indexed.
expect_caught "the-last-batch-of-text-keys-ends-at-a-text" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.A_sync_in_small_batches_reaches_every_key_whatever_it_looks_like" \
  "sed -i 's/EndOfTheKeys => AfterEveryText;/EndOfTheKeys => \"zzzz\";/' src/Nordmann.LUI/Schema/LinkedTextSource.cs"

# A key column with another collation is linked: the table and the mapping of the index would not agree on what one key is.
expect_caught "a-text-key-with-another-collation-is-linked" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.A_table_whose_key_is_no_binary_text_primary_key_is_refused" \
  "sed -i 's/if (!string.Equals(collation, \"BINARY\", StringComparison.OrdinalIgnoreCase))/if (collation is null)/' src/Nordmann.LUI/Indexes/LinkedTable.cs"

# The rows whose key is a blob are not counted: the report of a sync would hide rows that were left out.
expect_caught "a-row-with-a-blob-as-key-is-not-counted" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.A_row_without_a_key_is_left_out_and_counted" \
  "sed -i \"s/{p.Key} >= x'' AND {p.HasText});\\\"/{p.Key} >= x'' AND 0);\\\"/\" src/Nordmann.LUI/Schema/LinkedStatements.cs"

# The text source compares the key with the collation of the column (review of pull request 309): a column that says NOCASE under a binary primary
# key would lose rows in the batches of a sync and join two rows to one entry.
expect_caught "a-text-key-is-compared-with-the-collation-of-its-column" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.A_key_column_with_another_collation_than_its_primary_key_is_compared_binary" \
  "sed -i 's/        Key = textKeys ? \$\"{key} COLLATE BINARY\" : key;/        Key = key;/' src/Nordmann.LUI/Schema/LinkedParts.cs"

# ApplyPending forgets the text keys one by one (review of pull request 309, round 2): the note of a key that the reader changed stays, and an outbox
# with a batch of them is applied for ever.
expect_caught "a-key-of-no-text-stays-in-the-outbox" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.A_key_of_bytes_that_are_no_text_leaves_the_outbox" \
  "sed -i 's/if (_source.Statements.ForgetPendingBatch is { } forgetTheBatch)/if (_source.Statements.ForgetPendingBatch is { Length: 0 } forgetTheBatch)/' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# A trigger compares the key with the collation of its column (review of pull request 309, round 2): a key that RTRIM takes for empty leaves no note.
expect_caught "a-trigger-compares-the-key-with-the-collation-of-its-column" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.The_triggers_note_a_key_that_the_collation_of_its_column_takes_for_empty" \
  "sed -i \"s/AND {id} COLLATE BINARY <> '';/AND {id} <> '';/\" src/Nordmann.LUI/Schema/LinkedStatements.cs"

# The batch that leaves the outbox is the whole outbox (review of pull request 309, round 3): the notes behind the first thousand are gone and their rows
# are never brought in.
expect_caught "a-batch-of-text-keys-empties-the-whole-outbox" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.An_outbox_of_more_keys_than_a_batch_is_applied_whole" \
  "sed -i 's/WHERE key IN (SELECT key FROM {p.Pending} ORDER BY key LIMIT \$n);/WHERE key IN (SELECT key FROM {p.Pending} WHERE \$n > 0);/' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# A batch of text keys leaves the entries a refresh wrote ahead of it (issue #267, step 3): a row that is gone before its batch stays in the index.
expect_caught "a-batch-of-text-keys-keeps-what-a-refresh-wrote-ahead-of-it" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyBesideSyncTests.A_row_that_a_refresh_wrote_in_a_range_still_to_come_and_that_is_gone_before_its_batch_is_gone_after_the_sync" \
  "sed -i 's/WHERE {p.Key} = {p.Entries}.key AND {p.Indexable});/WHERE {p.Key} = {p.Entries}.key AND {p.Indexable}) AND 0;/; s/WHERE {p.Key} = {p.Entries}.{p.EntryKey} AND {p.Indexable});/WHERE {p.Key} = {p.Entries}.{p.EntryKey} AND {p.Indexable}) AND 0;/' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# A batch of text keys forgets every note of its range (issue #267, step 3): the note of a row the batch did not write — deleted beside the sync — is lost.
expect_caught "a-batch-of-text-keys-forgets-every-note-of-its-range" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyBesideSyncTests.A_row_that_ApplyPending_wrote_in_a_range_still_to_come_and_that_is_deleted_before_its_batch_keeps_the_note_of_its_delete" \
  "sed -i 's/AND EXISTS (SELECT 1 FROM {p.Entries} s WHERE s.key = {p.Pending}.key AND +s.sync_generation = \$gen)/AND 1/' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# Create reads the table before the stored definition (review of pull request 309): another key type under the same name is a complaint about the table.
expect_caught "create-checks-the-table-before-the-stored-definition" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.Create_with_another_key_type_under_the_same_name_is_a_mismatch_naming_the_key_type" \
  "perl -0pi -e 's|(            onIndex\\(name\\);\\n)|\$1            Verify(verify, connection, transaction, name);\\n|' src/Nordmann.LUI/Indexes/IndexStore.cs"

# The performance of a linked index (issue #298).
# The merge of a sync stops at FTS5's own measure of "nothing left" (fewer than usermerge segments on every level): several segments are left, and every query
# of the index looks up each of them — the query that finds nothing was 23 % slower than on 0.3.0, which ended a sync with one optimize. The
# test of FTS5 and the test of the two levels at the level of the sync each catch it on its own.
expect_caught "the-merge-of-a-sync-leaves-several-segments" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedMergeStepTests.One_negative_step_and_positive_steps_after_it_go_on_where_FTS5s_own_measure_stops_down_to_one_segment|FullyQualifiedName~LinkedSyncMergeTests.A_sync_that_writes_one_segment_beside_a_merged_index_merges_the_two_levels_into_one" \
  "sed -i \"s/VALUES ('merge', -\\\$pages);/VALUES ('merge', \\\$pages);/\" src/Nordmann.LUI/Schema/SourceStatements.cs"

# Every step of the merge is negative (issue #298, reviews of #315): a segment that a refresh commits between two steps starts the merge over, and
# an application that writes more often than the merge needs steps keeps the sync from ever ending.
expect_caught "every-step-of-the-merge-is-negative" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncMergeTests.A_refresh_between_the_steps_of_the_merge_does_not_keep_the_sync_from_ending" \
  "sed -i '/^        _first = false;\$/d' src/Nordmann.LUI/Indexes/MergeSteps.cs"

# The merge keeps FTS5's usermerge of 4 (issue #298, fourth review of #315): a level of two or three segments that refreshes commit beside the merge
# in progress is taken first, found too small, and a step says nothing is left with the merge unfinished — the sync ends with five segments.
expect_caught "the-merge-keeps-a-usermerge-of-four" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncMergeTests.A_merge_that_a_refresh_leaves_fewer_segments_beside_than_it_merges_is_gone_on_with_to_its_end" \
  "sed -i '/^            Execute(connection, transaction, statements.UserMerge);\$/d' src/Nordmann.LUI/Indexes/MergeSteps.cs"

# The two kinds of key share these statements (issue #348), so a control mutates the one line for both. Each of the pairs below
# runs the row of its kind of key alone: the test of the other kind cannot stand in for it.
# A sync takes a row whose text changed for an unchanged one (issue #298, ADR-0081): the prefix keys and the weight stay, only the fingerprint of the
# text tells the change — without it the search entry of the old text stays, whole-number keys and text keys alike.
expect_caught "a-sync-takes-a-changed-text-for-an-unchanged-one" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_text_that_changed_behind_its_first_two_letters_is_written_again&DisplayName~textKeys: False" \
  "sed -i 's| OR s.text_hash IS NOT {p.TextHash});\";|);\";|' src/Nordmann.LUI/Schema/LinkedStatements.cs"

expect_caught "a-sync-of-text-keys-takes-a-changed-text-for-an-unchanged-one" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_text_that_changed_behind_its_first_two_letters_is_written_again&DisplayName~textKeys: True" \
  "sed -i 's| OR s.text_hash IS NOT {p.TextHash});\";|);\";|' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# A sync takes a row whose weight alone changed for an unchanged one (issue #298, ADR-0081): the packed rowid of its search entry keeps the old weight,
# and the ranking with it.
expect_caught "a-sync-takes-a-new-weight-for-an-unchanged-row" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_row_whose_weight_alone_changed_is_written_again&DisplayName~textKeys: False" \
  "sed -i 's| OR {p.RankChanged} OR | OR |' src/Nordmann.LUI/Schema/LinkedStatements.cs"

expect_caught "a-sync-of-text-keys-takes-a-new-weight-for-an-unchanged-row" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_row_whose_weight_alone_changed_is_written_again&DisplayName~textKeys: True" \
  "sed -i 's| OR {p.RankChanged} OR | OR |' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# A sync writes every row again (issue #298, ADR-0081): the second sync of an unchanged table of a million rows took 31 s instead of 5.5 s — a delete and
# an insert in the search index for every row.
expect_caught "a-sync-writes-every-row-again" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_sync_of_a_table_that_did_not_change_leaves_the_search_index_as_it_was&DisplayName~textKeys: False" \
  "sed -i 's|AND (s.{p.EntryKey} IS NULL OR |AND (1 OR |' src/Nordmann.LUI/Schema/LinkedStatements.cs"

expect_caught "a-sync-of-text-keys-writes-every-row-again" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_sync_of_a_table_that_did_not_change_leaves_the_search_index_as_it_was&DisplayName~textKeys: True" \
  "sed -i 's|AND (s.{p.EntryKey} IS NULL OR |AND (1 OR |' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# A batch does not mark the entries of its unchanged rows (issue #298, ADR-0081): they keep an old generation, and the removal at the end of the sync
# takes them out of the index.
expect_caught "a-batch-does-not-keep-its-unchanged-rows" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_sync_of_a_table_that_did_not_change_leaves_the_search_index_as_it_was" \
  "sed -i 's|_source.Statements.BatchKeep, ||' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# A refresh takes the fingerprint of the text as .NET reads it (issue #298, ADR-0081): a text whose bytes are no valid UTF-8 comes back changed, its
# fingerprint is not the one the sync takes from the bytes, and the next sync writes the row again.
expect_caught "a-refresh-takes-the-fingerprint-of-the-text-as-dotnet-reads-it" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.A_refresh_writes_the_fingerprint_that_the_next_sync_takes" \
  "sed -i 's|hash = TextHash.Compute(bytes)!;|hash = TextHash.Compute(System.Text.Encoding.UTF8.GetBytes(_encoding.GetString(bytes)))!;|' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# The statements of the changed rows start from the whole table (issue #298, ADR-0081): without the fixed order of CROSS JOIN, SQLite walked every
# entry of the index and looked each one up among the changed rows — 2.4 s per sync of a million rows for each of two statements, with no row changed.
expect_caught "the-statements-of-the-changed-rows-start-from-the-whole-table" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.The_statements_of_the_changed_rows_start_from_the_changed_rows_and_not_from_the_whole_table&DisplayName~textKeys: False" \
  "sed -i 's|c CROSS JOIN|c JOIN|g' src/Nordmann.LUI/Schema/LinkedStatements.cs"

expect_caught "the-statements-of-the-changed-keys-start-from-the-whole-table" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedUnchangedRowsTests.The_statements_of_the_changed_rows_start_from_the_changed_rows_and_not_from_the_whole_table&DisplayName~textKeys: True" \
  "sed -i 's|c CROSS JOIN|c JOIN|g' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# The unique index on fts_rowid comes back in a linked index with whole-number keys (issue #331, ADR-0082).
expect_caught "a-linked-index-keeps-a-unique-constraint-on-the-packed-rowid" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedDefinitionTests" \
  "sed -i 's|fts_rowid       INTEGER NOT NULL,|fts_rowid       INTEGER NOT NULL UNIQUE,|' src/Nordmann.LUI/Schema/LinkedStatements.cs"

# A sync rebuilds a built typo dictionary after every run again (issue #335, ADR-0083): 5.4 s that change nothing after an unchanged sync.
expect_caught "a-sync-that-changed-nothing-rebuilds-the-typo-dictionary" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~Linked.LinkedSync&FullyQualifiedName!~Linked.LinkedSyncTests" \
  "sed -i 's#(result.Written > 0 || result.Removed > 0 || _typos.Behind)#(true || _typos.Behind)#' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# The rows a sync removed do not count for the rebuild: their words stay in the dictionary.
expect_caught "a-sync-that-removed-a-row-leaves-its-words-in-the-typo-dictionary" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~Linked.LinkedSync&FullyQualifiedName!~Linked.LinkedSyncTests" \
  "sed -i 's# || result.Removed > 0##' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# A sync that ended half way is forgotten: the next one writes nothing and leaves the words of the first out of the dictionary.
expect_caught "a-sync-after-one-that-ended-half-way-leaves-the-typo-dictionary-behind" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~Linked.LinkedSync&FullyQualifiedName!~Linked.LinkedSyncTests" \
  "sed -i 's# || _typos.Behind)# || (_typos.Behind \&\& false))#' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# The batches count no written row: the report says 0 and no changed text reaches the dictionary.
expect_caught "a-sync-reports-no-written-row" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~Linked.LinkedSync&FullyQualifiedName!~Linked.LinkedSyncTests" \
  "sed -i 's#written = Count(connection, transaction, _source.Statements.BatchChangedCount);#written = 0;#' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# The entries a batch dropped are not counted: the report says 0 for a refresh beside the sync whose row is gone.
expect_caught "a-sync-does-not-count-the-entries-a-batch-dropped" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~Linked.LinkedSync&FullyQualifiedName!~Linked.LinkedSyncTests" \
  "sed -i 's#            _removed += batch.Dropped;#            _removed += 0;#' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# The mark of a half sync is never cleared: every later sync rebuilds the dictionary, changed or not.
expect_caught "a-sync-never-clears-the-mark-of-a-sync-that-ended-half-way" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~Linked.LinkedSync&FullyQualifiedName!~Linked.LinkedSyncTests" \
  "sed -i 's#            _typos.Behind = false;#            _typos.Behind = _typos.Behind;#' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# A sync that ends while the dictionary is being built forgets that the build may have missed its rows.
expect_caught "a-sync-during-the-build-of-the-typo-dictionary-is-forgotten" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~Linked.LinkedSync&FullyQualifiedName!~Linked.LinkedSyncTests" \
  "sed -i 's#_typos.State == LuiTypoDictionaryState.Building#false#' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# A refresh takes the fingerprint of other bytes than a sync does: the next sync writes the row again.
expect_caught "a-refresh-takes-another-fingerprint-than-a-sync" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~Linked.LinkedSync&FullyQualifiedName!~Linked.LinkedSyncTests" \
  "sed -i 's#hash = TextHash.Compute(bytes)!;#hash = TextHash.Compute(Encoding.Unicode.GetBytes(Encoding.UTF8.GetString(bytes)))!;#' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# A refresh decodes the bytes of the text as another encoding: the dictionary learns garbled words.
expect_caught "a-refresh-decodes-the-text-wrongly-for-the-dictionary" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~Linked.LinkedSync&FullyQualifiedName!~Linked.LinkedSyncTests" \
  "sed -i 's#learned.Add((_encoding.GetString(bytes)#learned.Add((Encoding.Latin1.GetString(bytes)#' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# A refresh decodes the bytes of the text as UTF-8 whatever the file stores (a UTF-16 file of the application): the dictionary learns garbage.
expect_caught "a-refresh-decodes-a-utf-16-file-as-utf-8" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~Linked.LinkedSync&FullyQualifiedName!~Linked.LinkedSyncTests" \
  "sed -i 's#\"UTF-16LE\" => Encoding.Unicode,#\"UTF-16LE\" => Encoding.UTF8,#; s#\"UTF-16BE\" => Encoding.BigEndianUnicode,#\"UTF-16BE\" => Encoding.UTF8,#' src/Nordmann.LUI/Indexes/LinkedIndex.cs"
