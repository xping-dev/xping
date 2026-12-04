// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Facts;

/// <summary>The facts of one test declaration in one version of one file (Spec 003 §3.2).</summary>
public sealed record TestFacts
{
    /// <summary>The canonical name of the declaring method (Spec 002 §4).</summary>
    public required string Name { get; init; }

    /// <summary>
    /// For a test in an abstract or base class: the classes it runs on that are declared in the
    /// same file, as the class part of a run name.
    /// </summary>
    public IReadOnlyList<string> ConcreteClasses { get; init; } = [];

    /// <summary>The resolved fingerprint (Spec 002 §6), when there is one.</summary>
    public string? Fingerprint { get; init; }

    /// <summary>Whether the test takes cases.</summary>
    public bool Parameterized { get; init; }

    /// <summary>The test framework, an open set (<c>xunit</c>, <c>pytest</c>, <c>jest</c>, …).</summary>
    public string? Framework { get; init; }

    /// <summary>The whole declaration, attributes and marker comments included.</summary>
    public required Span Span { get; init; }

    /// <summary>Set when the test stopped being a test but is still in the file (§3.8).</summary>
    public DisabledFact? Disabled { get; init; }

    /// <summary>Set when the test is skipped (§3.7).</summary>
    public SkipFact? Skip { get; init; }

    /// <summary>The assertions, in source order (§3.3).</summary>
    public IReadOnlyList<AssertionFact> Assertions { get; init; } = [];

    /// <summary>Calls that may assert but whose target isn't in this file (§3.3).</summary>
    public IReadOnlyList<HelperCall> HelperCalls { get; init; } = [];

    /// <summary>The time limits the test sets (§3.6). Empty: no timeout.</summary>
    public IReadOnlyList<TimeoutFact> Timeouts { get; init; } = [];

    /// <summary>The mocks the test creates (§3.4).</summary>
    public IReadOnlyList<MockFact> Mocks { get; init; } = [];

    /// <summary>The objects the test constructs (§3.5).</summary>
    public IReadOnlyList<ConstructionFact> Constructions { get; init; } = [];

    /// <summary>The weak guess at the class under test (§3.5).</summary>
    public ClassUnderTest? ClassUnderTest { get; init; }

    /// <summary>The inline suppressions that apply to the test (§7).</summary>
    public IReadOnlyList<SuppressionFact> Suppressions { get; init; } = [];

    /// <summary>The body's tokens and hash (§6.1).</summary>
    public BodyFacts? Body { get; init; }
}

/// <summary>A test that is still in the file but no longer a test (§3.8).</summary>
public sealed record DisabledFact
{
    /// <summary>How it was disabled; absent when a newer writer used a value this version doesn't know.</summary>
    public DisabledHow? How { get; init; }
}

/// <summary>How a test was disabled (§3.8).</summary>
public enum DisabledHow
{
    /// <summary>A comment block that parses as a test declaration.</summary>
    CommentedOut,

    /// <summary>A declaration in a region compiled out.</summary>
    Preprocessor,

    /// <summary>The test attribute was removed; the old side had it.</summary>
    AttributeRemoved,
}

/// <summary>A skipped test (§3.7).</summary>
public sealed record SkipFact
{
    /// <summary>How it is skipped; absent when a newer writer used a value this version doesn't know.</summary>
    public SkipHow? How { get; init; }

    /// <summary>Whether the skip depends on a condition.</summary>
    public bool Conditional { get; init; }

    /// <summary>
    /// Whether only some of the test's cases are skipped (a data row's skip, <c>[InlineData(…, Skip = "…")]</c>);
    /// false when the whole test is.
    /// </summary>
    public bool Cases { get; init; }

    /// <summary>The reason, verbatim apart from the language's quoting.</summary>
    public string? Reason { get; init; }

    /// <summary>Where the skip is written.</summary>
    public required Span Span { get; init; }
}

/// <summary>How a test is skipped (§3.7).</summary>
public enum SkipHow
{
    /// <summary>An attribute, annotation, decorator or <c>it.skip</c>.</summary>
    Attribute,

    /// <summary>NUnit's <c>[Explicit]</c>, xUnit v3's <c>Explicit = true</c>.</summary>
    Explicit,

    /// <summary>A skip call at run time (<c>Assert.Skip</c>, <c>pytest.skip()</c>).</summary>
    Runtime,

    /// <summary><c>Assert.Inconclusive</c>.</summary>
    Inconclusive,
}

/// <summary>An inline <c>xping:ignore</c> comment that applies to the test (§7).</summary>
public sealed record SuppressionFact
{
    /// <summary>The rule IDs it names.</summary>
    public IReadOnlyList<string> Rules { get; init; } = [];

    /// <summary>The reason; absent when the comment has none.</summary>
    public string? Reason { get; init; }

    /// <summary>The comment.</summary>
    public required Span Span { get; init; }
}

/// <summary>The test's body (§6.1).</summary>
public sealed record BodyFacts
{
    /// <summary><see cref="BodyHash.Of"/> of <see cref="Tokens"/>.</summary>
    public required string Hash { get; init; }

    /// <summary>The body's tokens, locals and parameters as <c>$</c>.</summary>
    public IReadOnlyList<string> Tokens { get; init; } = [];
}
