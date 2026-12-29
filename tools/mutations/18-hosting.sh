# The package Nordmann.LUI.Hosting: the registration, the initializer, the outbox service.
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# A round of the outbox that fails is swallowed again (ADR-0045, ADR-0076, review of pull request 69): the loop catches
# the failure and tells nobody. The test that renames the table under a running host has to miss the warning.
expect_caught "a-failed-round-of-the-outbox-is-silent" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_failing_round_is_logged_and_retried_with_backoff" \
  "sed -i 's|            LogRoundFailed(exception, failures, next.TotalSeconds);|            _ = exception;|' src/Nordmann.LUI.Hosting/Hosting/LuiOutboxService.cs"

# The stop of the outbox loop leaves the rounds running (issue #106, issue #148, ADR-0076): the rounds would go on against a
# host that is shutting down. The wait of the loop ends with the stop — and a loop that swallows that end goes on into a
# round at once, so that the test sees a round that began after the stop.
expect_caught "a-stop-that-keeps-the-rounds" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~After_the_host_stops_no_round_begins" \
  "perl -0pi -e 's|(await wait.ConfigureAwait\(false\);\n            \}\n            catch \(OperationCanceledException\)\n            \{\n)                return;|\$1                // the stop is swallowed|' src/Nordmann.LUI.Hosting/Hosting/LuiOutboxService.cs"

# A failing round stops the host (issue #106, ADR-0076): a round that fails is logged and tried again — a loop that lets the
# failure escape ends the service, and the host with it. (The guard against overlapping rounds of the warm-up service
# of 0.3.0 has no successor: the loop of AddLuiOutbox is one task that waits, runs a round and waits again.)
expect_caught "a-failing-round-stops-the-host" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~A_failing_round_is_logged_and_retried_with_backoff" \
  "sed -i 's|        catch (Exception exception)\$|        catch (TimeoutException exception)|' src/Nordmann.LUI.Hosting/Hosting/LuiOutboxService.cs"

# The disposal of the outbox service does not wait for the round that runs (issue #148): the round holds the file of the
# application, and the host that disposed the service is gone while LUI still writes (ADR-0076). The test of the
# disposal has to notice.
expect_caught "a-stop-that-does-not-wait-for-the-round" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~The_host_waits_for_a_round_that_runs_when_it_is_disposed" \
  "sed -i 's|            ExecuteTask?.GetAwaiter().GetResult();|            _ = ExecuteTask;|' src/Nordmann.LUI.Hosting/Hosting/LuiOutboxService.cs"

# A claim of a round that does not stay true (issue #185): the claim of a round that has begun is momentary — the
# round of the test waits for the write lock of the file, which the test itself holds, so it lives about a second,
# and a loaded machine can delay the poll of a test by more than that. A waiter that comes late must not miss the
# round, so the claim has to stay true.
expect_caught "a-claim-of-a-round-that-does-not-stay-true" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~The_claim_of_a_round_that_has_begun_stays_true_when_the_round_is_over" \
  "sed -i 's|            Volatile.Write(ref _running, 0);|            Interlocked.Exchange(ref _roundsBegun, 0);\n            Volatile.Write(ref _running, 0);|' src/Nordmann.LUI.Hosting/Hosting/LuiOutboxService.cs"

# The outbox loop does not back off (issue #266, ADR-0076): a round that fails is tried again at the interval, for ever, against a file that cannot be read.
expect_caught "the-outbox-service-does-not-back-off" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OutboxTests.A_failing_round_is_logged_and_retried_with_backoff" \
  "sed -i 's|        return ticks >= _maxBackoff.Ticks ? _maxBackoff : TimeSpan.FromTicks((long)ticks);|        return _interval;|' src/Nordmann.LUI.Hosting/Hosting/LuiOutboxService.cs"

# The outbox loop never resets after a success (issue #266, ADR-0076): the next failure continues the ladder where it was, and the count of the failures in a row is a lie.
expect_caught "the-outbox-service-never-resets-after-a-success" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OutboxTests.The_first_successful_round_returns_to_the_interval" \
  "sed -i 's|if (Interlocked.Exchange(ref _failures, 0) > 0)|if (Volatile.Read(ref _failures) > 0)|' src/Nordmann.LUI.Hosting/Hosting/LuiOutboxService.cs"

# The outbox loop starts on a read-only catalog (issue #266, ADR-0076): every round fails, and the host that was told to apply an outbox applies none.
expect_caught "the-outbox-service-starts-on-a-read-only-catalog" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OutboxTests.On_a_read_only_catalog_AddLuiOutbox_throws_at_start" \
  "sed -i 's|        if (_catalog.IsReadOnly)|        if (false)|' src/Nordmann.LUI.Hosting/Hosting/LuiOutboxService.cs"

# A wait that the timer cannot hold is accepted by the outbox registration (issue #266, review of #294, S2): the loop faults at the first wait and stops the host.
expect_caught "the-outbox-accepts-a-wait-the-timer-cannot-hold" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OutboxTests.The_outbox_is_registered_once_with_an_interval_or_with_options_and_with_positive_values" \
  "sed -i 's/ || options.MaxBackoff > longest//' src/Nordmann.LUI.Hosting/LuiServiceCollectionExtensions.cs"

# The initializer of the docs does not catch a failed call (issue #266, review of #294, round 2): it ends — or stops the host — at the first transient failure and the host stays 'not ready' for ever.
# The class of the page is the class the tests run, so a page that teaches another one fails.
expect_caught "the-initializer-of-the-docs-gives-up-after-one-failure" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~HostPatternTests.The_initializer_the_tests_run_is_the_one_of_the_README_and_of_the_api_page" \
  "sed -i 's|                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)|                catch (InvalidOperationException exception) when (exception is null)|' README.md"

# An Interval above what the timer can hold is accepted by the outbox registration (issue #266, review of #294): the loop faults at its first wait and stops the host.
expect_caught "the-outbox-accepts-an-interval-the-timer-cannot-hold" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~OutboxTests.The_outbox_is_registered_once_with_an_interval_or_with_options_and_with_positive_values" \
  "sed -i 's/ || options.Interval > longest//' src/Nordmann.LUI.Hosting/LuiServiceCollectionExtensions.cs"

# The initializer of the docs catches only a LuiInitializeException (issue #266, review of #294, round 3): the error of SQLite before the first step escapes and stops the host.
expect_caught "the-initializer-of-the-docs-catches-only-its-own-exception" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~HostPatternTests.The_initializer_the_tests_run_is_the_one_of_the_README_and_of_the_api_page" \
  "sed -i 's|                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)|                catch (LuiInitializeException exception) when (!stoppingToken.IsCancellationRequested)|' docs/api.md"

# The initializer of the sample (issue #263) is not the class of the docs: the application shows a start that no page teaches and no test has run.
expect_caught "the-initializer-of-the-sample-gives-up-after-one-failure" "${INTEGRATION_PROJECT}" \
  "FullyQualifiedName~HostPatternTests.The_initializer_the_tests_run_is_the_one_of_the_README_and_of_the_api_page" \
  "sed -i 's|                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)|                catch (InvalidOperationException exception) when (exception is null)|' samples/Lui.Sample/SearchInitializer.cs"
