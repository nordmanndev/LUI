# Readers beside a writer, the lock of the writers, the busy timeout.
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# The concurrency of the round of issue #67: the write-ahead log is switched off. Without it a reader beside a
# writer waits for the lock and gives up with an error — the promise of ADR-0015, ADR-0046 (many readers beside one writer)
# is gone, and the test with the second catalog has to notice.
expect_caught "a-database-without-the-write-ahead-log" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~Two_catalogs_on_one_file_see_a_consistent_picture" \
  "sed -i 's|PRAGMA journal_mode = WAL;|PRAGMA journal_mode = DELETE;|' src/Nordmann.LUI/Storage/Database.cs"

# The dispose waits for the running operations, but nobody wakes it (issue #67): the catalog waits for a warm-up
# that is still running — and the warm-up and the dispose never come back. The test has to end the wait.
expect_caught "a-dispose-that-never-wakes-the-waiter" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_dispose_during_a_warm_up_ends_and_does_not_hang" \
  "sed -i '/Monitor.PulseAll(_lifetime);/d' src/Nordmann.LUI/Storage/Database.cs"

# The check of a guard begins an operation of its own again (#268): a dispose that waits for the operation makes the check at the end of a
# warm-up fail with ObjectDisposedException. The test of the dispose during a warm-up has to notice.
expect_caught "a-guard-check-that-begins-its-own-operation" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_dispose_during_a_warm_up_ends_and_does_not_hang" \
  "sed -i 's|^        using var connection = _stored.Database.OpenReadConnection();|        using var scope = _stored.Database.Begin();\n        using var connection = _stored.Database.OpenReadConnection();|' src/Nordmann.LUI/Indexes/IndexGuard.cs"

# The provider retries a busy command for thirty seconds again (issue #70, ADR-0046): without the timeout of
# the commands, a write waits 31 s whatever BusyTimeout says. The test of the wait has to notice.
expect_caught "the-provider-retries-for-thirty-seconds" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_write_that_waits_for_a_lock_waits_the_busy_timeout_of_the_catalog" \
  "sed -i '/connection.DefaultTimeout = ProviderRetrySeconds;/d' src/Nordmann.LUI/Storage/Database.cs"

# The write lock of a process has no limit again, or its wait ends with another result code than a busy file's
# (issue #340, ADR-0092): a single write waits as long as a batch of its process runs. And a sync that gave up
# and could not give its lease back keeps the next sync out until the lease expires. The lock is handed on in the order
# the writes asked: otherwise a write gives up behind writes that each took a moment.
expect_caught "the-write-lock-of-a-process-waits-without-a-limit" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~WriterLockTests.A_single_write_gives_up_while_a_batch_of_its_process_holds_the_lock" \
  "sed -i 's/_writerGate.TryEnter(_options.Pragmas.BusyTimeout)/_writerGate.TryEnter(Timeout.InfiniteTimeSpan)/' src/Nordmann.LUI/Storage/Database.cs"
expect_caught "a-write-that-gives-up-is-not-a-busy-file" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~WriterLockTests.A_single_write_gives_up_while_a_batch_of_its_process_holds_the_lock" \
  "sed -i 's/internal const int SqliteBusy = 5;/internal const int SqliteBusy = 6;/' src/Nordmann.LUI/Storage/Database.cs"
expect_caught "the-write-lock-goes-to-the-thread-that-asked-last" "${UNIT_PROJECT}" \
  "FullyQualifiedName~WriterGateTests.The_lock_goes_to_the_threads_in_the_order_they_asked" \
  "sed -i 's/place = _waiting.AddLast(waiter);/place = _waiting.AddFirst(waiter);/' src/Nordmann.LUI/Storage/WriterGate.cs"
expect_caught "a-thread-that-left-the-queue-with-an-exception-is-handed-the-lock" "${UNIT_PROJECT}" \
  "FullyQualifiedName~WriterGateTests.A_thread_that_is_interrupted_while_it_waits_leaves_the_queue" \
  "sed -i '/^                if (LeaveTheQueue(waiter, place))\$/,/^                }\$/d' src/Nordmann.LUI/Storage/WriterGate.cs"
expect_caught "a-sync-that-gave-up-keeps-the-next-one-out-with-its-lease" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~WriterLockTests.A_sync_that_gives_up_half_way_does_not_keep_the_next_one_out" \
  "sed -i '/            _database.AbandonLease(_name, _owner);/d' src/Nordmann.LUI/Indexes/LinkedSync.cs"
