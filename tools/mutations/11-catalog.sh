# The catalog: the ways to open a file, the definitions, the handles, the format.
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# The pragmas are applied again on every write (issue #237): a command and two statements, about 1 KB per write. The allocation test of a
# write has to see it above its bounds (they include the definition check of the typed handle, #268).
expect_caught "the-pragmas-are-applied-on-every-write" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~WriteAllocationTests.A_write_takes_a_connection_of_the_pool_and_does_not_apply_its_pragmas_again" \
  "sed -i 's|if (handle is not null \&\& Configured.TryGetValue(handle, out var applied)|if (false \&\& handle is not null \&\& Configured.TryGetValue(handle, out var applied)|' src/Nordmann.LUI/Storage/Database.cs"

# A null string key reaches the file (#268): the provider answers with "Value must be set." and no index, or an internal exception —
# the rule of LuiKey.FromString(null) of 0.3.0 is gone.
expect_caught "a-null-string-key-reaches-the-provider" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_null_string_key_is_refused_at_every_entry_point" \
  "sed -i 's|        if (key is null)|        if (key is null) { return string.Empty; }\n        if (key is null)|' src/Nordmann.LUI/KeyConversion.cs"

# An open call that forgets the handle it handed out (issue #265, ADR-0075): every call builds a handle, and the thin
# handle — the same instance for the same definition, nothing allocated — is gone.
expect_caught "an-open-call-that-forgets-its-handle" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~HandleLookupTests.Index_returns_the_same_instance_for_the_same_definition" \
  "sed -i 's|            _handles.AddOrUpdate(definition, new HandleOfDefinition(handle, runtime.Guard));|            _ = new HandleOfDefinition(handle, runtime.Guard);|' src/Nordmann.LUI/IndexDirectory.cs"

# A name that is not remembered as missing (issue #265, ADR-0075): the unknown name reloads the definitions at every
# call, and a request for an index that is not there is a read of the whole of lui_meta.
expect_caught "a-missing-name-that-is-not-remembered" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~HandleLookupTests.An_unknown_name_reloads_once_then_throws_and_does_not_reload_again_while_the_counter_is_unchanged" \
  "sed -i 's|            _ = snapshot.Missing.TryAdd(name, 0);|            _ = snapshot.Missing.Count;|' src/Nordmann.LUI/Indexes/StoredIndexes.cs"

# A drop that leaves the runtime of the index alive (issue #265, ADR-0075): the handle of the dropped index is not
# stale, and the next index of that name gets the typo dictionary and the handle of the old one.
expect_caught "a-drop-that-leaves-the-runtime-alive" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~HandleLookupTests.A_handle_of_an_index_that_this_catalog_dropped_stays_dropped_and_the_open_call_gives_a_new_one" \
  "sed -i 's|        StaleHandlesOf(name);|        _ = name;|' src/Nordmann.LUI/IndexDirectory.cs"

# A guard that judges the newest definitions and not the snapshot of its operation (issue #265, review of pull request 286):
# a read that pinned its snapshot between a drop and a create runs on tables that are not there.
expect_caught "a-guard-that-judges-another-snapshot-than-the-operation" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~StaleHandleTests.A_read_that_pinned_its_snapshot_between_a_drop_and_a_create_ends_in_the_proper_exception" \
  "sed -i 's|IndexStore.ReadIndex(connection, transaction, Name);|IndexStore.ReadIndex(_stored.Database, Name);|' src/Nordmann.LUI/Indexes/IndexGuard.cs"

# The open does not look for the column of the state (issue #272, ADR-0077, review of pull request 290): a file of an early build
# would fail later, at the first read or write of the state, with a SQLite error.
expect_caught "an-early-build-file-without-the-state-column-is-opened" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~FormatVersionTests.A_file_of_the_format_without_the_state_column_is_rejected_on_open" \
  "sed -i 's#if (missing.Count > 0 \&\& HasAnyIndex(connection))#if (missing.Count > 0 \&\& !HasAnyIndex(connection))#' src/Nordmann.LUI/Indexes/IndexStore.cs"

# The open refuses a lui_meta of 0.3.0 that has no row (issue #272, review of pull request 290, round 2): a catalog without an
# index has no format to reject, and its first Create adds the column of the state.
expect_caught "an-empty-catalog-of-0-3-0-is-refused-as-an-early-build" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~FormatVersionTests.A_catalog_of_0_3_0_without_an_index_still_opens_and_its_first_create_adds_the_state_column" \
  "sed -i 's#if (missing.Count > 0 \\&\\& HasAnyIndex(connection))#if (missing.Count > 0)#' src/Nordmann.LUI/Indexes/IndexStore.cs"

# The first Create does not add the column to an empty lui_meta (issue #272, ADR-0077): a linked index could not write its flag.
expect_caught "the-first-create-does-not-add-the-state-column" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~FormatVersionTests.A_catalog_of_0_3_0_without_an_index_still_opens_and_its_first_create_adds_the_state_column" \
  "sed -i 's#        EnsureStateColumns(database, connection, transaction);##' src/Nordmann.LUI/Indexes/IndexStore.cs"

# The open check forgets a column of the sync (issue #271, ADR-0077): a file of the build of #272 would fail later, with a SQLite error, at the first sync.
expect_caught "an-early-file-without-the-lease-column-is-opened" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~FormatVersionTests.A_file_of_the_format_without_a_column_of_the_sync_is_rejected_on_open" \
  "sed -i '/(\"sync_lease_expires\", \"INTEGER\"),/d' src/Nordmann.LUI/Schema/Meta.cs"

