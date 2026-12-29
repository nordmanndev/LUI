using System.Text.RegularExpressions;
using Nordmann.LUI.Testing;
using Shouldly;

namespace Nordmann.LUI.Architecture.Tests.Documentation;

/// <summary>
/// The map of the tests (<c>docs/testing.md</c>) says for every folder of tests what its tests prove. A map that rots
/// is worse than no map — it sends the reader to a folder that no longer holds the rule.
/// <para>
/// So the map is a guard, not a document. This test reads the map and the tree and fails when they disagree:
/// </para>
/// <list type="bullet">
/// <item>a folder that holds a test file and is not listed in the map</item>
/// <item>a row of the map that names a folder that holds no test file</item>
/// <item>a row whose layer does not match the project the folder lives in</item>
/// <item>a test project the map has no layer for</item>
/// <item>a test file whose class has no comment that says what it proves</item>
/// <item>a unit test that opens a database</item>
/// </list>
/// <para>
/// The unit of the map is the <b>folder</b> (issue #452): a folder is a subject (ADR-0049), and a row per file made the
/// map a page nobody read. What a single file proves is the comment of its class — a file holds one test class, and the
/// comment is where a reader of the file looks. The guard holds that it is there.
/// </para>
/// </summary>
public sealed class TestLandscapeTests
{
    private const string Map = "docs/testing.md";

    /// <summary>
    /// The layer of each test project — by its directory, relative to the root. The tests of the sample sit beside the
    /// sample, not among the tests of the library (issue #76). The list names the layers; which test projects there are is
    /// read from the tree, and a test project this list does not know fails the build (issue #89).
    /// </summary>
    private static readonly (string Project, string Layer)[] Layers =
    [
        ("tests/Nordmann.LUI.Unit.Tests", "Unit"),
        ("tests/Nordmann.LUI.Integration.Tests", "Integration"),
        ("tests/Nordmann.LUI.Architecture.Tests", "Architecture"),
        ("tests/Nordmann.LUI.Performance.Tests", "Performance"),
        ("samples/Lui.Sample.Tests", "Sample")
    ];

    /// <summary>
    /// The attributes that make a file a test file — in any form: <c>[Fact]</c>, <c>[Fact(Skip = …)]</c>,
    /// <c>[Theory, InlineData(…)]</c>, <c>[InlineData(…), Theory]</c>. A plain string search for <c>[Fact]</c> let a file
    /// whose only test is skipped out of the map (review of PR #25, finding 4). The measurement layer has its own
    /// attributes — the measurements are facts of their own layer (ADR-0058). The probe of the measured window has
    /// one as well: a file whose only test is armed by a gate is a test file too (issue #134).
    /// </summary>
    private static readonly Regex TestAttribute = new(
        @"[\[,]\s*(Fact|Theory|FullWordListFact|ProbeFact)\s*[\](,]",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        TimeSpan.FromSeconds(1));

    /// <summary>
    /// The comment of a test class: a summary that ends right above the class — more lines of <c>///</c> and attributes
    /// may stand between them. A summary above a method or a field is not the one of the class, and the class is the
    /// one that carries the name of the file: a commented helper beside it — a JSON context, a probe — says nothing
    /// about the tests (review of pull request 460).
    /// </summary>
    private static readonly Regex ClassComment = new(
        @"</summary>\s*(?:///[^\n]*\s*)*(?:\[[^\n]*\]\s*)*public\s+(?:sealed\s+|static\s+|abstract\s+|partial\s+)*class\s+(?<name>\w+)",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        TimeSpan.FromSeconds(1));

    /// <summary>A string literal: a unit test may name a package (the identity of the package does), not use it.</summary>
    private static readonly Regex StringLiteral = new(
        @"""(?:[^""\\]|\\.)*""",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        TimeSpan.FromSeconds(1));

    /// <summary>
    /// What a unit test must not name: a database — the catalog, the test database of the infrastructure, or SQLite
    /// itself. The infrastructure may be named (the rules of the budget live there, ADR-0058), but a unit test opens no
    /// database: it belongs in Nordmann.LUI.Integration.Tests (docs/testing.md).
    /// </summary>
    private static readonly Regex Database = new(
        @"\b(LuiCatalog|TestDatabase|Sqlite[A-Za-z]*|Microsoft\.Data\.Sqlite)\b",
        RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture,
        TimeSpan.FromSeconds(1));

    [Fact]
    public void Every_folder_that_holds_a_test_is_listed_in_the_map()
    {
        var listed = ListedRows().Select(row => row.Folder).ToHashSet(StringComparer.Ordinal);

        var missing = TestFiles()
            .Select(file => file.Folder)
            .Distinct(StringComparer.Ordinal)
            .Where(folder => !listed.Contains(folder))
            .OrderBy(folder => folder, StringComparer.Ordinal)
            .ToArray();

        missing.ShouldBeEmpty(
            $"Every folder that holds a test belongs in the map ({Map}). A folder that is not listed is a subject nobody can find.");
    }

