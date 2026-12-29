# The map of the tests (TestLandscapeTests).
#
# Read by tools/mutation-check.sh, in the order of the file names. A control is a call of expect_caught,
# expect_refused, expect_command_caught or expect_pass; docs/testing.md says how to write one.

# A test file in a folder that the map of the tests does not list (ADR-0019; the map has a row per folder, issue #452).
expect_caught "test-file-missing-from-the-map" "${ARCHITECTURE_PROJECT}" \
  "Every_folder_that_holds_a_test_is_listed_in_the_map" \
  "printf 'namespace Nordmann.LUI.Unit.Tests;\n\npublic sealed class UnlistedTests\n{\n    [Fact]\n    public void A_test()\n    {\n    }\n}\n' > tests/Nordmann.LUI.Unit.Tests/UnlistedTests.cs"

# A row of the map that points at a folder which holds no test (ADR-0019).
expect_caught "map-row-without-a-file" "${ARCHITECTURE_PROJECT}" \
  "Every_folder_the_map_lists_holds_a_test" \
  "sed -i 's|Unit\.Tests/Similarity)|Unit.Tests/SimilarityGone)|' docs/testing.md"

# A unit test that opens a database (ADR-0019) — the unit layer is the rules on their own.
expect_caught "unit-test-opens-a-database" "${ARCHITECTURE_PROJECT}" \
  "The_unit_layer_opens_no_database" \
  "printf 'namespace Nordmann.LUI.Unit.Tests;\n\ninternal static class Probe\n{\n    internal static object Open() => LuiCatalog.Open(\"probe.db\");\n}\n' > tests/Nordmann.LUI.Unit.Tests/Probe.cs"

# A test file whose only test is skipped is still a test file, and its folder one the map has to list (review of PR #25).
expect_caught "skipped-test-file-missing-from-the-map" "${ARCHITECTURE_PROJECT}" \
  "Every_folder_that_holds_a_test_is_listed_in_the_map" \
  "printf 'namespace Nordmann.LUI.Unit.Tests;\n\npublic sealed class SkippedTests\n{\n    [Fact(Skip = \"later\")]\n    public void A_test()\n    {\n    }\n}\n' > tests/Nordmann.LUI.Unit.Tests/SkippedTests.cs"

# A folder of tests of the sample is not listed (issue #76): the tests of the sample sit beside it, outside tests/ — the
# guard of the map has to see them there too.
expect_caught "sample-test-file-missing-from-the-map" "${ARCHITECTURE_PROJECT}" \
  "Every_folder_that_holds_a_test_is_listed_in_the_map" \
  "mkdir -p samples/Lui.Sample.Tests/Unlisted && printf 'namespace Nordmann.LUI.Sample.Tests.Unlisted;\n\npublic sealed class UnlistedSampleTests\n{\n    [Fact]\n    public void A_test()\n    {\n    }\n}\n' > samples/Lui.Sample.Tests/Unlisted/UnlistedSampleTests.cs"

# A row of the map names a layer its file does not sit in (issue #89): the link points at the sample, the row says
# "Integration" — the guard compared the project of the link and never the layer of the row.
expect_caught "map-row-names-another-layer" "${ARCHITECTURE_PROJECT}" \
  "Every_folder_the_map_lists_sits_in_the_layer_the_map_names" \
  "sed -i 's#^\(| \[\`Lui.Sample.Tests\`\]([^)]*) | \)Sample |#\1Integration |#' docs/testing.md"

# A test file whose class has no comment (issue #452): the map lists folders, so the sentence on what a file proves is
# the comment of its class — a file without one is a test nobody can place. A commented helper beside the class
# does not speak for it (review of pull request 460).
expect_caught "test-file-without-a-comment" "${ARCHITECTURE_PROJECT}" \
  "Every_test_file_says_in_the_comment_of_its_class_what_it_proves" \
  "printf 'namespace Nordmann.LUI.Unit.Tests.Text;\n\n/// <summary>A helper of the tests.</summary>\npublic sealed class SilentHelper\n{\n}\n\npublic sealed class SilentTests\n{\n    [Fact]\n    public void A_test()\n    {\n    }\n}\n' > tests/Nordmann.LUI.Unit.Tests/Text/SilentTests.cs"

# A test project the map has no layer for (issue #89): a fixed list of projects did not see a new one at all.
expect_caught "test-project-without-a-layer" "${ARCHITECTURE_PROJECT}" \
  "Every_test_project_of_the_tree_has_a_layer_of_the_map" \
  "mkdir -p samples/Lui.Sample.Tests2 && printf '<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><IsTestProject>true</IsTestProject></PropertyGroup></Project>\n' > samples/Lui.Sample.Tests2/Lui.Sample.Tests2.csproj"

# A test project that does not write IsTestProject down (review of pull request 90, M1): the test SDK sets the
# property itself, so the project is a test project all the same — and the map has to have a layer for it.
expect_caught "test-sdk-project-without-a-layer" "${ARCHITECTURE_PROJECT}" \
  "Every_test_project_of_the_tree_has_a_layer_of_the_map" \
  "mkdir -p samples/Lui.Sample.Tests3 && printf '<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"Microsoft.NET.Test.Sdk\" /></ItemGroup></Project>\n' > samples/Lui.Sample.Tests3/Lui.Sample.Tests3.csproj"