expect_caught "initialize-takes-a-lease-that-was-left-for-a-sync-that-runs" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~WriterLockTests.A_first_sync_that_gives_up_half_way_is_run_by_the_next_initialize" \
  "sed -i 's/&& !_database.AbandonedLeases(Name).Contains(/\&\& !Array.Empty<string>().Contains(/' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# A handle that never looks at the SQLite schema counter (issue #265, ADR-0075): the index that another process dropped
# and created again with another definition is read and written through the stale definition. The test with the two
# catalogs has to see the old handle go on.
expect_caught "a-handle-that-never-looks-at-the-schema-counter" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TwoCatalogsTests.After_a_drop_and_a_recreate_by_one_catalog_the_old_handle_of_the_other_throws" \
  "sed -i 's#        if (counter == Volatile.Read(ref _validatedAt)#        if (true || counter == Volatile.Read(ref _validatedAt)#' src/Nordmann.LUI/Indexes/IndexGuard.cs"

# A query that does not ask the guard (issue #265, ADR-0075): the search of a handle reads through the definition it was
# built from, whatever the file says now.
expect_caught "a-query-that-does-not-ask-the-guard" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TwoCatalogsTests.After_a_drop_and_a_recreate_by_one_catalog_the_old_handle_of_the_other_throws" \
  "sed -i 's|        _guard?.Check(connection, snapshot);|        _ = _guard;|' src/Nordmann.LUI/Querying/QueryRunner.cs"

# A write whose transaction does not hold the write lock (issue #265, review of pull request 286): the check of the schema
# counter and the statement are two steps again, and another process can drop the index and create it again in between —
# the write lands in the new index, or fails with a bare SQLite error. The test that swaps the index between the two has
# to see it.
expect_caught "a-write-that-does-not-hold-the-lock-between-check-and-statement" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~RecreatedIndexTests.Upsert_never_lands_in_an_index_that_was_created_again_between_the_check_and_the_write" \
  "sed -i 's|^            var transaction = connection.BeginTransaction(deferred: false);|            var transaction = connection.BeginTransaction(deferred: true);|' src/Nordmann.LUI/Indexes/EmbeddedIndex.cs"

# A count that checks outside its snapshot (issue #265, review of pull request 286): the check and the read are two
# snapshots, and the count can be the one of the index that was created again.
expect_caught "a-count-that-checks-outside-its-snapshot" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~RecreatedIndexTests.Count_answers_for_the_index_it_checked_or_throws_and_never_reads_the_new_one" \
  "sed -i 's|        _guard?.Check(connection, snapshot);|        _guard?.Check(connection);|' src/Nordmann.LUI/Indexes/EmbeddedIndex.cs"

# A decision that is made on a snapshot another thread has replaced (issue #265, review of pull request 286): the open
# call throws a mismatch from the stale entry — and the message advises a drop. The test in which another thread
# reloads first has to see the false exception.
expect_caught "an-open-call-that-throws-from-a-replaced-snapshot" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OpenCallTests.A_mismatch_that_was_judged_on_a_snapshot_another_thread_has_replaced_is_decided_again" \
  "sed -i 's#        return ReloadIfChanged() || Current.Counter != judged.Counter;#        return ReloadIfChanged();#' src/Nordmann.LUI/Indexes/StoredIndexes.cs"

# A dictionary that is not looked at after it was built (issue #265, review of pull request 286): the texts of an index that
# was created again under the handle are the dictionary of the old one.
expect_caught "a-dictionary-that-is-not-checked-after-its-build" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~RecreatedIndexTests.The_typo_dictionary_of_a_handle_does_not_take_in_the_texts_of_an_index_that_was_created_again_under_it" \
  "sed -i 's|            CheckAfterTheWork();|            _ = _guard;|' src/Nordmann.LUI/Indexes/EmbeddedIndex.cs"

# A call that builds its handle on a snapshot that DropIndex has replaced (issue #265, ADR-0075, review of pull request 286):
# the handle escapes the drop and works on the index that is created again.
expect_caught "a-handle-built-on-a-snapshot-that-a-drop-replaced" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OpenCallTests.A_handle_that_was_judged_before_a_drop_and_made_after_it_is_not_returned_on_the_old_snapshot" \
  "sed -i 's|                if (StoredIndexes.Current.Counter != snapshot.Counter)|                if (snapshot is null)|' src/Nordmann.LUI/IndexDirectory.cs"

