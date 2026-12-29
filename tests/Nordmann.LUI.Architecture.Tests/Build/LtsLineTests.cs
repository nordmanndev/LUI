using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Nordmann.LUI.Testing;
using Shouldly;

namespace Nordmann.LUI.Architecture.Tests.Build;

/// <summary>
/// The repository stays on the long-term-support line of .NET 10 (issue #223, the owner's decision of 2026-11-17): the
/// target framework is <c>net10.0</c>, the SDK pin stays in the 10.0.4xx band, the packages of Microsoft stay on their
/// 10.x line — and Dependabot does not propose what the rule forbids. A pull request of .NET 11 would change the substrate
/// (Microsoft.Data.Sqlite 11 brings another SQLite engine), so it is a decision of its own and not an update of the week.
/// </summary>
public sealed class LtsLineTests
{
    private static string Root => Repository.RootPath;

    [Fact]
    public void Every_project_targets_net10()
    {
        var projects = Directory.EnumerateFiles(Root, "*.csproj", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path) && !Repository.IsInLocalFolder(path))
            .Append(Path.Combine(Root, "Directory.Build.props"));

        foreach (var project in projects)
        {
            foreach (var framework in XDocument.Load(project).Descendants().Where(e => e.Name.LocalName is "TargetFramework" or "TargetFrameworks"))
            {
                framework.Value.ShouldBe("net10.0", $"{Path.GetRelativePath(Root, project)} stays on the LTS (issue #223)");
            }
        }
    }

    [Fact]
    public void The_sdk_pin_stays_in_the_band_of_10_0_4xx()
    {
        using var global = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "global.json")));
        var sdk = global.RootElement.GetProperty("sdk");

        (sdk.GetProperty("version").GetString() ?? string.Empty).ShouldMatch(@"^10\.0\.4\d\d$", "the SDK of the LTS, the band the CI resolves");
        sdk.GetProperty("rollForward").GetString().ShouldBe("latestPatch", "a newer patch of the band, never a newer band");
    }

    [Fact]
    public void The_packages_of_microsoft_stay_on_their_10_line()
    {
        // Two packages of Microsoft have versions of their own and are not on the line of .NET: the test SDK (18.x), and the
        // analyzer of the public API, whose versions are the ones of the compiler (5.x; ADR-0089).
        string[] ownLine = ["Microsoft.NET.Test.Sdk", "Microsoft.CodeAnalysis.PublicApiAnalyzers"];
        var versions = XDocument.Load(Path.Combine(Root, "Directory.Packages.props")).Descendants()
            .Where(e => string.Equals(e.Name.LocalName, "PackageVersion", StringComparison.Ordinal))
            .Select(e => (Name: (string)e.Attribute("Include")!, Version: (string)e.Attribute("Version")!))
            .Where(p => p.Name.StartsWith("Microsoft.", StringComparison.Ordinal) && !ownLine.Contains(p.Name, StringComparer.Ordinal))
            .ToList();

        versions.ShouldNotBeEmpty();
        foreach (var (name, version) in versions)
        {
            version.ShouldStartWith("10.", Case.Sensitive, $"{name} stays on the line of .NET 10 (issue #223)");
        }
    }

    [Fact]
    public void The_runtime_family_moves_together()
    {
        // the central package management pins them all, and one of them alone fails with NU1109 (issue #223, PR #209/#210)
        var family = RuntimeFamily();

        family.Count.ShouldBeGreaterThan(1);
        family.Select(p => p.Version).Distinct(StringComparer.Ordinal).ShouldHaveSingleItem("the runtime family has one version");
    }

    [Fact]
    public void Dependabot_moves_the_runtime_family_in_one_pull_request()
    {
        // a member of the family outside the group comes in a pull request of its own, and the test above keeps it red (issue #415);
        // the group is the first, because a package goes to the first group that names it, and it has no key that narrows it
        var section = Section("nuget");
        Regex.Count(section, "^    groups:", RegexOptions.Multiline, TimeSpan.FromSeconds(1)).ShouldBe(1, "a second key would replace the first");
        var group = Regex.Match(
            section,
            @"^    groups:\n(?:      #.*\n)*      runtime:\n        patterns:\n(?<in>(?:          - '.*'\n)+)        exclude-patterns:\n(?<out>(?:          - '.*'\n)+)(?!        )",
            RegexOptions.Multiline | RegexOptions.ExplicitCapture,
            TimeSpan.FromSeconds(1));
        group.Success.ShouldBeTrue("the first group of the section nuget is runtime, with patterns and exclude-patterns only");

        foreach (var (name, _) in RuntimeFamily())
        {
            Names(group.Groups["in"].Value, name).ShouldBeTrue($"{name} is in the group runtime");
            Names(group.Groups["out"].Value, name).ShouldBeFalse($"{name} is not excluded from the group runtime");
        }

        Names(group.Groups["in"].Value, "Microsoft.SourceLink.GitHub").ShouldBeTrue("it asks for System.IO.Hashing, a member of the family");
        Names(group.Groups["out"].Value, "Microsoft.Extensions.TimeProvider.Testing").ShouldBeTrue("it has versions of its own");
        section[(group.Index + group.Length)..].ShouldContain("          - 'Microsoft.Extensions.TimeProvider.Testing'\n", Case.Sensitive, "it moves with the tools of the tests");
    }

    [Theory]
    [InlineData("Microsoft.Data.Sqlite*")]
    [InlineData("Microsoft.Extensions.*")]
    [InlineData("Microsoft.SourceLink.*")]
    [InlineData("System.IO.Hashing")]
    public void Dependabot_proposes_no_new_major_of_the_line_of_dotnet(string package)
    {
        // the rule stands in the ignore list of the section itself: four spaces for "ignore:", six for the item, eight
        // for its keys — a rule moved under groups or commit-message is not read by Dependabot as an ignore rule
        var pattern = @"^    ignore:\n(?:      - .*\n(?:        .*\n)*)*?      - dependency-name: '" + Regex.Escape(package)
            + @"'\n        update-types: \['version-update:semver-major'\]$";
        Regex.IsMatch(Section("nuget"), pattern, RegexOptions.Multiline, TimeSpan.FromSeconds(1))
            .ShouldBeTrue($"{package} moves inside its major only (issue #223)");
    }

    [Fact]
    public void Dependabot_proposes_no_new_band_of_the_sdk()
    {
        const string pattern = @"^    ignore:\n      - dependency-name: '\*'\n        versions: \['>= 10\.0\.500'\]$";
        Regex.IsMatch(Section("dotnet-sdk"), pattern, RegexOptions.Multiline, TimeSpan.FromSeconds(1))
            .ShouldBeTrue("the SDK moves inside the band of 10.0.4xx only (issue #223)");
    }

    [Fact]
    public void The_sections_of_dependabot_have_one_ignore_list()
    {
        // a second "ignore:" of a section replaces the first one in YAML — the rules above would be gone
        foreach (var ecosystem in new[] { "nuget", "dotnet-sdk" })
        {
            Regex.Count(Section(ecosystem), "^    ignore:", RegexOptions.Multiline, TimeSpan.FromSeconds(1))
                .ShouldBe(1, $"the section {ecosystem} has one ignore list");
        }
    }

    /// <summary>The packages of the runtime of .NET that have one version, as Directory.Packages.props pins them.</summary>
    private static List<(string Name, string Version)> RuntimeFamily() =>
        XDocument.Load(Path.Combine(Root, "Directory.Packages.props")).Descendants()
            .Where(e => string.Equals(e.Name.LocalName, "PackageVersion", StringComparison.Ordinal))
            .Select(e => (Name: (string)e.Attribute("Include")!, Version: (string)e.Attribute("Version")!))
            .Where(p => string.Equals(p.Name, "Microsoft.Data.Sqlite", StringComparison.Ordinal)
                || string.Equals(p.Name, "System.IO.Hashing", StringComparison.Ordinal)
                || (p.Name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal)
                    && !string.Equals(p.Name, "Microsoft.Extensions.TimeProvider.Testing", StringComparison.Ordinal)))
            .ToList();

    /// <summary>Whether a list of patterns of Dependabot names a package; a <c>*</c> stands for any characters.</summary>
    private static bool Names(string patterns, string package) =>
        patterns.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim()[2..].Trim('\''))
            .Any(pattern => Regex.IsMatch(
                package,
                "^" + Regex.Escape(pattern).Replace("\\*", ".*", StringComparison.Ordinal) + "$",
                RegexOptions.IgnoreCase,
                TimeSpan.FromSeconds(1)));

    private static string Section(string ecosystem)
    {
        var text = File.ReadAllText(Path.Combine(Root, ".github", "dependabot.yml")).Replace("\r\n", "\n", StringComparison.Ordinal);
        var start = text.IndexOf("  - package-ecosystem: " + ecosystem + "\n", StringComparison.Ordinal);
        if (start < 0)
        {
            throw new ShouldAssertException($"dependabot.yml has no section for {ecosystem}");
        }

        var end = text.IndexOf("\n  - package-ecosystem:", start + 1, StringComparison.Ordinal);
        return end < 0 ? text[start..] : text[start..(end + 1)];
    }

    private static bool IsBuildOutput(string path) =>
        Path.GetRelativePath(Root, path).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj" or "node_modules" or "artifacts");
}
