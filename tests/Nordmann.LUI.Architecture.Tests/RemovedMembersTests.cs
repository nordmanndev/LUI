using System.Text.RegularExpressions;
using Nordmann.LUI.Testing;
using Shouldly;

namespace Nordmann.LUI.Architecture.Tests;

/// <summary>
/// The members that 0.4.0 removed (the removal table of the epic #258, #268), and the two that 0.6.0 renamed (#380), stay out of the documentation. A removed
/// name may stand in two places only: in <c>CHANGELOG.md</c>, where the migration notes are, and in the <b>before</b>
/// half of a before / after example — a fenced <c>text</c> block whose first line is <c>// before</c> (the after half is
/// a <c>csharp</c> block, and the package smoke test and <c>tools/tutorial-check.py</c> compile it). Everywhere else a
/// page that names a removed member teaches an API that does not exist (issue #263, criterion 2 and its addendum).
/// <para>
/// The records of the decisions in <c>docs/adr/</c> are records of what was true when they were written, and are not read
/// here; the local working folder <c>.agents/</c> is not part of the repository (ADR-0087).
/// </para>
/// </summary>
public sealed partial class RemovedMembersTests
{
    /// <summary>The directories that hold no documentation: the local working folder, build output, dependencies.</summary>
    private static readonly string[] SkippedDirectories = [".git", ".github", ".agents", "node_modules", "bin", "obj", "artifacts", "TestResults"];

