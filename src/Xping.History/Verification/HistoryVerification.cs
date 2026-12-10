// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Diagnostics;

namespace Xping.History.Verification;

/// <summary>What verifying a history ref found (Spec 084 §4.6).</summary>
/// <param name="Passed">No mismatch is left after rollbacks, and every file at <paramref name="Verified"/> is valid.</param>
/// <param name="NewerMajor">A file of a newer major stopped the walk: "upgrade", not tampering.</param>
/// <param name="Verified">The last commit of the chain: the tip, or <c>upTo</c>.</param>
/// <param name="LastGood">
/// When failed: the parent of the first commit with a mismatch left, or <paramref name="Verified"/>
/// when only its files are invalid; null when that commit is the root, or for a newer major or a
/// rewritten ref.
/// </param>
/// <param name="Commits">The commits walked.</param>
/// <param name="Compactions">The compactions replayed.</param>
/// <param name="Rebuilt">
/// Of those, the ones that matched only a replay planned on an earlier commit (§4.3 step 5), so
/// cost an extra fold per candidate tried (§10).
/// </param>
/// <param name="Files">The history files checked at <paramref name="Verified"/>.</param>
/// <param name="Mismatches">The mismatches left, in walk order, then by path.</param>
/// <param name="RolledBack">The rollbacks that cleared mismatches.</param>
/// <param name="Diagnostics"><c>XPD014</c> for a newer major; otherwise empty.</param>
public sealed record HistoryVerification(
    bool Passed,
    bool NewerMajor,
    string Verified,
    string? LastGood,
    int Commits,
    int Compactions,
    int Rebuilt,
    int Files,
    IReadOnlyList<HistoryMismatch> Mismatches,
    IReadOnlyList<HistoryRollbackSeen> RolledBack,
    IReadOnlyList<Diagnostic> Diagnostics)
{
    private const int PerCommitCap = 10;
    private const int TotalCap = 100;

    /// <summary>
    /// <c>XPD073</c> for each mismatch, in order (Spec 084 §7.2). Without <paramref name="all"/>, at
    /// most 10 per commit and 100 in total, then one "… and n more mismatches."
    /// </summary>
    /// <param name="all">Lift the cap (<c>--verbose</c>).</param>
    /// <returns>The diagnostics.</returns>
    public IReadOnlyList<Diagnostic> MismatchDiagnostics(bool all)
    {
        var result = new List<Diagnostic>();
        var perCommit = new Dictionary<string, int>(StringComparer.Ordinal);
        int hidden = 0;
        foreach (HistoryMismatch mismatch in Mismatches)
        {
            string commit = mismatch.Commit ?? string.Empty;
            int shown = perCommit.GetValueOrDefault(commit);
            if (!all && (shown >= PerCommitCap || result.Count >= TotalCap))
            {
                hidden++;
                continue;
            }

            perCommit[commit] = shown + 1;
            result.Add(DiagnosticCodes.Create(DiagnosticCodes.HistoryMismatch, mismatch.Message, mismatch.Path));
        }

        if (hidden > 0)
        {
            result.Add(DiagnosticCodes.Create(
                DiagnosticCodes.HistoryMismatch,
                $"… and {hidden.ToString(CultureInfo.InvariantCulture)} more mismatches."));
        }

        return result;
    }
}

/// <summary>One thing verification found wrong (Spec 084 §7.2).</summary>
/// <param name="Commit">The commit; null for a file invalid at the verified commit (<see cref="HistoryMismatchKind.Invalid"/>).</param>
/// <param name="Kind">What is wrong.</param>
/// <param name="Path">The history path; null when the mismatch is about the whole commit.</param>
/// <param name="Detail">What is wrong, for a person: the message without the commit, no final period.</param>
public sealed record HistoryMismatch(string? Commit, HistoryMismatchKind Kind, string? Path, string Detail)
{
    /// <summary>The <c>XPD073</c> message (Spec 084 §7.2).</summary>
    public string Message => Kind switch
    {
        HistoryMismatchKind.Compaction => $"Compaction {ShortSha(Commit)} doesn't match its replay: {Detail}.",
        HistoryMismatchKind.Future => $"Compaction {ShortSha(Commit)} {Detail}.",
        HistoryMismatchKind.Invalid => $"{Detail}.",
        _ => $"Commit {ShortSha(Commit)} {Detail}.",
    };

    /// <summary>A commit ID shortened to 7 characters (Spec 034 §2).</summary>
    /// <param name="sha">The ID.</param>
    /// <returns>Its first 7 characters.</returns>
    public static string ShortSha(string? sha) => sha is { Length: > 7 } ? sha[..7] : sha ?? string.Empty;
}

/// <summary>What kind of mismatch (Spec 084 §7.2).</summary>
public enum HistoryMismatchKind
{
    /// <summary>A run or change file was edited.</summary>
    Edited,

    /// <summary>A valid run or change file was deleted outside a compaction.</summary>
    Deleted,

    /// <summary><c>meta.json</c> was changed, deleted or added late, or the first commit didn't add it.</summary>
    Meta,

    /// <summary>Something under <c>stats/</c> changed without <c>state.json</c>, or <c>state.json</c> was deleted.</summary>
    Stats,

    /// <summary>A compaction doesn't match its replay.</summary>
    Compaction,

    /// <summary>A compaction's <c>compactedAt</c> is more than an hour after the verification started.</summary>
    Future,

    /// <summary>A commit has more than one parent.</summary>
    Merge,

    /// <summary>A file at the verified commit is invalid.</summary>
    Invalid,

    /// <summary>The snapshot to verify up to is not on the ref's chain any more.</summary>
    Rewritten,
}

/// <summary>A rollback the walk accepted (Spec 084 §4.5, §7.1).</summary>
/// <param name="Commit">The rollback commit.</param>
/// <param name="Target">The good commit it restores.</param>
/// <param name="FirstUndone">The first commit after <paramref name="Target"/>.</param>
/// <param name="LastUndone">The commit before <paramref name="Commit"/>.</param>
public sealed record HistoryRollbackSeen(string Commit, string Target, string FirstUndone, string LastUndone);
