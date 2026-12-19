using System.Text;
using System.Xml.Linq;

namespace Nordmann.LUI.Testing;

/// <summary>
/// Finds the repository on disk. The architecture rules read the *source* —
/// a rule that reads a hand-written list proves nothing about the tree.
/// </summary>
public static class Repository
{
    private static readonly Lazy<DirectoryInfo> Root = new(FindRoot);

    public static DirectoryInfo RootDirectory => Root.Value;

    public static string RootPath => RootDirectory.FullName;

    public static string SourceDirectory => Path.Combine(RootPath, "src");

    public static string LibraryDirectory => Path.Combine(SourceDirectory, "Nordmann.LUI");

    /// <summary>The sample application (PR-011, ADR-0027): the ASP.NET Core project, and the static client it serves.</summary>
    public static string SampleDirectory => Path.Combine(RootPath, "samples", "Lui.Sample");

    /// <summary>The root of the sample's static files — the page, its stylesheets and its ES modules.</summary>
    public static string SampleWebRoot => Path.Combine(SampleDirectory, "wwwroot");

    /// <summary>The second package: LUI in a .NET host (ADR-0018).</summary>
    public static string HostingDirectory => Path.Combine(SourceDirectory, "Nordmann.LUI.Hosting");

    /// <summary>The directories of the two packages, whose sources share the root namespace <c>Nordmann.LUI</c>.</summary>
    public static IReadOnlyList<string> PackageDirectories => [LibraryDirectory, HostingDirectory];

    /// <summary>
    /// The local working folder (ADR-0087): git ignores it, and what it holds — a copy of the standards, the notes of a
    /// session — is not part of the repository. A rule that walks the tree does not read it.
    /// </summary>
    public const string LocalFolder = ".agents";

    /// <summary>The records of the decisions (ADR-0087): dated records that keep the words they were written with.</summary>
    public static string DecisionsDirectory => Path.Combine(RootPath, "docs", "adr");

    /// <summary>
    /// Whether a path lies in the local working folder at the root of the repository. Only the root one is local: git
    /// ignores a folder of that name at any depth, and none other exists.
    /// </summary>
    public static bool IsInLocalFolder(string path) =>
        string.Equals(
            Path.GetRelativePath(RootPath, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)[0],
            LocalFolder,
            StringComparison.Ordinal);

    /// <summary>Whether a path lies among the records of the decisions.</summary>
    public static bool IsDecisionRecord(string path) =>
        Path.GetFullPath(path).StartsWith(DecisionsDirectory + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>All project files, excluding build output and the local working folder.</summary>
    public static IReadOnlyList<string> ProjectFiles() =>
        Directory
            .EnumerateFiles(RootPath, "*.csproj", SearchOption.AllDirectories)
            .Where(path => !IsInLocalFolder(path))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();

    /// <summary>
    /// Whether a project file is a test project: it says <c>&lt;IsTestProject&gt;true&lt;/IsTestProject&gt;</c>, or it
    /// references <c>Microsoft.NET.Test.Sdk</c> — the SDK sets the property itself, so a project that does not write it
    /// down is a test project all the same (review of pull request 90, M1).
    /// </summary>
    public static bool IsTestProject(string projectFile)
    {
        var project = LoadXml(projectFile);

        return Elements(project, "IsTestProject")
                   .Any(element => string.Equals(element.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase))
               || Elements(project, "PackageReference")
                   .Any(reference => string.Equals(reference.Attribute("Include")?.Value, "Microsoft.NET.Test.Sdk", StringComparison.Ordinal));
    }

    /// <summary>All C# sources below a directory, excluding build output.</summary>
    public static IReadOnlyList<string> SourceFiles(string rootDirectory) =>
        Directory
            .EnumerateFiles(rootDirectory, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();

    public static XDocument LoadXml(string path) => XDocument.Load(path);

    /// <summary>
    /// All descendant elements with the given local name, regardless of the
    /// XML namespace. MSBuild files live in the MSBuild namespace, so matching
    /// on the plain name would silently find nothing.
    /// </summary>
    public static IEnumerable<XElement> Elements(XDocument document, string localName) =>
        document.Descendants().Where(element => string.Equals(element.Name.LocalName, localName, StringComparison.Ordinal));

    /// <summary>The namespace declared by a C# file, or null when it declares none.</summary>
    public static string? DeclaredNamespace(string sourceFile)
    {
        using var reader = new StreamReader(sourceFile);
        var content = reader.ReadToEnd();

        // A file-scoped or block namespace declaration always starts a line in
        // this codebase; a match inside a comment or string does not.
        foreach (var line in content.Split('\n'))
        {
            var trimmed = line.TrimStart();
            if (!trimmed.StartsWith("namespace ", StringComparison.Ordinal))
            {
                continue;
            }

            var rest = trimmed["namespace ".Length..].Trim();
            var end = rest.IndexOfAny([';', '{', ' ']);
            var ns = end < 0 ? rest : rest[..end];
            return ns.Length == 0 ? null : ns;
        }

        return null;
    }

    private static DirectoryInfo FindRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);

        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "Directory.Build.props"))
                && Directory.Exists(Path.Combine(current.FullName, "src")))
            {
                return current;
            }

            current = current.Parent;
        }

        throw new InvalidOperationException(
            "Could not locate the repository root (a directory with Directory.Build.props and src/).");
    }

    /// <summary>
    /// The text of a file <b>as the repository has it</b>: the line endings of the checkout are
    /// normalised back to LF. A runner that checks the tree out with CRLF (Windows) changes the
    /// file without changing its content — and a guard that compares the content must not fail on
    /// the platform and call it a difference.
    /// </summary>
    public static string NormalizedText(string path) =>
        File.ReadAllText(path).Replace("\r\n", "\n", StringComparison.Ordinal);

    /// <summary>
    /// The bytes of a file as the repository has them — the line endings normalised back to LF.
    /// The hash of a vendored file is taken over these bytes: the hash in the provenance names the
    /// file of the repository, not the file of the runner.
    /// </summary>
    public static byte[] NormalizedBytes(string path) =>
        new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(NormalizedText(path));
}
