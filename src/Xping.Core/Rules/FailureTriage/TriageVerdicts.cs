// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;

namespace Xping.Core.Rules.FailureTriage;

/// <summary>XP005's verdicts (Spec 004 §9, Spec 032 §8).</summary>
internal enum TriageVerdict
{
    /// <summary>Flaky: re-run.</summary>
    Rerun,

    /// <summary>Likely real.</summary>
    Investigate,

    /// <summary>Passed only when re-run alone.</summary>
    OrderDependent,

    /// <summary>Already failing on the default branch.</summary>
    MainBroken,

    /// <summary>No re-run and no history.</summary>
    InsufficientEvidence,
}

/// <summary>Why XP005 gave its verdict: the row of Spec 032 §8 that held.</summary>
internal enum TriageReason
{
    /// <summary>Row 1: the group's results can't be told apart.</summary>
    Indistinct,

    /// <summary>Row 2: passed in order, but never fails on the default branch.</summary>
    NewlyFlaky,

    /// <summary>Row 3: passed on a re-run in order.</summary>
    PassedOnRerun,

    /// <summary>Row 4: passed when re-run alone, and flaky on the default branch.</summary>
    PassedAloneFlakyOnMain,

    /// <summary>Row 5: passed when re-run alone.</summary>
    PassedAlone,

    /// <summary>Row 6: already failing on the default branch.</summary>
    MainBroken,

    /// <summary>Row 7: failed every re-run.</summary>
    FailedEveryRerun,

    /// <summary>Row 8: flaky on the default branch, but the change touches it.</summary>
    FlakyButLinked,

    /// <summary>Row 9: flaky on the default branch.</summary>
    FlakyOnMain,

    /// <summary>Row 10: never fails on the default branch.</summary>
    NeverFailsOnMain,

    /// <summary>Row 11: fails on the default branch, but not flaky.</summary>
    FailsOnMain,

    /// <summary>Row 12: nothing else held.</summary>
    NoEvidence,
}

/// <summary>A verdict with its reason and source.</summary>
/// <param name="Verdict">The verdict.</param>
/// <param name="Reason">The row that held.</param>
/// <param name="Source">Where the evidence came from.</param>
internal sealed record Triage(TriageVerdict Verdict, TriageReason Reason, TriageSource Source);

/// <summary>Picks the verdict: the first row of Spec 032 §8 that holds.</summary>
internal static class TriageVerdicts
{
    /// <summary>The verdict of a group.</summary>
    /// <param name="group">The group.</param>
    /// <param name="reruns">Its re-runs; null for an indistinct group.</param>
    /// <param name="history">What history cites (§6).</param>
    /// <param name="linked">The change link (§7); null when unknown.</param>
    /// <returns>The verdict.</returns>
    public static Triage Of(FailingGroup group, Reruns? reruns, TriageHistory history, bool? linked)
    {
        if (group.Indistinct || reruns is null)
            return new Triage(TriageVerdict.InsufficientEvidence, TriageReason.Indistinct, TriageSource.None);
        if (reruns.PassedInOrder is { } inOrder)
        {
            // History overrides a pass on this commit only from 30 runs (Spec 025 §7).
            return history.NeverFailsOnMain && history.LifetimeConfidence!.Level >= HistoryConfidenceLevel.Medium
                ? new Triage(TriageVerdict.Investigate, TriageReason.NewlyFlaky, inOrder)
                : new Triage(TriageVerdict.Rerun, TriageReason.PassedOnRerun, inOrder);
        }

        if (reruns.PassedAlone)
        {
            return history.FlakyOnMain
                ? new Triage(TriageVerdict.Rerun, TriageReason.PassedAloneFlakyOnMain, TriageSource.Capture)
                : new Triage(TriageVerdict.OrderDependent, TriageReason.PassedAlone, TriageSource.Capture);
        }

        if (history.MainBroken)
            return new Triage(TriageVerdict.MainBroken, TriageReason.MainBroken, TriageSource.History);
        if (reruns.FailedEveryRerun is { } every)
            return new Triage(TriageVerdict.Investigate, TriageReason.FailedEveryRerun, every);
        if (history.FlakyOnMain && linked == true && !history.SeenOnMain)
            return new Triage(TriageVerdict.Investigate, TriageReason.FlakyButLinked, TriageSource.History);
        if (history.FlakyOnMain)
            return new Triage(TriageVerdict.Rerun, TriageReason.FlakyOnMain, TriageSource.History);
        if (history.NeverFailsOnMain)
            return new Triage(TriageVerdict.Investigate, TriageReason.NeverFailsOnMain, TriageSource.History);
        if (history.FailsOnMain)
            return new Triage(TriageVerdict.Investigate, TriageReason.FailsOnMain, TriageSource.History);
        return new Triage(TriageVerdict.InsufficientEvidence, TriageReason.NoEvidence, TriageSource.None);
    }

    /// <summary>Whether the message cites history, so it takes the history suffix (§10.3).</summary>
    /// <param name="reason">The reason.</param>
    /// <returns>Whether rows 2, 4, 6 or 8–11 held.</returns>
    public static bool UsesHistory(TriageReason reason) => reason is TriageReason.NewlyFlaky
        or TriageReason.PassedAloneFlakyOnMain
        or TriageReason.MainBroken
        or TriageReason.FlakyButLinked
        or TriageReason.FlakyOnMain
        or TriageReason.NeverFailsOnMain
        or TriageReason.FailsOnMain;
}
