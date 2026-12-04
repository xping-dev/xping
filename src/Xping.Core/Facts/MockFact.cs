// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Facts;

/// <summary>A mock the test creates or uses (Spec 003 §3.4, Spec 016 §5).</summary>
public sealed record MockFact
{
    /// <summary>The variable that holds it.</summary>
    public required string Variable { get; init; }

    /// <summary>The mocking library, an open set (<c>moq</c>, <c>jest</c>, …).</summary>
    public required string Library { get; init; }

    /// <summary>The mocked type as written, namespace and <c>global::</c> dropped.</summary>
    public required string Type { get; init; }

    /// <summary>Whether it is a partial mock over a real object.</summary>
    public bool Partial { get; init; }

    /// <summary>The members it configures.</summary>
    public IReadOnlyList<MockSetup> Setups { get; init; } = [];

    /// <summary>The creation, or the declarator or parameter of a member or parameter without one (Spec 016 §10).</summary>
    public required Span Span { get; init; }

    /// <summary>The source, collapsed and cut (§2).</summary>
    public required string Text { get; init; }
}

/// <summary>A configured member of a mock (§3.4).</summary>
public sealed record MockSetup
{
    /// <summary>The configured member.</summary>
    public required string Member { get; init; }

    /// <summary>The configured return, when there is one and it can be read.</summary>
    public ExpectedValue? Returns { get; init; }

    /// <summary>The setup.</summary>
    public required Span Span { get; init; }
}

/// <summary>An object the test constructs or uses (§3.5, Spec 016 §7).</summary>
public sealed record ConstructionFact
{
    /// <summary>The constructed type, as <see cref="MockFact.Type"/> writes types.</summary>
    public required string Type { get; init; }

    /// <summary>The variable that holds it, when there is one.</summary>
    public string? Variable { get; init; }

    /// <summary>How it is constructed.</summary>
    public required ConstructionVia Via { get; init; }

    /// <summary>
    /// Whether an acting call of the test runs on it (Spec 016 §9.3). Only analyzers that compute
    /// acting calls write it; one only passed into another construction is a dependency.
    /// </summary>
    public bool ActedOn { get; init; }

    /// <summary>The construction.</summary>
    public required Span Span { get; init; }
}

/// <summary>How an object is constructed.</summary>
public enum ConstructionVia
{
    /// <summary>A constructor call.</summary>
    New,

    /// <summary>A factory (<c>fixture.Create&lt;T&gt;()</c>).</summary>
    Factory,

    /// <summary>
    /// A local, parameter or member named like the system under test (<c>_sut</c>) with a declared
    /// type (Spec 016 §7.3).
    /// </summary>
    Declared,
}

/// <summary>The weak guess at the class under test (Q10, §3.5).</summary>
public sealed record ClassUnderTest
{
    /// <summary>The guessed type.</summary>
    public required string Type { get; init; }

    /// <summary>How sure the guess is.</summary>
    public required Confidence Confidence { get; init; }

    /// <summary>The signals behind it, in the enum's order.</summary>
    public IReadOnlyList<ClassUnderTestSignal> From { get; init; } = [];
}

/// <summary>How sure a guess is.</summary>
public enum Confidence
{
    /// <summary>Strong signals agree.</summary>
    High,

    /// <summary>Some signal.</summary>
    Medium,

    /// <summary>A weak signal.</summary>
    Low,
}

/// <summary>A signal behind <see cref="ClassUnderTest"/>, in the JSON form's fixed order.</summary>
public enum ClassUnderTestSignal
{
    /// <summary>The test class's name.</summary>
    Name,

    /// <summary>A construction in the test.</summary>
    Construction,

    /// <summary>The call the test acts through.</summary>
    ActingCall,
}
