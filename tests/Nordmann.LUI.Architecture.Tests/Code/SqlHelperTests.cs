using System.Text.RegularExpressions;
using Nordmann.LUI.Testing;
using Shouldly;

namespace Nordmann.LUI.Architecture.Tests.Code;

/// <summary>
/// One helper makes and runs a command (issue #350): <c>Storage.Sql</c>. A class that writes statements has no private
/// copy of it. The one exception is the probe of the folding: <c>Normalization</c> may not use <c>Storage</c>
/// (<see cref="InternalLayeringTests"/>), so it keeps its own.
/// </summary>
public sealed class SqlHelperTests
{
    private static readonly Regex PrivateCopy = new(
        @"private static (?:SqliteCommand|void|long) (?:Command|Execute|Scalar)\(SqliteConnection ",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    [Fact]
    public void No_class_has_a_private_copy_of_the_helper_for_commands()
    {
        var root = Path.Combine(Repository.RootPath, "src", "Nordmann.LUI");
        var sources = Repository.SourceFiles(root).ToArray();
        sources.ShouldNotBeEmpty("the reader of the sources is broken");

        sources
            .Where(file => PrivateCopy.IsMatch(File.ReadAllText(file)))
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .ShouldBe(["Normalization/FoldProbe.cs"], "a statement is made and run with Storage.Sql — Command, Execute, Scalar");
    }
}
