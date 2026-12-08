// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;

namespace Xping.History.Git;

/// <summary>
/// Refuses a <c>history.ref</c> that names a code branch (Spec 026 §3.2): reading one as history
/// gives nonsense, and writing run files into it would damage it.
/// </summary>
public static class HistoryRefGuard
{
    /// <summary>Checks the ref against the branches it must not be. An unknown branch isn't checked.</summary>
    /// <param name="historyRef">The configured <c>history.ref</c>.</param>
    /// <param name="defaultBranch">The repository's default branch, when known.</param>
    /// <param name="currentBranch">
    /// The branch being built, only on push, scheduled and manual runs (never a PR's head branch,
    /// which the author chooses); null otherwise.
    /// </param>
    /// <returns>XPD043, or null when the ref may be used.</returns>
    public static Diagnostic? Check(string historyRef, string? defaultBranch, string? currentBranch)
    {
        ArgumentNullException.ThrowIfNull(historyRef);
        if (string.Equals(historyRef, defaultBranch, StringComparison.Ordinal))
        {
            return DiagnosticCodes.Create(
                DiagnosticCodes.HistoryRefRefused,
                $"history.ref '{historyRef}' is the default branch. History needs a branch of its own (the default is xping-history).");
        }

        if (string.Equals(historyRef, currentBranch, StringComparison.Ordinal))
        {
            return DiagnosticCodes.Create(
                DiagnosticCodes.HistoryRefRefused,
                $"history.ref '{historyRef}' is the branch being built. Don't run the pipeline on the history branch; exclude it from the pipeline's triggers.");
        }

        return null;
    }
}
