# The rules of the code: the layers, the namespaces, the trait of the clock.
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# A source file in the wrong namespace.
expect_caught "namespace-folder-mismatch" "${ARCHITECTURE_PROJECT}" \
  "Every_source_file_declares_the_namespace_of_its_folder" \
  "mkdir -p src/Nordmann.LUI/Schema && printf 'namespace Nordmann.LUI.Wrong;\n\ninternal static class Probe\n{\n}\n' > src/Nordmann.LUI/Schema/Probe.cs"

# The query path reaches up to the catalog — the named exception of ADR-0014 is gone (review DevEx D4, PR-007).
expect_caught "query-path-uses-the-catalog" "${ARCHITECTURE_PROJECT}" \
  "No_layer_goes_up_through_the_facade" \
  "printf 'namespace Nordmann.LUI.Querying;\n\ninternal static class Probe\n{\n    internal static string Name(LuiCatalog catalog) => catalog.Path;\n}\n' > src/Nordmann.LUI/Querying/Probe.cs"

# The connections reach up to the schema: Storage is the bottom layer.
expect_caught "storage-knows-the-schema" "${ARCHITECTURE_PROJECT}" \
  "A_namespace_knows_only_the_ones_below_it" \
  "printf 'namespace Nordmann.LUI.Storage;\n\ninternal static class Probe\n{\n    internal static System.Type Type => typeof(Nordmann.LUI.Schema.RowId);\n}\n' > src/Nordmann.LUI/Storage/Probe.cs"

# A test whose namespace is not its folder (issue #77): the folders of the tests are their subjects, as in the library.
expect_caught "test-file-in-another-namespace" "${ARCHITECTURE_PROJECT}" \
  "Every_test_source_file_declares_the_namespace_of_its_folder" \
  "printf 'namespace Nordmann.LUI.Integration.Tests;\n\ninternal static class Probe\n{\n}\n' > tests/Nordmann.LUI.Integration.Tests/Linked/Probe.cs"

# A test that reads the clock without the trait (issue #78): it would run in the fast loop of "Category!=Timing",
# and a loaded machine would turn it red with no fault.
expect_caught "a-clock-test-without-the-trait" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_test_that_reads_the_clock_carries_the_timing_trait" \
  "printf 'namespace Nordmann.LUI.Unit.Tests;\n\npublic sealed class ClockTests\n{\n    [Fact]\n    public void A_test()\n    {\n        _ = System.Diagnostics.Stopwatch.StartNew();\n    }\n}\n' > tests/Nordmann.LUI.Unit.Tests/ClockTests.cs"

# The trait of a class is lost (issue #78): every test of BusyTimeoutTests reads the clock.
expect_caught "a-clock-class-without-the-trait" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_test_that_reads_the_clock_carries_the_timing_trait" \
  "sed -i '/^\[Trait(\"Category\", \"Timing\")\]\$/d' tests/Nordmann.LUI.Integration.Tests/Concurrency/BusyTimeoutTests.cs"

# A polling loop without the trait (review of pull request 95, M1): the form of the test of #94 — a loop around
# Task.Delay — was not a reading of the clock to the first version of the guard.
expect_caught "a-polling-loop-without-the-trait" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_test_that_reads_the_clock_carries_the_timing_trait" \
  "printf 'namespace Nordmann.LUI.Unit.Tests;\n\npublic sealed class PollTests\n{\n    [Fact]\n    public async Task A_test()\n    {\n        for (var i = 0; i < 3; i++)\n        {\n            await Task.Delay(10);\n        }\n    }\n}\n' > tests/Nordmann.LUI.Unit.Tests/PollTests.cs"

# A test that reads the clock through a helper of its file (review of pull request 95, M1): the body of the test
# names no clock, the helper it calls does.
expect_caught "a-clock-helper-without-the-trait" "${ARCHITECTURE_PROJECT}" \
  "FullyQualifiedName~Every_test_that_reads_the_clock_carries_the_timing_trait" \
  "printf 'namespace Nordmann.LUI.Unit.Tests;\n\npublic sealed class HelperTests\n{\n    [Fact]\n    public void A_test()\n    {\n        _ = Measure();\n    }\n\n    private static long Measure() => System.Diagnostics.Stopwatch.GetTimestamp();\n}\n' > tests/Nordmann.LUI.Unit.Tests/HelperTests.cs"
