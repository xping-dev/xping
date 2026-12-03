// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.RegularExpressions;

namespace Xping.Spikes.RoslynPerf;

/// <summary>
/// What one project imports for every file: <c>global using</c> lines in its <c>.cs</c> files, and
/// <c>&lt;Using&gt;</c> items in its csproj and the <c>Directory.Build.*</c> files above it, read as text
/// (no MSBuild evaluation: imports from elsewhere, such as <c>eng/*.props</c>, aren't followed).
/// </summary>
internal sealed class Project
{
    public HashSet<string> GlobalNamespaces { get; } = new(StringComparer.Ordinal);
    public HashSet<string> GlobalStatics { get; } = new(StringComparer.Ordinal);
    public HashSet<string> MsBuildNamespaces { get; } = new(StringComparer.Ordinal);
    public HashSet<string> MsBuildStatics { get; } = new(StringComparer.Ordinal);
}

/// <summary>The repo's projects, by directory. A file belongs to the nearest directory above it holding a csproj.</summary>
internal sealed partial class Projects
{
    private readonly Dictionary<string, Project> _byDirectory = new(StringComparer.Ordinal);

    [GeneratedRegex("""<Using\s+Include\s*=\s*"([^"]+)"([^>]*)>""", RegexOptions.CultureInvariant)]
    private static partial Regex UsingItem();

    public int Count => _byDirectory.Count;
    public int WithGlobalUsings => _byDirectory.Values.Count(p => p.GlobalNamespaces.Count + p.GlobalStatics.Count > 0);
    public int WithMsBuildUsings => _byDirectory.Values.Count(p => p.MsBuildNamespaces.Count + p.MsBuildStatics.Count > 0);

    public static Projects Load(string repo)
    {
        Projects projects = new();
        List<string> csprojs = [.. Git.Run(repo, "ls-files", "-z", "--", "*.csproj").Split('\0', StringSplitOptions.RemoveEmptyEntries)];
        foreach (string csproj in csprojs)
        {
            string dir = Directory(csproj);
            if (!projects._byDirectory.TryGetValue(dir, out Project? project))
                projects._byDirectory[dir] = project = new Project();
            foreach (string file in BuildFiles(repo, csproj))
                ReadUsingItems(File.ReadAllText(file), project);
        }

        // Files with no csproj above them (or above a project the checkout lacks) share the root bucket.
        if (!projects._byDirectory.ContainsKey(string.Empty))
            projects._byDirectory[string.Empty] = new Project();

        // path:line, e.g. "tests/A/GlobalUsings.cs:global using Xunit;". Not anchored: a file may start with a BOM.
        foreach (string line in Git.Run(repo, "grep", "-E", "global[[:space:]]+using[[:space:]]", "--", "*.cs").Split('\n'))
        {
            int colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon < 0)
                continue;
            string rest = line[(colon + 1)..].Trim().TrimStart('\uFEFF');
            if (!rest.StartsWith("global ", StringComparison.Ordinal))
                continue;
            Project project = projects.Of(line[..colon]);
            rest = rest["global".Length..].TrimStart()["using".Length..].Trim().TrimEnd(';').Trim().Replace("global::", string.Empty, StringComparison.Ordinal);
            if (rest.Length == 0 || rest.Contains('=', StringComparison.Ordinal))
                continue;
            if (rest.StartsWith("static ", StringComparison.Ordinal))
                project.GlobalStatics.Add(rest["static ".Length..].Trim());
            else
                project.GlobalNamespaces.Add(rest);
        }

        return projects;
    }

    public Project Of(string path)
    {
        for (string dir = Directory(path); ; dir = Directory(dir))
        {
            if (_byDirectory.TryGetValue(dir, out Project? project))
                return project;
            if (dir.Length == 0)
                return _byDirectory[string.Empty];
        }
    }

    private static string Directory(string path)
    {
        int slash = path.LastIndexOf('/');
        return slash < 0 ? string.Empty : path[..slash];
    }

    /// <summary>The csproj, then every Directory.Build.props/targets from its folder up to the root.</summary>
    private static IEnumerable<string> BuildFiles(string repo, string csproj)
    {
        yield return Path.Combine(repo, csproj);
        string dir = Directory(csproj);
        while (true)
        {
            foreach (string name in new[] { "Directory.Build.props", "Directory.Build.targets" })
            {
                string candidate = Path.Combine(repo, dir, name);
                if (File.Exists(candidate))
                    yield return candidate;
            }

            if (dir.Length == 0)
                yield break;
            dir = Directory(dir);
        }
    }

    private static void ReadUsingItems(string text, Project project)
    {
        // MSTest.Sdk imports MSTest's namespace implicitly.
        if (text.Contains("Sdk=\"MSTest.Sdk", StringComparison.Ordinal))
            project.MsBuildNamespaces.Add("Microsoft.VisualStudio.TestTools.UnitTesting");

        foreach (Match m in UsingItem().Matches(text))
        {
            string attributes = m.Groups[2].Value;
            if (attributes.Contains("Alias", StringComparison.Ordinal))
                continue;
            if (attributes.Contains("Static=\"true\"", StringComparison.OrdinalIgnoreCase))
                project.MsBuildStatics.Add(m.Groups[1].Value);
            else
                project.MsBuildNamespaces.Add(m.Groups[1].Value);
        }
    }
}
