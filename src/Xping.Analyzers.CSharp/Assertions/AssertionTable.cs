// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Assertions;

/// <summary>One library's assertion table (Spec 013 §5), as loaded and validated by <see cref="AssertionTables"/>.</summary>
internal sealed class AssertionTable
{
    /// <summary>The library, the first part of every matcher ID (<c>xunit</c>).</summary>
    public required string Library { get; init; }

    /// <summary>When its rows apply to a test (§4.2).</summary>
    public required TableWhen When { get; init; }

    /// <summary>The type names of its static entry points (<c>Assert</c>), §4.3.</summary>
    public required IReadOnlySet<string> StaticEntryPoints { get; init; }

    /// <summary>The attribute names of its attribute entry points (<c>ExpectedException</c>), §4.3.</summary>
    public IReadOnlySet<string> AttributeEntryPoints { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// The chain starts of its chain entry points (<c>Should</c> for <c>x.Should().Be(3)</c>), §4.3.
    /// A chain row's member is <c>Should().Be</c>; its first parameter takes the receiver.
    /// </summary>
    public IReadOnlySet<string> ChainEntryPoints { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// The name prefixes of its prefix entry points (<c>Should</c> for <c>x.ShouldBe(3)</c>), §4.3.
    /// A prefix row's member is the method name; its first parameter takes the receiver, as an
    /// extension method's <c>this</c> does.
    /// </summary>
    public IReadOnlySet<string> PrefixEntryPoints { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// The member names of its verification entry points (<c>Verify</c> for <c>mock.Verify(m =&gt; m.Send())</c>), §4.3.
    /// A row's member is the name; its first parameter takes the receiver (the mock).
    /// </summary>
    public IReadOnlySet<string> VerificationEntryPoints { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// The member names of its received-call entry points (<c>Received</c> for <c>sub.Received(2).Send()</c>), §4.3.
    /// A row's member is the name; its first parameter takes the receiver, and the member after the
    /// call is the verified one.
    /// </summary>
    public IReadOnlySet<string> ReceivedEntryPoints { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>
    /// Its call-to entry points (<c>A.CallTo</c> for <c>A.CallTo(() =&gt; fake.Send()).MustHaveHappened()</c>), §4.3,
    /// as <c>T.M</c>. A row's member is a link's name; its first parameter takes the call-to argument.
    /// </summary>
    public IReadOnlySet<string> CallToEntryPoints { get; init; } = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Its own assertion exception types, by type name (§11.3).</summary>
    public required IReadOnlySet<string> Exceptions { get; init; }

    /// <summary>The rows, in file order.</summary>
    public required IReadOnlyList<AssertionRow> Rows { get; init; }

    /// <summary>The rows by <see cref="AssertionRow.Member"/>.</summary>
    public required IReadOnlyDictionary<string, IReadOnlyList<AssertionRow>> ByMember { get; init; }

    /// <summary>The <c>constraints</c> sub-table (NUnit, §6.3), each row keyed by its path (<c>Is.EqualTo</c>).</summary>
    public IReadOnlyDictionary<string, AssertionRow> Constraints { get; init; } = new Dictionary<string, AssertionRow>(StringComparer.Ordinal);

    /// <summary>
    /// The <c>times</c> sub-table (Moq, FakeItEasy, §6.7, §6.9), each row keyed by its path
    /// (<c>Times.Exactly</c>). Its rows give the level of a row with a <c>times</c> parameter.
    /// </summary>
    public IReadOnlyDictionary<string, AssertionRow> Times { get; init; } = new Dictionary<string, AssertionRow>(StringComparer.Ordinal);

    /// <summary>Every row, sub-table rows included.</summary>
    public IEnumerable<AssertionRow> AllRows => Rows.Concat(Constraints.Values).Concat(Times.Values);
}

/// <summary>A table's <c>when</c> (§4.2): exactly one of its conditions is set.</summary>
/// <param name="Framework">The test framework the rows need (<c>xunit</c>).</param>
/// <param name="Always">The rows always apply: the entry points are distinctive.</param>
/// <param name="Using">The rows apply in a file with a <c>using</c> of this namespace or a sub-namespace.</param>
internal sealed record TableWhen(string? Framework, bool Always, string? Using);

/// <summary>One row of a table (§5.2).</summary>
internal sealed class AssertionRow
{
    /// <summary>The table it belongs to.</summary>
    public required string Library { get; init; }

    /// <summary>What the call looks like (<c>Assert.Equal</c>).</summary>
    public required string Member { get; init; }

    /// <summary>
    /// For a sub-table row, the member of the row that reads it (<c>Assert.That</c>): the matcher ID
    /// is then <c>library:Owner(Member)</c> (§5.4).
    /// </summary>
    public string? Owner { get; init; }

    /// <summary>Tells rows that share a member apart.</summary>
    public string? Qualifier { get; init; }

    /// <summary>What the call's type arguments are.</summary>
    public RowTypeArgs TypeArgs { get; init; }

    /// <summary>The parameters, in declaration order.</summary>
    public required IReadOnlyList<RowParameter> Parameters { get; init; }

    /// <summary>What about the subject it checks.</summary>
    public SubjectAspect Aspect { get; init; }

    /// <summary>The level; null when a condition, constraint or times parameter gives it, or on a container that asserts nothing itself.</summary>
    public AssertionLevel? Level { get; init; }

    /// <summary>A constant expected value the call implies, as source text.</summary>
    public string? Expected { get; init; }

    /// <summary>Numeric parameters the call implies without an argument (<c>Positive</c>: a lower bound of 0).</summary>
    public IReadOnlyList<ImpliedParameter> Implied { get; init; } = [];

    /// <summary>The members a lambda argument's body must call for this row; null when the row doesn't look.</summary>
    public IReadOnlyList<string>? LambdaCalls { get; init; }

    /// <summary>Assertion, container or not an assertion.</summary>
    public RowKind Kind { get; init; }

    /// <summary>On a container: its body runs once per element.</summary>
    public bool PerElement { get; init; }

    /// <summary>The matcher ID (§5.4).</summary>
    public string MatcherId => Owner is not null
        ? $"{Library}:{Owner}({Member})"
        : Qualifier is null ? $"{Library}:{Member}" : $"{Library}:{Member}({Qualifier})";

    /// <summary>The first parameter with the role, or null.</summary>
    /// <param name="role">The role.</param>
    /// <returns>The parameter.</returns>
    public RowParameter? WithRole(ParameterRoleKind role) => Parameters.FirstOrDefault(p => p.Role == role);

    /// <inheritdoc/>
    public override string ToString() => MatcherId;
}

/// <summary>One parameter of a row (§5.2).</summary>
internal sealed class RowParameter
{
    /// <summary>The library's parameter name, for named arguments.</summary>
    public required string Name { get; init; }

    /// <summary>What the argument is to the assertion.</summary>
    public required ParameterRoleKind Role { get; init; }

    /// <summary>The argument classes it takes (§5.3).</summary>
    public required IReadOnlySet<ArgumentClass> Accepts { get; init; }

    /// <summary>May be left out.</summary>
    public bool Optional { get; init; }

    /// <summary>A <c>params</c> array: takes the rest of the positional arguments.</summary>
    public bool IsParams { get; init; }

    /// <summary>On a bound: <c>&gt;</c> or <c>&lt;</c> rather than <c>&gt;=</c> or <c>&lt;=</c>.</summary>
    public bool Strict { get; init; }
}

/// <summary>A numeric parameter a row implies (§10.1): <c>Positive</c> is a strict lower bound of 0.</summary>
/// <param name="Role">A numeric role.</param>
/// <param name="Value">The value.</param>
/// <param name="Strict">On a bound: <c>&gt;</c> or <c>&lt;</c>.</param>
internal sealed record ImpliedParameter(ParameterRoleKind Role, double Value, bool Strict);

/// <summary>A row's <c>typeArgs</c> (§5.2).</summary>
internal enum RowTypeArgs
{
    /// <summary>No type argument written: the member isn't generic.</summary>
    None,

    /// <summary>Type arguments written or inferred; the row ignores them (<c>Equal&lt;T&gt;</c>, <c>Raises&lt;T&gt;</c>).</summary>
    Any,

    /// <summary>The one type argument is the expected value (<c>Throws&lt;T&gt;</c>); it must be written.</summary>
    Expected,
}

/// <summary>A row's <c>kind</c> (§5.2).</summary>
internal enum RowKind
{
    /// <summary>An assertion.</summary>
    Assertion,

    /// <summary>Holds assertions in its <c>body</c> lambdas (§11.2).</summary>
    Container,

    /// <summary>A skip, a pass or an assumption: no fact here (Spec 015 reads them).</summary>
    NotAnAssertion,
}

/// <summary>A parameter's role (§5.2).</summary>
internal enum ParameterRoleKind
{
    /// <summary>What the assertion checks.</summary>
    Subject,

    /// <summary>A boolean condition, read by §9.</summary>
    Condition,

    /// <summary>The expected value.</summary>
    Expected,

    /// <summary>The code that should throw (§8.3).</summary>
    Throws,

    /// <summary>The verified mock member (§8.4).</summary>
    Calls,

    /// <summary>A container's lambdas.</summary>
    Body,

    /// <summary>Spec 003's <c>tolerance</c>.</summary>
    Tolerance,

    /// <summary>Spec 003's <c>precision</c>.</summary>
    Precision,

    /// <summary>Spec 003's <c>exactCount</c>.</summary>
    ExactCount,

    /// <summary>Spec 003's <c>minCount</c>.</summary>
    MinCount,

    /// <summary>Spec 003's <c>maxCount</c>.</summary>
    MaxCount,

    /// <summary>Spec 003's <c>lowerBound</c>.</summary>
    LowerBound,

    /// <summary>Spec 003's <c>upperBound</c>.</summary>
    UpperBound,

    /// <summary>A <c>Times.…</c> argument, read through the <c>times</c> sub-table (§6.7, §6.9).</summary>
    Times,

    /// <summary>An NUnit constraint (§6.3).</summary>
    Constraint,

    /// <summary>Doesn't change the assertion's strength.</summary>
    Ignored,
}

/// <summary>The syntactic class of an argument (§5.3).</summary>
internal enum ArgumentClass
{
    /// <summary>An integer literal, optionally negated.</summary>
    Int,

    /// <summary>A real literal, optionally negated.</summary>
    Real,

    /// <summary>A string literal: regular, verbatim, raw or interpolated.</summary>
    String,

    /// <summary>The keyword <c>true</c>.</summary>
    True,

    /// <summary>The keyword <c>false</c>.</summary>
    False,

    /// <summary>A lambda or anonymous method.</summary>
    Lambda,

    /// <summary><c>TimeSpan.…</c> or <c>new TimeSpan(…)</c>.</summary>
    TimeSpan,

    /// <summary>Starts with <c>Is.</c>, <c>Has.</c>, <c>Does.</c>, <c>Throws.</c> or <c>Contains.</c>.</summary>
    Constraint,

    /// <summary>Starts with <c>Times.</c>.</summary>
    Times,

    /// <summary>Any other <c>new</c> expression.</summary>
    Creation,

    /// <summary>Anything else: its type is unknown.</summary>
    Other,
}
