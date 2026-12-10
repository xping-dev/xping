// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Changes;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Git;

namespace Xping.Cli.Pipeline;

/// <summary>
/// <c>.xping.yml</c> as a commit holds it (Spec 038 §4.3, Spec 040 §4.3): never the working tree, which
/// a build step may have changed.
/// </summary>
internal static class HeadConfig
{
    /// <summary>The commit <c>HEAD</c> names.</summary>
    /// <param name="git">Runs git.</param>
    /// <param name="root">The repository's folder.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>Its SHA; null when <c>HEAD</c> is not a commit (an empty repository).</returns>
    public static string? ResolveHead(GitRunner git, string root, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(git);
        GitResult head = git.Run(root, ["rev-parse", "--verify", "--quiet", "--end-of-options", "HEAD^{commit}"], cancellationToken);
        return head.Succeeded && head.FirstLine.Length > 0 ? head.FirstLine : null;
    }

    /// <summary>The commit's <c>.xping.yml</c>.</summary>
    /// <param name="git">Reads the file.</param>
    /// <param name="root">The repository's folder.</param>
    /// <param name="sha">The commit.</param>
    /// <param name="allowFetch">Whether a partial clone may fetch the blob.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>
    /// The config (the defaults when the file is missing) with its warnings; or null with XPD009 or
    /// XPD003, which are exit 2.
    /// </returns>
    public static (XpingConfig? Config, IReadOnlyList<Diagnostic> Diagnostics) Read(
        GitChangeSource git, string root, string sha, bool allowFetch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(git);
        string? text;
        try
        {
            text = git.ReadFile(root, sha, ConfigLocation.FileName, allowFetch, cancellationToken);
        }
        catch (ChangeSetException ex)
        {
            return (null, [ex.Diagnostic]);
        }

        if (text is null)
            return (XpingConfig.Default, []);

        ConfigLoadResult loaded = ConfigLoader.Parse(text, ConfigLocation.FileName);
        return loaded.Config is null || loaded.Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            ? (null, loaded.Diagnostics)
            : (loaded.Config, loaded.Diagnostics);
    }

    /// <summary>Spec 005 §3 over the commit's tracked paths: XPD011 for each nested <c>.xping.yml</c>.</summary>
    /// <param name="git">Runs <c>git ls-tree</c>.</param>
    /// <param name="root">The repository's folder.</param>
    /// <param name="sha">The commit.</param>
    /// <param name="allowFetch">Whether a partial clone may fetch.</param>
    /// <param name="cancellationToken">Cancels the call.</param>
    /// <returns>The XPD011 diagnostics.</returns>
    /// <exception cref="InvalidOperationException">git failed on a commit that exists: a bug.</exception>
    public static IReadOnlyList<Diagnostic> IgnoredFiles(
        GitRunner git, string root, string sha, bool allowFetch, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(git);
        GitResult tree = git.Run(
            root,
            ["ls-tree", "-r", "-z", "--name-only", "--full-tree", sha],
            new GitRunOptions { NoLazyFetch = !allowFetch },
            cancellationToken);
        return tree.Succeeded
            ? ConfigLocation.IgnoredFiles(tree.OutputText.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            : throw new InvalidOperationException($"git ls-tree failed at {sha}: {tree.Error.Trim()}");
    }
}
