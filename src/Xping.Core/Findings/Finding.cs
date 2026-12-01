// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections.Immutable;
using Xping.Core.Rules;

namespace Xping.Core.Findings;

/// <summary>
/// What a rule found (Spec 004 §4), without a level: Spec 019 resolves it. Compares by value,
/// lists element by element.
/// </summary>
public sealed class Finding : IEquatable<Finding>
{
    /// <summary>Creates a finding.</summary>
    /// <param name="id">The ID from <see cref="FindingIds"/>, built from the same rule and subject.</param>
    /// <param name="ruleId">The rule ID.</param>
    /// <param name="subject">What the finding is about.</param>
    /// <param name="locations">Where it points, the primary first; empty when nothing is known.</param>
    /// <param name="message">The headline, one sentence built with <see cref="FindingText"/>.</param>
    /// <param name="evidence">The facts behind it, in the rule's order.</param>
    /// <param name="confidence">How sure the rule is.</param>
    /// <param name="ceiling">The highest level it may reach, <c>info</c> or <c>warn</c>; null for none.</param>
    /// <param name="historyConfidence">How much history backs it; null when no history evidence was used.</param>
    public Finding(
        FindingId id,
        string ruleId,
        FindingSubject subject,
        IEnumerable<FindingLocation> locations,
        string message,
        IEnumerable<Evidence> evidence,
        DetectionConfidence confidence,
        PolicyLevel? ceiling = null,
        HistoryConfidence? historyConfidence = null)
    {
        ArgumentNullException.ThrowIfNull(id);
        ArgumentException.ThrowIfNullOrEmpty(ruleId);
        ArgumentNullException.ThrowIfNull(subject);
        ArgumentNullException.ThrowIfNull(locations);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(evidence);
        if (!Enum.IsDefined(confidence))
            throw new ArgumentOutOfRangeException(nameof(confidence), confidence, "Unknown confidence.");
        if (ceiling is not null)
            PolicyLevels.RequireCeiling(ceiling.Value, nameof(ceiling));

        Id = id;
        RuleId = ruleId;
        Subject = subject;
        Locations = [.. locations];
        Message = message;
        Evidence = [.. evidence];
        Confidence = confidence;
        Ceiling = ceiling;
        HistoryConfidence = historyConfidence;

        if (Locations.Any(location => location is null))
            throw new ArgumentException("A finding has no null locations.", nameof(locations));
        if (Evidence.Any(item => item is null))
            throw new ArgumentException("A finding has no null evidence.", nameof(evidence));
    }

    /// <summary>The stable ID.</summary>
    public FindingId Id { get; }

    /// <summary>The rule that found it.</summary>
    public string RuleId { get; }

    /// <summary>What it is about.</summary>
    public FindingSubject Subject { get; }

    /// <summary>The discriminator the ID was built from; null when empty.</summary>
    public string? Discriminator => Id.Discriminator;

    /// <summary>Where it points, the primary first. May be empty.</summary>
    public ImmutableArray<FindingLocation> Locations { get; }

    /// <summary>The primary location, or null when there is none.</summary>
    public FindingLocation? PrimaryLocation => Locations.IsEmpty ? null : Locations[0];

    /// <summary>The headline.</summary>
    public string Message { get; }

    /// <summary>The facts behind it, in the rule's order.</summary>
    public ImmutableArray<Evidence> Evidence { get; }

    /// <summary>How sure the rule is that the pattern is real.</summary>
    public DetectionConfidence Confidence { get; }

    /// <summary>The highest level it may reach; null for none.</summary>
    public PolicyLevel? Ceiling { get; }

    /// <summary>How much history backs it; null when no history evidence was used.</summary>
    public HistoryConfidence? HistoryConfidence { get; }

    /// <inheritdoc />
    public bool Equals(Finding? other) =>
        other is not null
        && Id == other.Id
        && string.Equals(RuleId, other.RuleId, StringComparison.Ordinal)
        && Subject == other.Subject
        && Locations.SequenceEqual(other.Locations)
        && string.Equals(Message, other.Message, StringComparison.Ordinal)
        && Evidence.SequenceEqual(other.Evidence)
        && Confidence == other.Confidence
        && Ceiling == other.Ceiling
        && HistoryConfidence == other.HistoryConfidence;

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as Finding);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Id, RuleId, Subject);

    /// <inheritdoc />
    public override string ToString() => $"{RuleId} {Id}: {Message}";
}
