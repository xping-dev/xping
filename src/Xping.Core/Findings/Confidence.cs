// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Findings;

/// <summary>How sure a rule is that the pattern is real, from the diff and results (Spec 004 §4.5).</summary>
public enum DetectionConfidence
{
    /// <summary>Sure.</summary>
    High,

    /// <summary>A guess; never gates, so it carries ceiling <c>info</c>.</summary>
    Medium,
}

/// <summary>How much history backs a finding's history evidence (Spec 004 §4.5).</summary>
public enum HistoryConfidenceLevel
{
    /// <summary>Little history.</summary>
    Low,

    /// <summary>Some history.</summary>
    Medium,

    /// <summary>Enough history.</summary>
    High,
}

/// <summary>How much history backs a finding (Spec 004 §4.5). Spec 025 owns the thresholds.</summary>
public sealed record HistoryConfidence
{
    /// <summary>Creates a history confidence.</summary>
    /// <param name="level">The level.</param>
    /// <param name="runs">The sample size behind it, not negative.</param>
    public HistoryConfidence(HistoryConfidenceLevel level, int runs)
    {
        if (!Enum.IsDefined(level))
            throw new ArgumentOutOfRangeException(nameof(level), level, "Unknown level.");
        ArgumentOutOfRangeException.ThrowIfNegative(runs);
        Level = level;
        Runs = runs;
    }

    /// <summary>The level.</summary>
    public HistoryConfidenceLevel Level { get; }

    /// <summary>The sample size behind <see cref="Level"/>.</summary>
    public int Runs { get; }
}
