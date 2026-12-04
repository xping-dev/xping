// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Facts;

/// <summary>A time limit the test sets (Spec 003 §3.6).</summary>
public sealed record TimeoutFact
{
    /// <summary>
    /// Where the limit comes from, an open set: <c>frameworkAttribute</c>, <c>cancellationToken</c>,
    /// <c>waitAsync</c>, <c>wait</c>, <c>delayRace</c>, <c>elapsedAssertion</c>, <c>polling</c> (Spec 014).
    /// </summary>
    public required string Source { get; init; }

    /// <summary>The limit.</summary>
    public required TimeoutValue Value { get; init; }

    /// <summary>
    /// For an <c>elapsedAssertion</c> read from an assertion's upper bound: the elapsed operand's
    /// root, normalized as an assertion's <c>subject.root</c>, so XP001 can leave that bound to
    /// XP002 (Spec 014 §8.4). Null otherwise.
    /// </summary>
    public string? Subject { get; init; }

    /// <summary>Where it is set.</summary>
    public required Span Span { get; init; }

    /// <summary>The source, collapsed and cut (§2).</summary>
    public required string Text { get; init; }
}

/// <summary>A timeout's limit.</summary>
public sealed record TimeoutValue
{
    /// <summary>The kind of limit.</summary>
    public required TimeoutValueKind Kind { get; init; }

    /// <summary>For <see cref="TimeoutValueKind.Declared"/>: the limit in milliseconds.</summary>
    public double? Ms { get; init; }
}

/// <summary>Kinds of <see cref="TimeoutValue"/>.</summary>
public enum TimeoutValueKind
{
    /// <summary>A known number of milliseconds.</summary>
    Declared,

    /// <summary>An explicit unbounded limit.</summary>
    Infinite,

    /// <summary>A limit whose value couldn't be folded. Never compared.</summary>
    Unresolved,
}