# A drop that moves no schema counter when the tables of the index were gone already (issue #287, ADR-0075): an open call of
# the same catalog builds a handle on the old snapshot, a reload that read the file before the drop brings the index back, and
# another catalog never sees the drop — each handle answers on the index that is created again.
expect_caught "a-drop-that-moves-no-counter-when-the-tables-are-gone" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OpenCallTests&FullyQualifiedName~a_drop_whose_tables_were_gone" \
  "sed -i 's|^        if (existed)\$|        if (existed \\&\\& name is null)|' src/Nordmann.LUI/Indexes/IndexStore.cs"

# A DropIndex that does not hold the lock of the handles (issue #265, ADR-0075, review of pull request 286): a call that has
# judged the stored definition comes to the lock while the handles are marked, and builds an unmarked handle that works on
# the index that is created again.
expect_caught "a-drop-without-the-lock-of-the-handles" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OpenCallTests.A_call_that_waits_for_the_lock_while_DropIndex_marks_and_reads_the_definitions_does_not_escape_it" \
  "perl -0pi -e 's|lock \(_handleGate\)\n        \{\n            // the words of the dropped|if (name is not null)\n        {\n            // the words of the dropped|' src/Nordmann.LUI/IndexDirectory.cs"

# A DropIndex that reads the definitions again after it let go of the lock (issue #265, ADR-0075, review of pull request 286):
# a call that waits for the lock sees the old snapshot and builds on it.
expect_caught "a-drop-that-reads-the-definitions-after-the-lock" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OpenCallTests.A_call_that_waits_for_the_lock_while_DropIndex_marks_and_reads_the_definitions_does_not_escape_it" \
  "perl -0pi -e 's|            _ = StoredIndexes.Reload\(\);\n        \}\n\n        return existed;|        }\n\n        _ = StoredIndexes.Reload();\n        return existed;|' src/Nordmann.LUI/IndexDirectory.cs"

# An entry that cannot be read is thrown without a look at the file (issue #265, review of pull request 286): the host that
# opened a file with an index of an older fold keeps throwing the mismatch after a migrator dropped and created the index.
expect_caught "an-unreadable-row-thrown-without-a-look-at-the-file" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OpenCallTests.A_stale_snapshot_whose_row_is_of_another_fold_is_looked_at_against_the_file_and_does_not_fail_for_ever" \
  "sed -i 's|            if (!StoredIndexes.Refresh(snapshot))|            if (unreadable is not null \|\| !StoredIndexes.Refresh(snapshot))|' src/Nordmann.LUI/IndexDirectory.cs"

# The first sync does not look at the flag in the transaction that takes the lease (issue #266, ADR-0077): two catalogs that both read 'due' run the sync one after the other.
expect_caught "the-first-sync-does-not-look-at-the-flag-under-the-lease" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TwoCatalogsInitializeTests.A_sync_that_the_other_catalog_completed_after_the_state_was_read_is_not_run_again" \
  "sed -i 's|if (onlyWhenNeeded \&\& !(IndexStore.ReadNeedsInitialSync(|if (false \&\& !(IndexStore.ReadNeedsInitialSync(|' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# The one place of the typed handles does not know a dropped index any more (#350): an operation on a handle whose index
# another catalog dropped shows the application the bare error instead of a LuiIndexNotFoundException.
expect_caught "a-handle-does-not-know-that-its-index-was-dropped" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~TwoCatalogsTests.A_write_with_a_transaction_of_the_application_on_an_index_that_another_catalog_dropped_throws_index_not_found" \
  "sed -i 's/        \&\& !Exists();/        \&\& Exists();/' src/Nordmann.LUI/HandleCalls.cs"

# A typed handle catches for itself again (#350): the next operation is written with a catch of its own, or without one.
expect_caught "a-handle-catches-for-itself" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~HandleCallTests.A_typed_handle_catches_nothing_itself" \
  "sed -i 's|    public long Count() =>|    public long Count() { try { return _inner.Count(); } catch (InvalidOperationException) { return 0; } }\n    private long CountThroughTheOnePlace() =>|' src/Nordmann.LUI/LuiIndexOfKey.cs"

