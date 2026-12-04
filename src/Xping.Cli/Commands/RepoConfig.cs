// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Hosting;
using Xping.Core;
using Xping.Core.Config;
using Xping.Core.Diagnostics;

namespace Xping.Cli.Commands;

/// <summary>The root <c>.xping.yml</c>, loaded before a command that reads config runs (Spec 005 §3, §10).</summary>
/// <param name="Config">The config; the defaults when there is no file.</param>
/// <param name="RepoRoot">The repo root, or the current directory outside a git repo.</param>
internal sealed record RepoConfig(XpingConfig Config, string RepoRoot)
{
    /// <summary>
    /// Finds and reads the root config, writing its diagnostics to standard error.
    /// </summary>
    /// <param name="context">Where to write, and the workspace.</param>
    /// <param name="config">The loaded config, when there is no error.</param>
    /// <returns>Null to go on; else the exit code (<see cref="ExitCodes.InputError"/>).</returns>
    public static int? TryLoad(CliContext context, out RepoConfig? config)
    {
        string? root = null;
        RepoConfigLoad load = Load(context, ref root);
        WriteDiagnostics(context, load.Diagnostics);
        config = load.Config;
        return config is null ? ExitCodes.InputError : null;
    }

    /// <summary>
    /// Finds and reads the root config without writing anything. A repository that can't be located
    /// is <see cref="DiagnosticCodes.WorkspaceUnavailable"/> (Spec 007 §7).
    /// </summary>
    /// <param name="context">The workspace.</param>
    /// <param name="root">
    /// Set to the repo root (or the current directory outside a git repo) as soon as it is known, so
    /// a caller still has it when a later step throws.
    /// </param>
    /// <returns>The config, or none with at least one error diagnostic; and every diagnostic, named repo-relative.</returns>
    public static RepoConfigLoad Load(CliContext context, ref string? root)
    {
        string? repoRoot;
        IReadOnlyList<Diagnostic> ignored;
        try
        {
            repoRoot = context.Workspace.FindRepoRoot();
            root = repoRoot ?? context.Workspace.CurrentDirectory;

            // Ignored files are never parsed; outside a git repo there is no tracked-file list to check.
            ignored = repoRoot is null
                ? []
                : ConfigLocation.IgnoredFiles(context.Workspace.TrackedConfigFiles(repoRoot));
        }
        catch (WorkspaceException ex)
        {
            return new RepoConfigLoad(
                null,
                [DiagnosticCodes.Create(DiagnosticCodes.WorkspaceUnavailable, $"cannot locate {ConfigLocation.FileName}: {ex.Message}")]);
        }

        string path = ConfigLocation.Resolve(repoRoot, context.Workspace.CurrentDirectory);
        ConfigLoadResult result = ConfigLoader.Read(path);

        // Named as in the spec's messages: repo-relative, the same from any subdirectory.
        Diagnostic[] diagnostics =
        [
            .. ignored.Concat(result.Diagnostics)
                .Select(diagnostic => diagnostic.File == path ? diagnostic with { File = ConfigLocation.FileName } : diagnostic),
        ];

        return result.Config is null || diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error)
            ? new RepoConfigLoad(null, diagnostics)
            : new RepoConfigLoad(new RepoConfig(result.Config, root), diagnostics);
    }

    /// <summary>
    /// Writes each diagnostic to standard error, one line each (<see cref="Format"/>), and records
    /// it as printed, so the stderr pass before the reporter doesn't repeat it (Spec 034 §3).
    /// </summary>
    /// <param name="context">Where to write.</param>
    /// <param name="diagnostics">The diagnostics.</param>
    /// <remarks>TODO(spec 036): print through Spec 036 §8's <c>DiagnosticPrinter</c>, which makes values printable.</remarks>
    public static void WriteDiagnostics(CliContext context, IEnumerable<Diagnostic> diagnostics)
    {
        foreach (Diagnostic diagnostic in diagnostics)
        {
            context.Error.WriteLine(Format(diagnostic));
            context.Printed.Add(diagnostic);
        }
    }

    /// <summary><c>file:line:column: message</c>, leaving out the parts a diagnostic doesn't have (Spec 005 §8).</summary>
    internal static string Format(Diagnostic diagnostic)
    {
        if (diagnostic.File is null)
            return diagnostic.Message;
        string location = diagnostic.File;
        if (diagnostic.Line is { } line)
        {
            location += $":{line}";
            if (diagnostic.Column is { } column)
                location += $":{column}";
        }

        return $"{location}: {diagnostic.Message}";
    }
}

/// <summary>What <see cref="RepoConfig.Load"/> found.</summary>
/// <param name="Config">The config; null when a diagnostic is an error.</param>
/// <param name="Diagnostics">Every diagnostic, in the order found.</param>
internal sealed record RepoConfigLoad(RepoConfig? Config, IReadOnlyList<Diagnostic> Diagnostics);
