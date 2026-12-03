// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules;

namespace Xping.Core.Results;

/// <summary>
/// Which policy was applied and why (Spec 007 §5). Spec 019 returns it; Spec 050 fills
/// <see cref="Authorship"/> and <see cref="Signals"/>.
/// </summary>
/// <param name="Authorship">Spec 050's verdict. Null only when read from a file with an unknown value (§9).</param>
/// <param name="Applied">The policy used. Null only when read from a file with an unknown value (§9).</param>
/// <param name="Signals">Why, in Spec 050's order; empty for <c>human</c> without signals.</param>
public sealed record PolicySummary(Authorship? Authorship, AppliedPolicy? Applied, IReadOnlyList<PolicySignal> Signals)
{
    /// <inheritdoc />
    public bool Equals(PolicySummary? other) =>
        other is not null
        && Authorship == other.Authorship
        && Applied == other.Applied
        && ListEquality.Equal(Signals, other.Signals);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Authorship, Applied, ListEquality.Hash(Signals));
}

/// <summary>One reason behind <see cref="PolicySummary.Authorship"/> (Spec 050 §5.3).</summary>
/// <param name="Kind">A camelCase kind; an open set owned by Spec 050.</param>
/// <param name="Text">One sentence built with <see cref="FindingText"/> from catalog values only.</param>
public sealed record PolicySignal(string Kind, string Text);

/// <summary>A finding after policy (Spec 007 §5). Spec 019 returns these.</summary>
/// <param name="Finding">The rule's finding.</param>
/// <param name="Level">Its level after policy and ceiling; never <see cref="PolicyLevel.Off"/> (019 drops those).</param>
/// <param name="Suppression">Set when the finding is suppressed: it goes to <c>suppressed[]</c>.</param>
public sealed record ResolvedFinding(Finding Finding, PolicyLevel Level, ReportedSuppression? Suppression = null);

/// <summary>Why a finding is suppressed (Spec 007 §4.3).</summary>
/// <param name="Source">Inline or config. Null only when read from a file with an unknown value (§9).</param>
/// <param name="Rules">The catalog rule IDs it names, distinct and sorted.</param>
/// <param name="Reason">The reason, one line.</param>
/// <param name="File">The test file (inline) or <c>.xping.yml</c> (config).</param>
/// <param name="Line">The comment's or the entry's line.</param>
/// <param name="Test">Config only: the entry's <c>test</c> target, as written.</param>
/// <param name="Path">Config only: the entry's <c>path</c> target, as written.</param>
/// <param name="AddedInChange">Whether the suppression is new in this change; null when there is no base.</param>
public sealed record ReportedSuppression(
    SuppressionSource? Source,
    IReadOnlyList<string> Rules,
    string Reason,
    string File,
    int Line,
    string? Test = null,
    string? Path = null,
    bool? AddedInChange = null)
{
    /// <inheritdoc />
    public bool Equals(ReportedSuppression? other) =>
        other is not null
        && Source == other.Source
        && ListEquality.Equal(Rules, other.Rules)
        && string.Equals(Reason, other.Reason, StringComparison.Ordinal)
        && string.Equals(File, other.File, StringComparison.Ordinal)
        && Line == other.Line
        && string.Equals(Test, other.Test, StringComparison.Ordinal)
        && string.Equals(Path, other.Path, StringComparison.Ordinal)
        && AddedInChange == other.AddedInChange;

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Source, ListEquality.Hash(Rules), Reason, File, Line);
}