    /// <summary>The marker of a before half: the first line of the <c>text</c> block.</summary>
    [GeneratedRegex(@"^\s*(?://|#)\s*before\b", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex BeforeMarker();

    /// <summary>A name in backticks and nothing else — the way a page names the family of a generic type: <c>`LuiHit`</c> stands for <c>LuiHit&lt;TKey&gt;</c>.</summary>
    [GeneratedRegex(@"`(?:LuiHit|LuiResult|LuiEntry|LuiQuery|ILuiPayloadSerializer)`", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 2000)]
    private static partial Regex FamilyName();

    /// <summary>One removed member, the way a page would name it, and a line that names it (the proof that the pattern is alive).</summary>
    private sealed record Removed(string Name, Regex Pattern, string Example);

    private static Regex Compiled(string pattern) =>
        new(pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));

    /// <summary>
    /// The removal table of #258, one entry per name. The non-generic <c>LuiHit</c>, <c>LuiResult</c>, <c>LuiEntry</c> and
    /// <c>LuiQuery</c> are found where they are used as a type; the bare name in backticks is the family of the generic
    /// type (the headings and the table of the types of <c>docs/api.md</c>) and is read as that.
    /// </summary>
    private static readonly Removed[] Table =
    [
        new("ILuiIndex", Compiled(@"\bILuiIndex\b"), "the interface ILuiIndex"),
        new("ILuiEmbeddedIndex", Compiled(@"\bILuiEmbeddedIndex\b"), "the interface ILuiEmbeddedIndex"),
        new("ILuiLinkedIndex", Compiled(@"\bILuiLinkedIndex\b"), "the interface ILuiLinkedIndex"),
        new("LuiHit", Compiled(@"\bLuiHit\b(?!<)"), "var hit = new LuiHit();"),
        new("LuiResult", Compiled(@"\bLuiResult\b(?!<)"), "LuiResult result = index.Search(\"a\");"),
        new("LuiEntry", Compiled(@"\bLuiEntry\b(?!<)"), "index.Upsert(new LuiEntry(1, \"a\"));"),
        new("LuiQuery", Compiled(@"\bLuiQuery\b(?!<)"), "LuiQuery query = index.Query(\"a\");"),
        new("LuiTypedIndex", Compiled(@"\bLuiTypedIndex\b"), "LuiTypedIndex<Recipe> view"),
        new("LuiTypedResult", Compiled(@"\bLuiTypedResult\b"), "LuiTypedResult<Recipe> result"),
        new("LuiTypedHit", Compiled(@"\bLuiTypedHit\b"), "LuiTypedHit<Recipe> hit"),
        new("As<T>()", Compiled(@"\.As<\w+>\(\)"), "var view = index.As<Recipe>();"),
        new("catalog.Create(name, …)", Compiled(@"\.Create\(\s*""|\bCreate\(name\b"), "var tags = catalog.Create(\"tags\", index => index.SingleWord());"),
        new("CreateLinked", Compiled(@"\bCreateLinked\b"), "catalog.CreateLinked(\"articles\", index => index)"),
        new("Index(name)", Compiled(@"\.Index\(\s*""|\bIndex\(name\)"), "var tags = catalog.Index(\"tags\");"),
        new("LinkedIndex(name)", Compiled(@"(?<![A-Za-z])LinkedIndex\s*[<(]"), "var articles = catalog.LinkedIndex(\"articles\");"),
        new("WithKey", Compiled(@"\bWithKey\b"), "index.WithKey(LuiKeyKind.Text)"),
        new("LuiKey", Compiled(@"\bLuiKey\b"), "var key = new LuiKey(1);"),
        new("LuiKeyKind", Compiled(@"\bLuiKeyKind\b"), "index.WithKey(LuiKeyKind.Text)"),
        new("LuiCatalogOptions.PayloadSerializer", Compiled(@"\bPayloadSerializer\b"), "new LuiCatalogOptions { PayloadSerializer = serializer }"),
        new("ILuiPayloadSerializer", Compiled(@"\bILuiPayloadSerializer\b(?!<)"), "class Serializer : ILuiPayloadSerializer"),
        new("LuiPayloadSerializer.Json(context)", Compiled(@"\bLuiPayloadSerializer\.Json\("), "var serializer = LuiPayloadSerializer.Json(context);"),
        new("GetPayload", Compiled(@"\bGetPayload\b"), "var recipe = hit.GetPayload<Recipe>();"),
        new("TryGetPayload", Compiled(@"\bTryGetPayload\b"), "hit.TryGetPayload(out var recipe)"),
        new("HasPayload", Compiled(@"\bHasPayload\b"), "if (hit.HasPayload) { }"),
        new("AddLuiWarmup", Compiled(@"\bAddLuiWarmup\b"), "services.AddLuiWarmup();"),
        new("LuiWarmupOptions", Compiled(@"\bLuiWarmupOptions\b"), "new LuiWarmupOptions()"),
        // renamed in 0.6.0 without an obsolete step (issue #380, ADR-0085): CorrectedTo and TypoDictionaryNotReady
        new("CorrectedQuery", Compiled(@"\b[Cc]orrectedQuery\b"), "Console.WriteLine(result.CorrectedQuery);"),
        new("CorrectionSkipped", Compiled(@"\b[Cc]orrectionSkipped\b"), "if (result.CorrectionSkipped) { }"),
    ];

    /// <summary>The names that the CHANGELOG has to carry a migration note for — one for every row of the removal table.</summary>
    private static readonly string[] MigrationNotes =
    [
        "ILuiIndex", "ILuiEmbeddedIndex", "ILuiLinkedIndex", "LuiHit", "LuiResult", "LuiEntry", "LuiQuery",
        "LuiTypedIndex", "LuiTypedResult", "LuiTypedHit", "As<T>()", "CreateLinked", "CreateLinked<TPayload>", "LinkedIndex<T>",
        "WithKey", "LuiKey", "LuiKeyKind", "LuiCatalogOptions.PayloadSerializer", "ILuiPayloadSerializer",
        "GetPayload<T>()", "TryGetPayload", "HasPayload", "AddLuiWarmup", "LuiWarmupOptions",
        "WithPayload<TPayload>",
    ];

    [Fact]
    public void No_removed_member_is_named_in_the_documentation_outside_the_changelog_and_the_before_halves()
    {
        var offences = new List<string>();

        foreach (var page in Pages())
        {
            var relative = Path.GetRelativePath(Repository.RootPath, page).Replace('\\', '/');

            foreach (var (number, name) in Offences(Repository.NormalizedText(page)))
            {
                offences.Add($"{relative}:{number}: {name}");
            }
        }

        offences.ShouldBeEmpty(
            "A removed member (the table of #258) is named only in CHANGELOG.md and in the 'before' half of a before / after example — a ```text block whose first line is '// before'. "
            + "Everywhere else a page teaches an API that does not exist. Found: "
            + string.Join("; ", offences));
    }

    [Fact]
    public void Every_pattern_of_the_guard_finds_the_name_it_stands_for()
    {
        // a guard whose pattern matches nothing checks nothing — and a pattern can rot with the code it was written for
        foreach (var removed in Table)
        {
            Offences(removed.Example).Select(offence => offence.Name).Contains(removed.Name, StringComparer.Ordinal)
                .ShouldBeTrue($"the pattern of {removed.Name} finds '{removed.Example}'");
        }
    }

    [Fact]
    public void The_before_half_of_an_example_is_read_and_a_text_block_that_is_not_one_is_not()
    {
        const string before = "```text\n// before (0.3.0)\nvar tags = catalog.Create(\"tags\", index => index.SingleWord());\n```\n";
        Offences(before).ShouldBeEmpty("the before half of a before / after example names the removed member on purpose");

        const string other = "```text\nvar tags = catalog.Create(\"tags\", index => index.SingleWord());\n```\n";
        Offences(other).ShouldNotBeEmpty("a text block that does not say '// before' is not a before half");

        const string after = "```csharp\n// before (0.3.0)\nvar tags = catalog.Create(\"tags\", index => index.SingleWord());\n```\n";
        Offences(after).ShouldNotBeEmpty("the after half is C# — only a text block is a before half");

        Offences("The hit is a `LuiHit` of the key, and `LuiQuery` configures it.").ShouldBeEmpty("a name in backticks and nothing else is the family of the generic type");
        Offences("The hit is a `LuiHit<TKey>`; `LuiHit hit` is gone.").ShouldNotBeEmpty("a span that holds more than the name is a use of the type");
        Offences("`LuiLinkedIndex<TKey>` and `LuiEmbeddedIndex<TKey>` and `LuiPayloadSerializer.Json<T>(context)` are the typed ones.").ShouldBeEmpty("the names of the replacements are not removed names");
    }

    [Fact]
    public void The_changelog_has_a_migration_note_for_every_row_of_the_removal_table()
    {
        var changelog = Repository.NormalizedText(Path.Combine(Repository.RootPath, "CHANGELOG.md"));
        var release = changelog[changelog.IndexOf("## [0.4.0]", StringComparison.Ordinal)..];
        release = release[..release.IndexOf("\n## [0.3.0]", StringComparison.Ordinal)];
        var rows = release[release.IndexOf("Row by row", StringComparison.Ordinal)..];

        var missing = MigrationNotes.Where(name => !rows.Contains(name, StringComparison.Ordinal)).ToArray();

        missing.ShouldBeEmpty("the migration notes of 0.4.0, row by row, name every removed member with its replacement (#263, criterion 4). Missing: " + string.Join(", ", missing));
    }

    [Fact]
    public void The_pages_the_guard_reads_are_the_documentation_and_not_nothing()
    {
        var relative = Pages().Select(page => Path.GetRelativePath(Repository.RootPath, page).Replace('\\', '/')).ToArray();

        relative.Contains("README.md", StringComparer.Ordinal).ShouldBeTrue("README.md is read");
        relative.Contains("docs/api.md", StringComparer.Ordinal).ShouldBeTrue("docs/api.md is read");
        relative.Contains("docs/testing.md", StringComparer.Ordinal).ShouldBeTrue("docs/testing.md is read");
        relative.Contains("docs/tutorial/03-the-payload.md", StringComparer.Ordinal).ShouldBeTrue("docs/tutorial/03-the-payload.md is read");
        relative.Contains("CHANGELOG.md", StringComparer.Ordinal).ShouldBeFalse("the changelog is where the migration notes are");
        relative.Any(page => page.StartsWith(".agents/", StringComparison.Ordinal)).ShouldBeFalse("the local working folder is not part of the repository");
        relative.Any(page => page.StartsWith("docs/adr/", StringComparison.Ordinal)).ShouldBeFalse("the records of the decisions are records");
    }

    /// <summary>The markdown files of the repository that are documentation — every one except the CHANGELOG and the records of the decisions.</summary>
    private static IEnumerable<string> Pages() =>
        Directory.EnumerateFiles(Repository.RootPath, "*.md", SearchOption.AllDirectories)
            .Where(file =>
            {
                var relative = Path.GetRelativePath(Repository.RootPath, file).Replace('\\', '/');
                return !string.Equals(relative, "CHANGELOG.md", StringComparison.Ordinal)
                    && !relative.StartsWith("docs/adr/", StringComparison.Ordinal)
                    && !relative.Split('/').Any(part => SkippedDirectories.Contains(part, StringComparer.Ordinal));
            })
            .OrderBy(file => file, StringComparer.Ordinal);

    /// <summary>
    /// The removed names a page names — the line and the name — outside its before halves. A fenced block is code;
    /// everything else is prose, and a name in backticks alone is the family of a generic type.
    /// </summary>
    private static IEnumerable<(int Line, string Name)> Offences(string markdown)
    {
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var fenced = false;
        var beforeHalf = false;
        var checkFirstLine = false;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];

            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                if (fenced)
                {
                    fenced = false;
                    beforeHalf = false;
                }
                else
                {
                    fenced = true;
                    beforeHalf = false;
                    checkFirstLine = string.Equals(line[3..].Trim(), "text", StringComparison.Ordinal);
                }

                continue;
            }

            if (fenced && checkFirstLine && line.Trim().Length > 0)
            {
                checkFirstLine = false;
                beforeHalf = BeforeMarker().IsMatch(line);
            }

            if (beforeHalf)
            {
                continue;
            }

            var text = fenced ? line : FamilyName().Replace(line, string.Empty);

            foreach (var removed in Table)
            {
                if (removed.Pattern.IsMatch(text))
                {
                    yield return (i + 1, removed.Name);
                }
            }
        }
    }
}
