// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections.Immutable;

namespace Xping.Core.Findings;

/// <summary>Where an evidence item comes from (Spec 004 §4.4). A closed set.</summary>
public enum EvidenceSource
{
    /// <summary>The diff: static facts of the changed files.</summary>
    Diff,

    /// <summary>The test results of this run.</summary>
    Results,

    /// <summary>The attempts of a re-run test in this run.</summary>
    Attempts,

    /// <summary>Anything read from baselines, alone or mixed with other inputs.</summary>
    History,

    /// <summary>The pull request text.</summary>
    PullRequest,

    /// <summary>The rule's conclusion from its other items; at most one per finding.</summary>
    Verdict,
}

/// <summary>
/// One fact behind a finding (Spec 004 §4.4). Agents read <see cref="Data"/>; people read
/// <see cref="Text"/>. Refuses a bad kind or data key at construction.
/// </summary>
public sealed class Evidence : IEquatable<Evidence>
{
    /// <summary>Creates an evidence item.</summary>
    /// <param name="kind">A camelCase kind the rule's spec lists.</param>
    /// <param name="source">Where the fact comes from.</param>
    /// <param name="data">The fact, keyed by camelCase names.</param>
    /// <param name="text">One plain sentence derived from <paramref name="data"/>, built with <see cref="FindingText"/>.</param>
    public Evidence(
        string kind,
        EvidenceSource source,
        IReadOnlyDictionary<string, EvidenceValue> data,
        string text)
    {
        ArgumentNullException.ThrowIfNull(kind);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(text);
        if (!IsCamelCase(kind))
            throw new ArgumentException($"Evidence kind '{kind}' is not camelCase.", nameof(kind));
        if (!Enum.IsDefined(source))
            throw new ArgumentOutOfRangeException(nameof(source), source, "Unknown evidence source.");

        ImmutableSortedDictionary<string, EvidenceValue>.Builder sorted =
            ImmutableSortedDictionary.CreateBuilder<string, EvidenceValue>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, EvidenceValue> entry in data)
        {
            if (!IsCamelCase(entry.Key))
                throw new ArgumentException($"Evidence data key '{entry.Key}' is not camelCase.", nameof(data));
            sorted.Add(entry.Key, entry.Value ?? throw new ArgumentException(
                $"Evidence data key '{entry.Key}' has no value: leave the key out.", nameof(data)));
        }

        Kind = kind;
        Source = source;
        Data = sorted.ToImmutable();
        Text = text;
    }

    /// <summary>A camelCase kind; an open set.</summary>
    public string Kind { get; }

    /// <summary>Where the fact comes from.</summary>
    public EvidenceSource Source { get; }

    /// <summary>The fact. Enumerates its keys in ordinal order.</summary>
    public IReadOnlyDictionary<string, EvidenceValue> Data { get; }

    /// <summary>One plain sentence derived from <see cref="Data"/>.</summary>
    public string Text { get; }

    /// <inheritdoc />
    public bool Equals(Evidence? other) =>
        other is not null
        && string.Equals(Kind, other.Kind, StringComparison.Ordinal)
        && Source == other.Source
        && string.Equals(Text, other.Text, StringComparison.Ordinal)
        && Data.SequenceEqual(other.Data);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as Evidence);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        HashCode hash = default;
        hash.Add(Kind, StringComparer.Ordinal);
        hash.Add(Source);
        hash.Add(Text, StringComparer.Ordinal);
        foreach (KeyValuePair<string, EvidenceValue> entry in Data)
        {
            hash.Add(entry.Key, StringComparer.Ordinal);
            hash.Add(entry.Value);
        }

        return hash.ToHashCode();
    }

    /// <inheritdoc />
    public override string ToString() => $"{Kind} ({Source}): {Text}";

    // ^[a-z][a-zA-Z0-9]*$, ASCII only.
    private static bool IsCamelCase(string value)
    {
        if (value.Length == 0 || !char.IsAsciiLetterLower(value[0]))
            return false;
        foreach (char c in value)
        {
            if (!char.IsAsciiLetterOrDigit(c))
                return false;
        }

        return true;
    }
}
