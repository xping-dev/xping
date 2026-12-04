// SPDX-License-Identifier: MIT
// Copyright (c) Xping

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

    /// <summary>Row 3: passed on a re-run in order.</summary>
    PassedOnRerun,

    /// <summary>Row 5: passed when re-run alone.</summary>
    PassedAlone,

    /// <summary>Row 7: failed every re-run.</summary>
    FailedEveryRerun,

    /// <summary>Row 12: nothing else held.</summary>
    NoEvidence,

    // TODO(spec): Spec 032 phase 2 adds rows 2, 4, 6 and 8–11 (newlyFlaky, passedAloneFlakyOnMain,
    // mainBroken, flakyButLinked, flakyOnMain, neverFailsOnMain, failsOnMain) from history (§6).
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
    /// <returns>The verdict.</returns>
    public static Triage Of(FailingGroup group, Reruns? reruns)
    {
        if (group.Indistinct || reruns is null)
            return new Triage(TriageVerdict.InsufficientEvidence, TriageReason.Indistinct, TriageSource.None);
        if (reruns.PassedInOrder is { } inOrder)
            return new Triage(TriageVerdict.Rerun, TriageReason.PassedOnRerun, inOrder);
        if (reruns.PassedAlone)
            return new Triage(TriageVerdict.OrderDependent, TriageReason.PassedAlone, TriageSource.Capture);
        if (reruns.FailedEveryRerun is { } every)
            return new Triage(TriageVerdict.Investigate, TriageReason.FailedEveryRerun, every);
        return new Triage(TriageVerdict.InsufficientEvidence, TriageReason.NoEvidence, TriageSource.None);
    }
}
