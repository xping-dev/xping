// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Xping.Cli.Fingerprints;
using Xping.Cli.Hosting;
using Xping.Core.Facts;
using Xping.Core.Git;
using Xping.Session.Identity;
using Xping.Testing;
using Xping.Testing.Cli;

namespace Xping.Cli.IntegrationTests.Fingerprints;

/// <summary>Runs <c>xping fingerprint add</c> in process against a temp git repo (Spec 042 §14.2).</summary>
internal static class FingerprintAdd
{
    public static readonly string Samples = RepositoryPaths.Combine("samples", "fingerprint-add");

    /// <summary>The sequential generator's n-th value (1-based), as §14.1 gives it.</summary>
    public static string Value(int n) =>
        "00000000-0000-4000-8000-" + n.ToString("D12", CultureInfo.InvariantCulture);

    /// <summary>Runs the command in <paramref name="directory"/> (default: the repo root) with sequential values.</summary>
    public static (int ExitCode, string Output, string Error) Run(
        TempGitRepo repo,
        IReadOnlyList<string> args,
        string? directory = null,
        Func<FingerprintServices, FingerprintServices>? services = null,
        CancelKeyHandler? cancelKeys = null)
    {
        FingerprintServices fingerprints = new(FingerprintServices.Default.Writers, new SequentialGenerator());
        fingerprints = services?.Invoke(fingerprints) ?? fingerprints;
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = TestCli.Run(["fingerprint", "add", .. args], output, error, cancelKeys: cancelKeys, configureServices: s =>
        {
            s.AddSingleton<IWorkspace>(new GitWorkspace(new GitRunner(), directory ?? repo.Root));
            s.AddSingleton(fingerprints);
        });
        return (exitCode, output.ToString().ReplaceLineEndings("\n"), error.ToString().ReplaceLineEndings("\n"));
    }

    /// <summary>Copies a case's <paramref name="tree"/> into a new repo and commits it.</summary>
    public static TempGitRepo Repo(string name, string tree = "before")
    {
        TempGitRepo repo = TempGitRepo.Init();
        CopyTree(Path.Combine(Samples, name, tree), repo.Root);
        repo.Commit(tree);
        return repo;
    }

    /// <summary>The case's arguments (args.txt).</summary>
    public static string[] Arguments(string name) =>
        File.ReadAllText(Path.Combine(Samples, name, "args.txt"))
            .Split((char[])[' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Every file of a tree but git's own, repo-relative with <c>/</c>, ordinal.</summary>
    public static IReadOnlyList<string> Files(string root) =>
        [.. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(f => !f.StartsWith(".git/", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];

    public static void CopyTree(string from, string to)
    {
        foreach (string file in Files(from))
        {
            string target = Path.Combine(to, file);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(Path.Combine(from, file), target, overwrite: true);
        }
    }

    /// <summary>Gives 00000000-0000-4000-8000-000000000001, …002, … in draw order.</summary>
    private sealed class SequentialGenerator : IFingerprintGenerator
    {
        private int _next;

        public string NewFingerprint() => Value(Interlocked.Increment(ref _next));
    }
}

/// <summary>
/// A writer that drops the last of two or more markers from <see cref="Apply"/>'s text: verification
/// must catch it. (Dropping the only one would give back the old text: see <see cref="UnchangedWriter"/>.)
/// </summary>
/// <param name="inner">The real writer.</param>
internal sealed class DroppingWriter(IFingerprintWriter inner) : IFingerprintWriter
{
    public IReadOnlyList<string> Languages => inner.Languages;

    public IReadOnlyList<AttributeClass> FindAttributeClasses(string path, string text, CancellationToken cancellationToken) =>
        inner.FindAttributeClasses(path, text, cancellationToken);

    public FingerprintPlan Plan(string path, string text, AttributeClass? projectAttribute, CancellationToken cancellationToken) =>
        inner.Plan(path, text, projectAttribute, cancellationToken);

    public string Apply(FingerprintPlan plan, IReadOnlyList<string> values)
    {
        string text = inner.Apply(plan, values);
        if (values.Count < 2)
            return text;

        int at = text.IndexOf(values[^1], StringComparison.Ordinal);
        int start = text.LastIndexOf('\n', at) + 1;
        int end = text.IndexOf('\n', at) + 1;
        return text.Remove(start, end - start);
    }
}

/// <summary>A writer whose <see cref="Apply"/> gives back the old text: verification must catch it.</summary>
/// <param name="inner">The real writer.</param>
internal sealed class UnchangedWriter(IFingerprintWriter inner) : IFingerprintWriter
{
    public IReadOnlyList<string> Languages => inner.Languages;

    public IReadOnlyList<AttributeClass> FindAttributeClasses(string path, string text, CancellationToken cancellationToken) =>
        inner.FindAttributeClasses(path, text, cancellationToken);

    public FingerprintPlan Plan(string path, string text, AttributeClass? projectAttribute, CancellationToken cancellationToken) =>
        inner.Plan(path, text, projectAttribute, cancellationToken);

    public string Apply(FingerprintPlan plan, IReadOnlyList<string> values) => plan.Text;
}
