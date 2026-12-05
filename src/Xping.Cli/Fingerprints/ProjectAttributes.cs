// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Facts;
using Xping.Core.Git;

namespace Xping.Cli.Fingerprints;

/// <summary>What a project declares (Spec 042 §7.2).</summary>
/// <param name="Accepted">Every distinct accepted (namespace, name), ordinal; exactly one is the project attribute.</param>
/// <param name="XpingTypeDeclared">
/// Whether a project file declares <c>Xping.TestFingerprintAttribute</c> or <c>Xping.TestFingerprint</c>
/// that wasn't accepted (§7.3 <c>typeExists</c>).
/// </param>
internal sealed record ProjectDeclarations(IReadOnlyList<AttributeClass> Accepted, bool XpingTypeDeclared)
{
    /// <summary>The project attribute: the one accepted class, or null.</summary>
    public AttributeClass? Attribute => Accepted.Count == 1 ? Accepted[0] : null;
}

/// <summary>Finds each project's fingerprint attribute class (Spec 042 §7.2).</summary>
internal static class ProjectAttributes
{
    private const string Pattern = "(TestFingerprint|XpingFingerprint)(Attribute)?";

    /// <summary>
    /// One <c>git grep</c> over the <c>.cs</c> files of the projects' directories picks the candidates;
    /// each that belongs to one of <paramref name="projects"/> (not to a nested project) is parsed with
    /// <paramref name="writer"/>.
    /// </summary>
    /// <param name="git">Runs git.</param>
    /// <param name="repoRoot">The repository's top-level folder.</param>
    /// <param name="projects">The projects of the files in scope.</param>
    /// <param name="map">Tells which project a candidate belongs to.</param>
    /// <param name="writer">The C# writer.</param>
    /// <param name="cancellationToken">Kills git and stops the parse.</param>
    /// <returns>Each project's declarations.</returns>
    /// <exception cref="InvalidOperationException">git can't be run or failed.</exception>
    public static IReadOnlyDictionary<Project, ProjectDeclarations> Find(
        GitRunner git,
        string repoRoot,
        IReadOnlyCollection<Project> projects,
        ProjectMap map,
        IFingerprintWriter writer,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(projects);
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(writer);

        Dictionary<Project, List<AttributeClass>> classes = projects.ToDictionary(p => p, _ => new List<AttributeClass>());
        if (projects.Count == 0)
            return new Dictionary<Project, ProjectDeclarations>();

        Dictionary<string, Project> byDirectory = projects.ToDictionary(p => p.Directory, StringComparer.Ordinal);
        foreach (string path in Candidates(git, repoRoot, projects, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (map.OwnerDirectory(path) is not { } owner || !byDirectory.TryGetValue(owner, out Project? project))
                continue;

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(Path.Combine(repoRoot, path));
            }
            catch (IOException)
            {
                continue;
            }
            catch (UnauthorizedAccessException)
            {
                continue;
            }

            classes[project].AddRange(writer.FindAttributeClasses(path, SourceText.Decode(bytes).Text, cancellationToken));
        }

        return classes.ToDictionary(
            entry => entry.Key,
            entry => new ProjectDeclarations(
                [.. entry.Value
                    .Where(c => c.Accepted)
                    .DistinctBy(c => (c.Namespace, c.Name))
                    .OrderBy(c => c.Namespace ?? string.Empty, StringComparer.Ordinal)
                    .ThenBy(c => c.Name, StringComparer.Ordinal)],
                entry.Value.Exists(c => !c.Accepted && c.Namespace == "Xping" && c.Name is "TestFingerprintAttribute" or "TestFingerprint")));
    }

    // git's exit 1 means no file matched, not an error.
    private static IEnumerable<string> Candidates(
        GitRunner git, string repoRoot, IReadOnlyCollection<Project> projects, CancellationToken cancellationToken)
    {
        List<string> args = ["grep", "--untracked", "-l", "-z", "-I", "-E", "-e", Pattern, "--"];
        args.AddRange(projects
            .Select(p => p.Directory.Length == 0 ? ":(glob)**/*.cs" : ":(glob)" + p.Directory + "/**/*.cs")
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal));

        GitResult result;
        try
        {
            result = git.Run(repoRoot, args, cancellationToken);
        }
        catch (GitException ex)
        {
            throw new InvalidOperationException($"git grep can't be run: {ex.Message}", ex);
        }

        if (result.ExitCode == 1)
            return [];
        if (!result.Succeeded)
            throw new InvalidOperationException($"git grep failed with exit code {result.ExitCode}: {result.Error.Trim()}");

        return Encoding.UTF8.GetString(result.Output.Span)
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Order(StringComparer.Ordinal);
    }
}
