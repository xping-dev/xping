// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Facts;

/// <summary>One assertion in a test (Spec 003 §3.3).</summary>
public sealed record AssertionFact
{
    /// <summary>
    /// The table row that recognized it, <c>&lt;library&gt;:&lt;member or chain&gt;</c>. An open set.
    /// Absent, with <see cref="Level"/>, for an unrecognized assertion.
    /// </summary>
    public string? Matcher { get; init; }

    /// <summary>How strong it is; absent for an unrecognized assertion.</summary>
    public AssertionLevel? Level { get; init; }

    /// <summary>What it checks; absent when the analyzer can't tell.</summary>
    public AssertionSubject? Subject { get; init; }

    /// <summary>Its numeric parameters.</summary>
    public IReadOnlyList<NumericParameter> Parameters { get; init; } = [];

    /// <summary>The expected value; absent when the matcher has none.</summary>
    public ExpectedValue? Expected { get; init; }

    /// <summary>Where the subject's value comes from; absent when not computed.</summary>
    public ValueOrigin? ValueOrigin { get; init; }

    /// <summary>Where it sits; absent when none of its flags apply.</summary>
    public AssertionSite? Site { get; init; }

    /// <summary>The assertion.</summary>
    public required Span Span { get; init; }

    /// <summary>The source, collapsed and cut (§2). For messages only.</summary>
    public required string Text { get; init; }
}

/// <summary>How strong an assertion is (Q9), weakest first.</summary>
public enum AssertionLevel
{
    /// <summary>Checks nothing that can fail for a wrong value (<c>Assert.True(true)</c>, not-null).</summary>
    Trivial,

    /// <summary>Checks the shape (not empty, a type, any exception).</summary>
    Shape,

    /// <summary>Checks a range or a tolerance.</summary>
    Bounded,

    /// <summary>Checks one exact value.</summary>
    Exact,
}

/// <summary>What an assertion checks (§3.3).</summary>
public sealed record AssertionSubject
{
    /// <summary>The checked expression, normalized, local names kept. Rules compare it ordinal.</summary>
    public required string Root { get; init; }

    /// <summary>What about the root is checked; for messages.</summary>
    public SubjectAspect? Aspect { get; init; }
}

/// <summary>What about a subject an assertion checks.</summary>
public enum SubjectAspect
{
    /// <summary>Its value.</summary>
    Value,

    /// <summary>Its element count.</summary>
    Count,

    /// <summary>That calling it throws.</summary>
    Throws,

    /// <summary>That a mock's member was called.</summary>
    Calls,
}

/// <summary>A numeric parameter of an assertion (§3.3).</summary>
public sealed record NumericParameter
{
    /// <summary>What it controls, which says which way is looser (§6.2).</summary>
    public required ParameterRole Role { get; init; }

    /// <summary>The value.</summary>
    public required double Value { get; init; }
}

/// <summary>What a numeric parameter controls, in the order the JSON form sorts them.</summary>
public enum ParameterRole
{
    /// <summary>An allowed difference; larger is looser.</summary>
    Tolerance,

    /// <summary>Decimal places compared; fewer is looser.</summary>
    Precision,

    /// <summary>An exact call or element count; a change is changed, not looser.</summary>
    ExactCount,

    /// <summary>A minimum count; smaller is looser.</summary>
    MinCount,

    /// <summary>A maximum count; larger is looser.</summary>
    MaxCount,

    /// <summary>A lower bound; smaller is looser.</summary>
    LowerBound,

    /// <summary>An upper bound; larger is looser.</summary>
    UpperBound,
}

/// <summary>An expected value (§3.3), also a mock setup's configured return (§3.4).</summary>
public sealed record ExpectedValue
{
    /// <summary>The normalized expression (§6.3, §6.4), local names kept.</summary>
    public required string Fingerprint { get; init; }

    /// <summary>Whether the expression is a single literal.</summary>
    public bool Literal { get; init; }

    /// <summary>
    /// When the expression is a name the language's constant lookup folds to one literal (§3.3), that
    /// literal, normalized. Absent otherwise, and always on a setup's return.
    /// </summary>
    public string? Resolved { get; init; }
}

/// <summary>Where an assertion's subject gets its value, inside the test (Q10, §3.3).</summary>
public sealed record ValueOrigin
{
    /// <summary>The kind of origin.</summary>
    public required ValueOriginKind Kind { get; init; }

    /// <summary>For <see cref="ValueOriginKind.MockReturn"/>: the variable holding the mock.</summary>
    public string? Mock { get; init; }
}

/// <summary>Kinds of <see cref="ValueOrigin"/>.</summary>
public enum ValueOriginKind
{
    /// <summary>A member of a mock with a setup that configures a return, which the analyzer saw (Spec 016 §8.3).</summary>
    MockReturn,

    /// <summary>A call or construction whose value isn't traced to a mock's handle or setup (Spec 016 §8.3).</summary>
    RealCall,

    /// <summary>A literal.</summary>
    Literal,

    /// <summary>The analyzer looked and couldn't tell.</summary>
    Unknown,
}

/// <summary>Where an assertion sits (§3.3).</summary>
public sealed record AssertionSite
{
    /// <summary>A <c>catch</c> around it catches its exception and doesn't rethrow.</summary>
    public bool Swallowed { get; init; }

    /// <summary>It is inside a loop.</summary>
    public bool InLoop { get; init; }

    /// <summary>The helper in the same file that holds it, when it came from one.</summary>
    public string? ViaHelper { get; init; }

    /// <summary>Whether none of the flags apply.</summary>
    internal bool IsEmpty => !Swallowed && !InLoop && ViaHelper is null;
}

/// <summary>A call to a possible assertion helper not declared in this file (§3.3).</summary>
public sealed record HelperCall
{
    /// <summary>The called method's name.</summary>
    public required string Name { get; init; }

    /// <summary>The call.</summary>
    public required Span Span { get; init; }
}
