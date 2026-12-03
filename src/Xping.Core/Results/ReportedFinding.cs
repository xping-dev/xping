// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections.Immutable;
using Xping.Core.Findings;
using Xping.Core.Rules;

namespace Xping.Core.Results;

/// <summary>
/// A finding as the check result carries it (Spec 007 §4): a separate output model from
/// <see cref="Finding"/>, so a reader can build one from an untrusted file.
/// </summary>
/// <param name="Id">The finding ID, <c>xf_…</c>.</param>
/// <param name="RuleId">The rule ID.</param>
/// <param name="Slug">The rule's slug, from the catalog.</param>
/// <param name="Title">The rule's title, from the catalog.</param>
/// <param name="Category">The rule's category. Null only when read from a file with an unknown value (§9).</param>
/// <param name="Level">The level after policy and ceiling; for a suppressed finding, the level it would have had.</param>
/// <param name="Message">One sentence.</param>
/// <param name="Subject">What it is about. Null only when read from a file with an unknown kind (§9).</param>
/// <param name="Locations">Where it points, the primary first; may be empty.</param>
/// <param name="Evidence">The facts behind it, in the rule's order.</param>
/// <param name="Confidence">How sure the rule is. Null only when read from a file with an unknown value (§9).</param>
/// <param name="Ceiling">The highest level it may reach, when the rule set one.</param>
/// <param name="HistoryConfidence">How much history backs it.</param>
/// <param name="Discriminator">What the ID was built from besides the anchor, when anything.</param>
/// <param name="Suppression">Set only for a finding in <c>suppressed[]</c>.</param>
public sealed record ReportedFinding(
    string Id,
    string RuleId,
    string Slug,
    string Title,
    RuleCategory? Category,
    PolicyLevel Level,
    string Message,
    ReportedSubject? Subject,
    IReadOnlyList<FindingLocation> Locations,
    IReadOnlyList<ReportedEvidence> Evidence,
    DetectionConfidence? Confidence,
    PolicyLevel? Ceiling,
    HistoryConfidence? HistoryConfidence,
    string? Discriminator,
    ReportedSuppression? Suppression)
{
    /// <summary>The output form of a resolved finding, with the descriptor's slug, title and category.</summary>
    /// <param name="resolved">The finding after policy.</param>
    /// <returns>The reported finding.</returns>
    /// <exception cref="ArgumentException">The rule ID isn't in <see cref="RuleCatalog"/>, or the level is <c>off</c>.</exception>
    public static ReportedFinding From(ResolvedFinding resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        Finding finding = resolved.Finding;
        RuleDescriptor descriptor = RuleCatalog.Find(finding.RuleId)
            ?? throw new ArgumentException($"Rule '{finding.RuleId}' is not in the catalog.", nameof(resolved));
        if (resolved.Level is PolicyLevel.Off || !Enum.IsDefined(resolved.Level))
            throw new ArgumentException($"A reported finding is at info, warn or block, not {resolved.Level}.", nameof(resolved));

        return new ReportedFinding(
            finding.Id.Value,
            finding.RuleId,
            descriptor.Slug,
            descriptor.Title,
            descriptor.Category,
            resolved.Level,
            finding.Message,
            ReportedSubject.From(finding.Subject),
            finding.Locations,
            [.. finding.Evidence.Select(ReportedEvidence.From)],
            finding.Confidence,
            finding.Ceiling,
            finding.HistoryConfidence,
            finding.Discriminator,
            resolved.Suppression);
    }

    /// <inheritdoc />
    public bool Equals(ReportedFinding? other) =>
        other is not null
        && string.Equals(Id, other.Id, StringComparison.Ordinal)
        && string.Equals(RuleId, other.RuleId, StringComparison.Ordinal)
        && string.Equals(Slug, other.Slug, StringComparison.Ordinal)
        && string.Equals(Title, other.Title, StringComparison.Ordinal)
        && Category == other.Category
        && Level == other.Level
        && string.Equals(Message, other.Message, StringComparison.Ordinal)
        && Subject == other.Subject
        && ListEquality.Equal(Locations, other.Locations)
        && ListEquality.Equal(Evidence, other.Evidence)
        && Confidence == other.Confidence
        && Ceiling == other.Ceiling
        && HistoryConfidence == other.HistoryConfidence
        && string.Equals(Discriminator, other.Discriminator, StringComparison.Ordinal)
        && Suppression == other.Suppression;

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Id, RuleId, Level, Message);
}

