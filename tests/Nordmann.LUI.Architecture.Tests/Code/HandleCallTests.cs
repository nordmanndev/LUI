using System.Text.RegularExpressions;
using Nordmann.LUI.Testing;
using Shouldly;

namespace Nordmann.LUI.Architecture.Tests.Code;

/// <summary>
/// Every operation of a typed handle runs through one place (issue #350): <c>HandleCalls.Run</c> turns an error that
/// means "the index was dropped" into a <c>LuiIndexNotFoundException</c>. A handle that catches for itself, or that
/// reaches its index beside that place, is an operation that can show the application a bare error of SQLite.
/// </summary>
public sealed class HandleCallTests
{
    /// <summary>The six files of the typed handles.</summary>
    private static readonly string[] Handles =
    [
        "LuiIndexOfKey.cs", "LuiIndexOfKeyAndPayload.cs",
        "LuiEmbeddedIndexOfKey.cs", "LuiEmbeddedIndexOfKeyAndPayload.cs",
        "LuiLinkedIndexOfKey.cs", "LuiLinkedIndexOfKeyAndPayload.cs",
    ];

    /// <summary>What a handle reads from its index without a statement: what the definition says, and the script of the triggers, which is text.</summary>
    private static readonly string[] WithoutAStatement = ["Name", "Kind", "TypoDistance", "TypoReach", "TypoDictionaryState", "TriggerScript"];

    /// <summary>A member of the index that is used directly — not through the value that <c>Run</c> hands to the call.</summary>
    private static readonly Regex Direct = new(@"(?<![\w.])_(?:index|inner)\.(?<member>\w+)", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly Regex Catch = new(@"\bcatch\b", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    [Fact]
    public void A_typed_handle_catches_nothing_itself()
    {
        Handles
            .Where(file => Catch.IsMatch(Code(file)))
            .ShouldBeEmpty("an operation of a handle runs through Calls.Run, which knows a dropped index — it has no catch of its own");
    }

    [Fact]
    public void A_typed_handle_reaches_its_index_only_through_the_one_place()
    {
        Handles.Sum(file => Direct.Count(Code(file))).ShouldBeGreaterThan(0, "the reader of the handles is broken");

        Handles
            .SelectMany(file => Direct.Matches(Code(file)).Select(match => $"{file}: {match.Groups["member"].Value}"))
            .Where(use => !WithoutAStatement.Contains(use[(use.IndexOf(": ", StringComparison.Ordinal) + 2)..], StringComparer.Ordinal))
            .ShouldBeEmpty("an operation that runs a statement is a static lambda in Calls.Run, and it reaches the index through the value it is handed");
    }

    /// <summary>The code of a handle without its comments: a comment may name the index.</summary>
    private static string Code(string file) =>
        string.Join(
            '\n',
            File.ReadLines(Path.Combine(Repository.RootPath, "src", "Nordmann.LUI", file))
                .Select(line => line.TrimStart())
                .Where(line => !line.StartsWith("//", StringComparison.Ordinal)));
}
