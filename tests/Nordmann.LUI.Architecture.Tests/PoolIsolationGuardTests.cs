using Microsoft.Data.Sqlite;
using Shouldly;

using Nordmann.LUI.Testing;

namespace Nordmann.LUI.Architecture.Tests;

/// <summary>
/// No test closes the connections of the whole process (issue #311). The test classes run in parallel: closing every pool
/// closes the last connection of another test's file, SQLite checkpoints that file's write-ahead log into it, and a test
/// that compares the bytes of its file fails for a write that nothing made. A test closes the connections of its own file
/// with <c>TestDatabase.ClearPool</c> or <c>TestDatabase.ClearPoolOf</c>.
/// </summary>
public sealed class PoolIsolationGuardTests
{
    [Fact]
    public void No_test_clears_the_pools_of_the_whole_process()
    {
        var call = nameof(SqliteConnection.ClearAllPools) + "(";
        var sources = Repository.ProjectFiles()
            .Where(Repository.IsTestProject)
            .Select(project => Path.GetDirectoryName(project)!)
            .Append(Path.Combine(Repository.RootPath, "tests"))
            .SelectMany(Repository.SourceFiles)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        sources.ShouldNotBeEmpty("the reader of the test sources is broken");

        sources
            .Where(file => File.ReadAllText(file).Contains(call, StringComparison.Ordinal))
            .Select(file => Path.GetRelativePath(Repository.RootPath, file).Replace('\\', '/'))
            .ShouldBeEmpty("a test closes the connections of its own file — TestDatabase.ClearPool — never every pool of the process");
    }
}