# A step runs although the state of the index does not need it (issue #266, ADR-0076): the triggers are created and announced again by every call, and a second Initialize() is not a call that does nothing.
expect_caught "initialize-runs-a-step-the-state-does-not-need" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~InitializeTests.A_second_Initialize_does_nothing" \
  "sed -i 's|file.Triggers == LuiTriggerState.Current|false|' src/Nordmann.LUI/CatalogInitialization.cs"

# The first sync runs before the triggers exist (issue #266, ADR-0077): a row written between the two is in neither the sync nor the outbox — and the flag is false by then.
expect_caught "initialize-syncs-before-it-installs-the-triggers" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~InitializeTests.The_triggers_come_before_the_first_sync_so_that_a_row_written_between_the_two_is_not_lost" \
  "perl -0pi -e 's|(            if \\(options.InstallTriggers\\)\\n            \\{\\n                EachIndex\\(InstallTriggers\\);\\n            \\}\\n\\n)(            if \\(options.InitialSync\\)\\n            \\{\\n                EachIndex\\(RunInitialSync\\);\\n            \\}\\n)|\$2\\n\$1|' src/Nordmann.LUI/CatalogInitialization.cs"

# The error of one index ends the call (issue #266, ADR-0076): the other indexes are not initialized, and no report says what was done.
expect_caught "an-exception-of-one-index-stops-the-others" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~InitializeTests.One_failing_index_does_not_stop_the_others" \
  "sed -i 's|            run.Fail(step, exception);|            _ = exception; throw;|' src/Nordmann.LUI/CatalogInitialization.cs"

# The typo dictionaries are built before the file steps (issue #266, ADR-0076): they miss the words of the syncs, and an index with a file step left gets none.
expect_caught "dictionaries-are-built-before-the-file-steps" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~InitializeTests.Initialize_with_defaults_brings_three_indexes_to_ready_in_order" \
  "perl -0pi -e 's|(        // 1 the triggers, 2 the first syncs, 3 the outbox.*?\\n        \\}\\n\\n)(        // 4 the dictionaries.*?\\n        \\}\\n\\n)|\$2\$1|s' src/Nordmann.LUI/CatalogInitialization.cs"

# A dictionary is built for an index that has a file step left (issue #266, ADR-0076): it misses the words of a sync that is still to come — also when the call itself
# switched the step off.
expect_caught "a-dictionary-is-built-for-an-index-with-a-file-step-left" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~InitializeTests.A_dictionary_waits_for_the_file_steps_of_its_index_also_when_an_option_switched_them_off" \
  "sed -i 's|if (!_readOnly \\&\\& state.File is|if (false \\&\\& state.File is|' src/Nordmann.LUI/CatalogInitialization.cs"

# The dictionaries are built in parallel (issue #266, ADR-0076): the peak memory is the sum of the dictionaries and not the largest.
expect_caught "the-dictionaries-are-built-in-parallel" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~InitializeTests.The_dictionaries_are_built_one_after_the_other" \
  "sed -i 's|            EachIndex(BuildTypoDictionary);|            _ = Parallel.ForEach(_runs.Where(run => run.Error is null), BuildTypoDictionary);|' src/Nordmann.LUI/CatalogInitialization.cs"

# A catalog that may not write tries the file steps (issue #266, ADR-0076): the triggers are refused, and the call fails for what a reader cannot do.
expect_caught "a-read-only-catalog-tries-the-file-steps" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~InitializeTests.On_a_read_only_catalog_only_the_dictionaries_are_built" \
  "sed -i 's|        if (!_readOnly)\$|        if (true)|' src/Nordmann.LUI/CatalogInitialization.cs"

# NeedsInitialization says 'due' where another process holds the lease (issue #266, ADR-0076): the one flag no longer says what the call would do.
expect_caught "needs-initialization-reports-a-running-sync-as-due" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~InitializeTests.NeedsInitialization_reads_the_state_of_the_index_from_the_file_and_names_it_in_text" \
  "sed -i 's|(SyncRunning ? LuiInitializationNeeds.InitialSyncRunningElsewhere : LuiInitializationNeeds.InitialSync)|LuiInitializationNeeds.InitialSync|' src/Nordmann.LUI/Indexes/LinkedInitialization.cs"

# The loser of the take of the lease fails (issue #266, review of #294, B2): two processes that start together both read 'the lease is free', and the one that loses the take
# throws a LuiInitializeException — which stops a host whose initializer lets it escape.
expect_caught "the-loser-of-the-take-of-the-lease-fails" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~InitializeTests.A_lease_that_is_taken_between_the_read_and_the_take_is_running_elsewhere_and_no_failure" \
  "sed -i 's|catch (LuiSyncInProgressException exception) when (exception.Owner is not null)|catch (LuiSyncInProgressException exception) when (exception.Owner is null)|' src/Nordmann.LUI/CatalogInitialization.cs"

# A connection string is taken as a path again (issue #233): the catalogue would create a file that is literally called
# "Data Source=app.db". The test opens six forms of a connection string in the three ways and wants the refusal.
expect_caught "a-connection-string-is-taken-as-a-path" "${INTEGRATION_PROJECT}" \
  "A_connection_string_is_no_file_path" \
  "sed -i 's|if (ConnectionStringKeyword(path) is { } keyword)|if (ConnectionStringKeyword(path) is { } keyword \&\& path.Length == 0)|' src/Nordmann.LUI/CatalogFile.cs"

# The refusal repeats the text it refuses (issue #233, ADR-0078): a password of the connection string would land in the
# log of the host.
expect_caught "the-refusal-repeats-the-connection-string" "${INTEGRATION_PROJECT}" \
  "The_refusal_of_a_connection_string_does_not_repeat_it" \
  "sed -i \"s|and this is a connection string: it names|and '{path}' is a connection string: it names|\" src/Nordmann.LUI/CatalogFile.cs"
