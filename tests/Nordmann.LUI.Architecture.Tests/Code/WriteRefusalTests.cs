using System.Text.RegularExpressions;
using Nordmann.LUI.Testing;
using Shouldly;

namespace Nordmann.LUI.Architecture.Tests.Code;

/// <summary>
/// One place says what an error of SQLite means for a write (issue #350): <c>WriteRefusal</c>. An operation that writes
/// has one form of <c>catch</c> — it asks <c>WriteRefusal.Is</c> and throws what <c>WriteRefusal.Of</c> makes. Every other
/// <c>catch</c> of a <c>SqliteException</c> in the library is counted here, file by file: a new one is a decision that is
/// made on purpose, with this table.
/// </summary>
public sealed class WriteRefusalTests
{
    private const string TheOneForm = "catch (SqliteException exception) when (WriteRefusal.Is(exception))";

    /// <summary>
    /// The handlers that are not a refusal of a write: best-effort statements, the answer of the guard, a file that is no catalog —
    /// and in <c>LinkedIndex</c> the five operations that read the table of the application, each with the one form that asks
    /// whether that table changed under the index (issue #355: the result of the operation is its return value, so the
    /// <c>catch</c> stands where the operation is, not around a delegate).
    /// </summary>
    private static readonly Dictionary<string, int> Others = new(StringComparer.Ordinal)
    {
        ["Indexes/EmbeddedIndex.cs"] = 1,
        ["Indexes/EmbeddedSync.cs"] = 1,
        ["Indexes/IndexCheck.cs"] = 1,
        ["Indexes/IndexStore.cs"] = 2,
        ["Indexes/LinkedIndex.cs"] = 8,
        ["Indexes/LinkedSync.cs"] = 4,
        ["CatalogFile.cs"] = 2,
        ["Normalization/FoldProbe.cs"] = 1,
    };

    private static readonly Regex AnyCatch = new(@"catch \(SqliteException\b[^\n]*", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));

    private static readonly Regex TheOneFormAndItsThrow = new(
        Regex.Escape(TheOneForm) + @"\s*\{\s*throw WriteRefusal\.Of\(exception, [^;]+\);\s*\}",
        RegexOptions.CultureInvariant,
        TimeSpan.FromSeconds(1));

    [Fact]
    public void A_catch_of_an_error_of_sqlite_is_the_one_form_or_one_of_the_counted_others()
    {
        var found = Sources()
            .Select(source => (source.File, Count: AnyCatch.Matches(source.Text).Count(match => !match.Value.StartsWith(TheOneForm, StringComparison.Ordinal))))
            .Where(file => file.Count > 0)
            .ToDictionary(file => file.File, file => file.Count, StringComparer.Ordinal);

        found.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}: {pair.Value}")
            .ShouldBe(
                Others.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key}: {pair.Value}"),
                "a write that SQLite refuses is explained by WriteRefusal, in the one form; another catch of a SqliteException is added to the table on purpose");
    }

    [Fact]
    public void The_one_form_throws_what_the_one_place_makes()
    {
        var sources = Sources().ToArray();
        var forms = sources.Sum(source => Regex.Count(source.Text, Regex.Escape(TheOneForm), RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1)));

        forms.ShouldBeGreaterThan(0, "the reader of the sources is broken");
        sources.Sum(source => TheOneFormAndItsThrow.Count(source.Text))
            .ShouldBe(forms, "a catch that asks WriteRefusal.Is throws WriteRefusal.Of(...) and nothing else");
    }

    private static IEnumerable<(string File, string Text)> Sources()
    {
        var root = Path.Combine(Repository.RootPath, "src", "Nordmann.LUI");
        return Repository.SourceFiles(root)
            .Select(file => (Path.GetRelativePath(root, file).Replace('\\', '/'), File.ReadAllText(file)));
    }
}
