// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Git;

namespace Xping.History.Git.Internals;

/// <summary>Runs one git call. A seam so tests can count calls and inject failures.</summary>
internal interface IGitProcess
{
    GitResult Run(string directory, IReadOnlyList<string> arguments, GitRunOptions options, CancellationToken cancellationToken);
}

/// <summary>Every git call through <see cref="GitRunner"/> (Spec 011 §9).</summary>
internal sealed class GitRunnerProcess(GitRunner git) : IGitProcess
{
    public GitResult Run(string directory, IReadOnlyList<string> arguments, GitRunOptions options, CancellationToken cancellationToken) =>
        git.Run(directory, arguments, options, cancellationToken);
}

/// <summary>The store's size and retry limits (Spec 026 §5.2, §5.3, §6.4). Smaller in tests.</summary>
internal sealed record GitHistoryLimits
{
    public static readonly GitHistoryLimits Default = new();

    public int MaxTreeEntries { get; init; } = 200_000;

    public long MaxTreeOutputBytes { get; init; } = 64L * 1024 * 1024;

    public long MaxBlobBytes { get; init; } = 64L * 1024 * 1024;

    // Xping writes commits of a few hundred bytes; the cap stops an oversized one in untrusted history.
    public long MaxCommitBytes { get; init; } = 1024 * 1024;

    public long MaxBatchBytes { get; init; } = 128L * 1024 * 1024;

    public long MaxReadBytes { get; init; } = 512L * 1024 * 1024;

    public int MaxTries { get; init; } = 10;

    public TimeSpan FetchTimeout { get; init; } = GitRunner.FetchTimeout;

    public TimeSpan FullFetchTimeout { get; init; } = TimeSpan.FromMinutes(30);

    public TimeSpan PushTimeout { get; init; } = GitRunner.FetchTimeout;
}

/// <summary>Reads what git printed: auth failures, refusals, push status (Spec 026 §6.4).</summary>
internal static class GitOutput
{
    // Under LC_ALL=C (Spec 011 §9). The curl form ("The requested URL returned error: 401") is what
    // git prints for a refused POST; the others are git's own wording.
    private static readonly string[] AuthPatterns =
    [
        "HTTP 401", "HTTP 403", "HTTP 404", "returned error: 401", "returned error: 403", "returned error: 404",
        "Authentication failed", "could not read Username", "could not read Password", "terminal prompts disabled",
        "HTTP Basic: Access denied", "Repository not found",
    ];

    // A [remote rejected] with one of these lost a race for the ref, not a rule.
    private static readonly string[] RaceReasons =
    [
        "failed to update ref", "cannot lock ref", "incorrect old value", "reference already exists", "TF401028",
    ];

    public static bool IsAuthFailure(string error) =>
        AuthPatterns.Any(p => error.Contains(p, StringComparison.OrdinalIgnoreCase));

    public static bool IsMissingRef(string error) =>
        error.Contains("couldn't find remote ref", StringComparison.OrdinalIgnoreCase);

    public static bool IsFilterIgnored(string error) =>
        error.Contains("filtering not recognized by server", StringComparison.OrdinalIgnoreCase);

    public static bool IsRefusedById(string error) =>
        error.Contains("not our ref", StringComparison.OrdinalIgnoreCase)
        || error.Contains("unadvertised object", StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads the porcelain status line of <paramref name="refName"/>.</summary>
    public static PushStatus ReadPush(string output, string refName, out string summary)
    {
        summary = string.Empty;
        string suffix = ":" + refName;
        foreach (string line in output.Split('\n'))
        {
            string[] parts = line.TrimEnd('\r').Split('\t');
            if (parts.Length < 3 || parts[0].Length != 1 || !parts[1].EndsWith(suffix, StringComparison.Ordinal))
                continue;

            string text = parts[2];
            summary = text;
            return parts[0][0] switch
            {
                '*' or ' ' or '=' or '+' => PushStatus.Done,
                '!' when text.StartsWith("[rejected]", StringComparison.Ordinal) => PushStatus.Race,
                '!' when text.StartsWith("[remote rejected]", StringComparison.Ordinal) =>
                    RaceReasons.Any(r => text.Contains(r, StringComparison.OrdinalIgnoreCase)) ? PushStatus.Race : PushStatus.Refused,

                // [remote failure]: the server didn't report; the push may have landed.
                _ => PushStatus.Unknown,
            };
        }

        return PushStatus.Unknown;
    }
}

internal enum PushStatus
{
    Done,
    Race,
    Refused,
    AuthenticationFailed,
    Unknown,
}
