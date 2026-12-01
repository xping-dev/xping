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
        string? repoRoot;
        IReadOnlyList<Diagnostic> ignored;
        try
        {
            repoRoot = context.Workspace.FindRepoRoot();

            // Ignored files are never parsed; outside a git repo there is no tracked-file list to check.
            ignored = repoRoot is null
                ? []
                : ConfigLocation.IgnoredFiles(context.Workspace.TrackedConfigFiles(repoRoot));
        }
        catch (WorkspaceException ex)
        {
            context.Error.WriteLine($"cannot locate {ConfigLocation.FileName}: {ex.Message}");
            config = null;
            return ExitCodes.InputError;
        }

        string root = repoRoot ?? context.Workspace.CurrentDirectory;

        string path = ConfigLocation.Resolve(repoRoot, context.Workspace.CurrentDirectory);
        ConfigLoadResult result = ConfigLoader.Read(path);

        // Named as in the spec's messages: repo-relative, the same from any subdirectory.
        foreach (Diagnostic diagnostic in ignored.Concat(result.Diagnostics))
            context.Error.WriteLine(Format(diagnostic.File == path ? diagnostic with { File = ConfigLocation.FileName } : diagnostic));

        if (result.Config is null || result.Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error))
        {
            config = null;
            return ExitCodes.InputError;
        }

        config = new RepoConfig(result.Config, root);
        return null;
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