    [Fact]
    public void Every_folder_the_map_lists_holds_a_test()
    {
        var known = TestFiles().Select(file => file.Folder).ToHashSet(StringComparer.Ordinal);

        var unknown = ListedRows()
            .Select(row => row.Folder)
            .Where(folder => !known.Contains(folder))
            .OrderBy(folder => folder, StringComparer.Ordinal)
            .ToArray();

        unknown.ShouldBeEmpty($"Every folder the map names ({Map}) is in the tree and holds a test file.");
    }

    [Fact]
    public void Every_folder_the_map_lists_sits_in_the_layer_the_map_names()
    {
        // the project of the link, and the layer of the row: the link alone let a row of the sample say "Integration" (issue #89)
        var wrong = ListedRows()
            .Where(row => !string.Equals(row.Layer, LayerOf(row.Project), StringComparison.Ordinal))
            .Select(row => $"{row.Folder}: the map says {row.Layer}, the project {row.Project} is the layer {LayerOf(row.Project)}")
            .OrderBy(text => text, StringComparer.Ordinal)
            .ToArray();

        wrong.ShouldBeEmpty($"Every folder sits in the layer the map names ({Map}).");
    }

    [Fact]
    public void Every_test_file_says_in_the_comment_of_its_class_what_it_proves()
    {
        // issue #452: the map has a row per folder, so the sentence on a file lives in the file — above its class
        var silent = TestFiles()
            .Where(file => !ClassComment
                .Matches(File.ReadAllText(Path.Combine(Repository.RootPath, file.Folder, file.File)))
                .Any(match => string.Equals(match.Groups["name"].Value, Path.GetFileNameWithoutExtension(file.File), StringComparison.Ordinal)))
            .Select(file => $"{file.Folder}/{file.File}")
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        silent.ShouldBeEmpty(
            "Every test file says what it proves in a comment (/// <summary>) above the class that carries its name: the map lists folders, not files.");
    }

    [Fact]
    public void Every_test_project_of_the_tree_has_a_layer_of_the_map()
    {
        // issue #89: a test project the list of the layers does not know was invisible to every rule of the map
        var known = Layers.Select(layer => layer.Project).ToHashSet(StringComparer.Ordinal);

        var projects = TestProjects();
        var unknown = projects.Where(project => !known.Contains(project)).ToArray();
        var gone = known.Where(project => !projects.Contains(project, StringComparer.Ordinal)).OrderBy(project => project, StringComparer.Ordinal).ToArray();

        unknown.ShouldBeEmpty($"Every test project has a layer of the map ({Map}): a new one is a new row of the list of the layers.");
        gone.ShouldBeEmpty("Every layer of the list names a test project of the tree.");
    }

    [Fact]
    public void The_map_names_every_layer_of_the_pyramid()
    {
        var listed = ListedRows();

        var layers = Layers.Select(layer => layer.Layer).ToHashSet(StringComparer.Ordinal);

        var missing = layers
            .Where(layer => !listed.Any(row => string.Equals(row.Layer, layer, StringComparison.Ordinal)))
            .OrderBy(layer => layer, StringComparer.Ordinal)
            .ToArray();

        missing.ShouldBeEmpty($"Every layer of the pyramid has tests in the map ({Map}).");
    }

