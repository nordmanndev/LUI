using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Nordmann.LUI.Testing;
using Shouldly;

namespace Nordmann.LUI.Architecture.Tests.Code;

/// <summary>
/// No code that runs in the test processes closes the connections of the whole process (issue #311). The test classes run in
/// parallel: closing every pool closes the last connection of another test's file, SQLite checkpoints that file's
/// write-ahead log into it, and a test that compares the bytes of its file fails for a write that nothing made. A test
/// closes the connections of its own file with <c>TestDatabase.ClearPool</c> or <c>TestDatabase.ClearPoolOf</c>; the library
/// and the sample close the pools of their own connection strings.
/// </summary>
public sealed class PoolIsolationGuardTests
{
    /// <summary>A use of the member — a call, also with a space before the bracket, or a method group.</summary>
    private static readonly Regex ClearAllPools = new(
        @"\.\s*" + nameof(SqliteConnection.ClearAllPools) + @"\b",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    /// <summary>The directories whose code runs in the test processes.</summary>
    private static readonly string[] Roots = ["src", "samples", "tests"];

    [Fact]
    public void No_code_of_the_tests_the_library_or_the_sample_clears_the_pools_of_the_whole_process()
    {
        var self = Path.Combine(Repository.RootPath, "tests", "Nordmann.LUI.Architecture.Tests", "Code", nameof(PoolIsolationGuardTests) + ".cs");
        var sources = Roots
            .SelectMany(directory => Repository.SourceFiles(Path.Combine(Repository.RootPath, directory)))
            .Where(file => !string.Equals(Path.GetFullPath(file), Path.GetFullPath(self), StringComparison.Ordinal))
            .ToArray();
        sources.ShouldNotBeEmpty("the reader of the sources is broken");

        sources
            .Where(file => ClearAllPools.IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(Repository.RootPath, file).Replace('\\', '/'))
            .ShouldBeEmpty("a test closes the connections of its own file — TestDatabase.ClearPool — never every pool of the process");
    }
}