/// <summary>What a reported finding is about (Spec 007 §4.2): a test or a file.</summary>
public abstract record ReportedSubject
{
    private protected ReportedSubject()
    {
    }

    /// <summary>The output form of a finding's subject.</summary>
    /// <param name="subject">The subject.</param>
    /// <returns>The reported subject.</returns>
    public static ReportedSubject From(FindingSubject subject) => subject switch
    {
        TestSubject test => new ReportedTestSubject(
            test.Key, test.Origin, test.Name, test.Fingerprint, test.CaseId, test.PreviousName),
        FileSubject file => new ReportedFileSubject(file.Path),
        null => throw new ArgumentNullException(nameof(subject)),
        _ => throw new ArgumentException($"Unknown subject type {subject.GetType().Name}.", nameof(subject)),
    };
}

/// <summary>
/// A test subject (Spec 007 §4.2). <c>DeclaringName</c>, <c>OnHead</c> and <c>Version</c> are not
/// part of the output (Spec 004 §4.1).
/// </summary>
/// <param name="Key">The Spec 002 key.</param>
/// <param name="Origin">Which kind of key it is.</param>
/// <param name="Name">The declaring name from facts, or the run name from results.</param>
/// <param name="Fingerprint">The fingerprint, when known.</param>
/// <param name="CaseId">The case ID, when known.</param>
/// <param name="PreviousName">The old name of a renamed or moved test.</param>
public sealed record ReportedTestSubject(
    string Key,
    SubjectOrigin Origin,
    string Name,
    string? Fingerprint = null,
    string? CaseId = null,
    string? PreviousName = null) : ReportedSubject;

/// <summary>A file subject (Spec 007 §4.2).</summary>
public sealed record ReportedFileSubject : ReportedSubject
{
    /// <summary>Creates a file subject.</summary>
    /// <param name="path">The repo-relative path; refused otherwise.</param>
    public ReportedFileSubject(string path)
    {
        Path = RepoPaths.Require(path, nameof(path));
    }

    /// <summary>The repo-relative path.</summary>
    public string Path { get; }
}

/// <summary>
/// One evidence item as reported (Spec 007 §4.2). <see cref="Data"/> enumerates its keys in
/// ordinal order.
/// </summary>
public sealed class ReportedEvidence : IEquatable<ReportedEvidence>
{
    /// <summary>Creates an evidence item.</summary>
    /// <param name="kind">The kind; an open set.</param>
    /// <param name="source">Where it comes from. Null only when read from a file with an unknown value (§9).</param>
    /// <param name="data">The fact.</param>
    /// <param name="text">One plain sentence derived from <paramref name="data"/>.</param>
    public ReportedEvidence(
        string kind, EvidenceSource? source, IReadOnlyDictionary<string, EvidenceValue> data, string text)
    {
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(text);
        Kind = kind;
        Source = source;
        Data = data.ToImmutableSortedDictionary(StringComparer.Ordinal);
        Text = text;
    }

    /// <summary>The kind; an open set.</summary>
    public string Kind { get; }

    /// <summary>Where it comes from.</summary>
    public EvidenceSource? Source { get; }

    /// <summary>The fact, keys in ordinal order.</summary>
    public IReadOnlyDictionary<string, EvidenceValue> Data { get; }

    /// <summary>One plain sentence.</summary>
    public string Text { get; }

    /// <summary>The output form of an evidence item.</summary>
    /// <param name="evidence">The item.</param>
    /// <returns>The reported item.</returns>
    public static ReportedEvidence From(Evidence evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        return new ReportedEvidence(evidence.Kind, evidence.Source, evidence.Data, evidence.Text);
    }

    /// <inheritdoc />
    public bool Equals(ReportedEvidence? other) =>
        other is not null
        && string.Equals(Kind, other.Kind, StringComparison.Ordinal)
        && Source == other.Source
        && string.Equals(Text, other.Text, StringComparison.Ordinal)
        && Data.SequenceEqual(other.Data);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as ReportedEvidence);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Kind, Source, Text, Data.Count);

    /// <inheritdoc />
    public override string ToString() => $"{Kind} ({Source}): {Text}";
}