    [Fact]
    public void The_map_lists_no_folder_twice()
    {
        var listed = ListedRows();

        var doubled = listed
            .GroupBy(row => row.Folder, StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();

        doubled.ShouldBeEmpty($"Every folder is listed once in the map ({Map}).");
    }

    [Fact]
    public void The_unit_layer_opens_no_database()
    {
        // ADR-0019: the unit layer is the rules on their own. Microsoft.Data.Sqlite reaches it through the core anyway,
        // so the project file alone does not keep a unit test from opening a catalog: its source is read too.
        // The shared infrastructure may be named — the rules of the budget live there (ADR-0058) — but a unit test that
        // opens a database is caught by the name of the database it opens.
        var directory = Path.Combine(Repository.RootPath, "tests", "Nordmann.LUI.Unit.Tests");
        var project = Repository.LoadXml(Path.Combine(directory, "Nordmann.LUI.Unit.Tests.csproj"));

        var references = Repository.Elements(project, "PackageReference")
            .Concat(Repository.Elements(project, "ProjectReference"))
            .Select(reference => reference.Attribute("Include")?.Value ?? string.Empty)
            .Where(include => Database.IsMatch(include) || include.Contains("Nordmann.LUI.Hosting", StringComparison.Ordinal))
            .ToArray();

        var lines = Repository.SourceFiles(directory)
            .SelectMany(file => File.ReadLines(file).Select((line, number) => (File: Path.GetFileName(file), Line: line, Number: number + 1)))
            .Where(entry => !entry.Line.TrimStart().StartsWith("//", StringComparison.Ordinal)
                            && Database.IsMatch(StringLiteral.Replace(entry.Line, "\"\"")))
            .Select(entry => $"{entry.File}:{entry.Number}: {entry.Line.Trim()}")
            .ToArray();

        references.ShouldBeEmpty("The unit layer references no database and no infrastructure that opens one.");
        lines.ShouldBeEmpty("A unit test opens no database: it belongs in Nordmann.LUI.Integration.Tests (docs/testing.md).");
    }

    /// <summary>The layer of a test project, by its directory.</summary>
    private static string LayerOf(string project) =>
        Layers.First(layer => string.Equals(layer.Project, project, StringComparison.Ordinal)).Layer;

    /// <summary>
    /// The test projects of the tree, by their directory relative to the root: every project that says
    /// <c>&lt;IsTestProject&gt;true&lt;/IsTestProject&gt;</c>, and every project that references the test SDK — the SDK sets
    /// the property itself, so a project that does not write it down is a test project all the same (review of pull request
    /// 90, M1). Read from the tree; the shared infrastructure says false and references no test SDK.
    /// </summary>
    private static string[] TestProjects() =>
        Repository.ProjectFiles()
            .Where(Repository.IsTestProject)
            .Select(file => Path.GetRelativePath(Repository.RootPath, Path.GetDirectoryName(file)!).Replace('\\', '/'))
            .OrderBy(project => project, StringComparer.Ordinal)
            .ToArray();

    /// <summary>A row of the map: the folder it names, relative to the root, the project it lives in and the layer.</summary>
    private sealed record Row(string Project, string Folder, string Layer);

    /// <summary>
    /// The rows of the map: the lines whose first cell links a folder of a test project and whose second cell names a
    /// layer. The rows of the other tables of the page — the kinds, the lanes, the helpers — link no such folder beside a
    /// layer, and are not rows of the map.
    /// </summary>
    private static List<Row> ListedRows()
    {
        var path = Path.Combine(Repository.RootPath, Map);

        File.Exists(path).ShouldBeTrue($"the map ({Map}) is missing");

        var rows = new List<Row>();

        foreach (var line in File.ReadLines(path))
        {
            var cells = line.Split('|');
            if (cells.Length < 4)
            {
                continue;
            }

            var link = cells[1].Trim();
            var layer = cells[2].Trim();

            if (!Layers.Any(l => string.Equals(l.Layer, layer, StringComparison.Ordinal)))
            {
                continue;
            }

            if (!link.StartsWith("[`", StringComparison.Ordinal))
            {
                continue;
            }

            var open = link.IndexOf("](../", StringComparison.Ordinal);
            if (open < 0)
            {
                continue;
            }

            // the path of the link, relative to the root: <project directory>, or <project directory>/<folder>
            var folder = link[(open + "](../".Length)..link.IndexOf(')', open)].TrimEnd('/');
            var project = Layers
                .Select(entry => entry.Project)
                .FirstOrDefault(directory => string.Equals(folder, directory, StringComparison.Ordinal)
                                             || folder.StartsWith(directory + "/", StringComparison.Ordinal));
            if (project is null)
            {
                continue;
            }

            rows.Add(new Row(project, folder, layer));
        }

        rows.ShouldNotBeEmpty($"the map ({Map}) lists no folder at all — the row reader is broken.");
        return rows;
    }

    /// <summary>
    /// The test files of the tree: their project, their folder relative to the root and their file name. The files are
    /// read from the source — a rule that reads a hand-written list proves nothing about the tree.
    /// </summary>
    private static List<(string Project, string Folder, string File)> TestFiles()
    {
        var files = new List<(string, string, string)>();

        foreach (var (project, _) in Layers)
        {
            var directory = Path.Combine(Repository.RootPath, project);
            Directory.Exists(directory).ShouldBeTrue($"the test project {project} is missing");

            foreach (var path in Repository.SourceFiles(directory))
            {
                var content = File.ReadAllText(path);

                // A file that holds a test: it carries one of the attributes, in any form.
                if (!TestAttribute.IsMatch(content))
                {
                    continue;
                }

                var folder = Path.GetRelativePath(Repository.RootPath, Path.GetDirectoryName(path)!).Replace('\\', '/');
                files.Add((project, folder, Path.GetFileName(path)));
            }
        }

        return files;
    }
}