# A typed handle reaches its index beside the one place (#350): the operation knows no dropped index.
expect_caught "a-handle-reaches-its-index-beside-the-one-place" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~HandleCallTests.A_typed_handle_reaches_its_index_only_through_the_one_place" \
  "sed -i 's|        Calls.Run(this, static call => call._inner.Count());|        _inner.Count();|' src/Nordmann.LUI/LuiIndexOfKey.cs"

# The one place of the write refusals forgets a refusal (#350): the operation shows the application the bare error of SQLite.
expect_caught "a-write-refusal-forgets-the-document-ids" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~EmbeddedWriteTests.Running_out_of_document_ids_says_so" \
  "sed -i 's/Database.IsReadOnlyRefusal(exception) || IsDocIdExhausted(exception);/Database.IsReadOnlyRefusal(exception);/' src/Nordmann.LUI/Indexes/WriteRefusal.cs"

expect_caught "a-write-refusal-forgets-the-file-that-may-not-be-written" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~ReadOnlyCatalogTests.A_write_in_a_read_only_catalog_is_refused" \
  "sed -i 's/Database.IsReadOnlyRefusal(exception) || IsDocIdExhausted(exception);/IsDocIdExhausted(exception);/' src/Nordmann.LUI/Indexes/WriteRefusal.cs"

# An operation decides for itself again what an error of SQLite means (#350): a catch that is not the one form and not in the table.
expect_caught "an-operation-explains-an-error-of-sqlite-itself" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~WriteRefusalTests.A_catch_of_an_error_of_sqlite_is_the_one_form_or_one_of_the_counted_others" \
  "sed -i '0,/when (WriteRefusal.Is(exception))/s//when (Database.IsReadOnlyRefusal(exception))/' src/Nordmann.LUI/Indexes/EmbeddedIndex.cs"

# A class gets a private copy of the helper for commands again (#350).
expect_caught "a-class-has-its-own-helper-for-commands" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~SqlHelperTests.No_class_has_a_private_copy_of_the_helper_for_commands" \
  "sed -i 's|    internal const int Examples = 5;|&\n\n    private static void Execute(SqliteConnection connection, string sql) => Sql.Execute(connection, transaction: null, sql);|' src/Nordmann.LUI/Indexes/IndexCheck.cs"

# A linked index gets the advice of an embedded one (#350): it has no entries to export.
expect_caught "a-linked-index-is-told-to-export-its-entries" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.Running_out_of_document_ids_says_so_and_names_the_way_out" \
  "sed -i 's/throw WriteRefusal.Of(exception, _database, \"writing to a linked index\", _name, linked: true);/throw WriteRefusal.Of(exception, _database, \"writing to a linked index\", _name, linked: false);/' src/Nordmann.LUI/Indexes/LinkedSync.cs"

# An operation asks the one place and then makes its own exception (#350).
expect_caught "an-operation-asks-the-one-place-and-answers-itself" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~WriteRefusalTests.The_one_form_throws_what_the_one_place_makes" \
  "sed -i 's/throw WriteRefusal.Of(exception, database, \"dropping an index\", name, linked: false);/throw database.ReadOnlyRefusal(\"dropping an index\", name, exception);/' src/Nordmann.LUI/Indexes/IndexStore.cs"

# A write to a linked index in a transaction of the application is not whole (#478): the statements before the one that failed stay.
expect_caught "a-failed-write-in-the-transaction-of-the-application-leaves-a-half" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedTextKeyTests.A_refresh_that_fails_in_a_transaction_of_the_application_changes_nothing" \
  "sed -i 's/                WriteOrNothing(connection, transaction, write);/                write(connection, transaction);/' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

expect_caught "a-failed-write-is-not-undone-to-the-savepoint" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncTests.A_refresh_of_many_that_fails_in_the_transaction_of_the_application_changes_nothing" \
  "sed -i 's/ROLLBACK TO {Savepoint}; RELEASE {Savepoint};/RELEASE {Savepoint};/' src/Nordmann.LUI/Indexes/LinkedIndex.cs"

# A savepoint that SQLite does not open is an error (#478): a refresh inside a statement of the application that writes fails.
expect_caught "a-refresh-inside-a-writing-statement-is-refused" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~LinkedSyncTests.A_refresh_inside_a_statement_of_the_application_that_writes_and_returns_rows_works" \
  "sed -i 's/is var opened \&\& opened == raw.SQLITE_BUSY)/is var opened \&\& opened == raw.SQLITE_ABORT)/' src/Nordmann.LUI/Indexes/LinkedIndex.cs"
