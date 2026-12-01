// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Security.Cryptography;
using System.Text;
using Xping.History.Model;
using Xping.Session.Models.Environments;

namespace Xping.History.Projection;

/// <summary>
/// Run file paths (Spec 006 §5.4): <c>runs/&lt;commitSha&gt;-&lt;runId&gt;-&lt;jobAttempt&gt;-&lt;hash&gt;.json</c>.
/// The path depends only on the job, never on times or session IDs, so <c>record</c> and a later
/// backfill of one job produce the same path and the second append is <c>AlreadyExists</c>.
/// </summary>
public static class RunFileNames
{
    private const int MaxPartLength = 64;

    /// <summary>The path of a run file.</summary>
    /// <param name="run">The run file.</param>
    /// <returns>Its path under <see cref="HistoryPaths.Runs"/>.</returns>
    /// <exception cref="ArgumentException">The commit SHA is not valid hex.</exception>
    public static string Path(RunFile run)
    {
        ArgumentNullException.ThrowIfNull(run);

        if (!IsValidCommitSha(run.Run.CommitSha))
            throw new ArgumentException("The commit SHA must be 40 or 64 lowercase hex characters.", nameof(run));

        return HistoryPaths.Runs
            + run.Run.CommitSha + "-"
            + SafePart(run.Run.RunId) + "-"
            + SafePart(run.Run.JobAttempt) + "-"
            + Hash(run.Environment) + ".json";
    }

    /// <summary>Whether a commit SHA may name a run file: 40 or 64 lowercase hex characters.</summary>
    /// <param name="commitSha">The commit SHA, which comes from possibly untrusted session files.</param>
    /// <returns>Whether it is valid.</returns>
    public static bool IsValidCommitSha(string? commitSha) =>
        commitSha is { Length: 40 or 64 } && commitSha.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    // Every character outside [A-Za-z0-9._-] becomes '_', so a provider value can't add a folder or
    // a character some file system refuses.
    internal static string SafePart(string value)
    {
        int length = Math.Min(value.Length, MaxPartLength);
        var safe = new StringBuilder(length);
        for (int i = 0; i < length; i++)
        {
            char c = value[i];
            safe.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' ? c : '_');
        }

        return safe.ToString();
    }

    // Session IDs are left out on purpose: record (SDK IDs) and backfill (derived IDs) differ there.
    private static string Hash(SessionEnvironment environment)
    {
        string text = environment.Key + "\n" + environment.Job?.Name + "\n" + environment.Job?.MatrixLeg;
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexStringLower(hash, 0, 4);
    }
}
