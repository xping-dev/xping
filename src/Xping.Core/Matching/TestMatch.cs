// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Matching;

/// <summary>What the test change matcher found (Spec 017 §7).</summary>
/// <param name="Changes">One per pair, split piece and merge piece, and per added and deleted test, in subject order.</param>
/// <param name="Candidates">The scored candidates Spec 065 tunes the thresholds from.</param>
/// <param name="Diagnostics">XPD028, at most one per language.</param>
public sealed record TestMatch(
    IReadOnlyList<TestChange> Changes,
    IReadOnlyList<PairingCandidate> Candidates,
    IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>One scored candidate pair (Spec 017 §7).</summary>
/// <param name="Old">The base test.</param>
/// <param name="New">The head test.</param>
/// <param name="Measure">Dice for body pairing, containment for split and merge.</param>
/// <param name="Score">The candidate's score.</param>
/// <param name="RunnerUp">The best competing score; 0 when there is none.</param>
/// <param name="Outcome">What the matcher made of it.</param>
public sealed record PairingCandidate(
    TestVersion Old,
    TestVersion New,
    PairingMeasure Measure,
    double Score,
    double RunnerUp,
    CandidateOutcome Outcome);

/// <summary>How a candidate was scored.</summary>
public enum PairingMeasure
{
    /// <summary>The Dice score of the two bodies (§4.3).</summary>
    Dice,

    /// <summary>How much of one body is in the other (§5).</summary>
    Containment,
}

/// <summary>What the matcher made of a candidate (§4.3, §5).</summary>
public enum CandidateOutcome
{
    /// <summary>Paired by body.</summary>
    Paired,

    /// <summary>Over the score, but the lead is under the threshold: no pair.</summary>
    Ambiguous,

    /// <summary>Over the score, but one of the two tests is closer to another test.</summary>
    Outscored,

    /// <summary>Under the score.</summary>
    BelowThreshold,

    /// <summary>A part of a split.</summary>
    Split,

    /// <summary>A source of a merge.</summary>
    Merged,

    /// <summary>A containment candidate that didn't become a split part or merge source.</summary>
    Rejected,
}
