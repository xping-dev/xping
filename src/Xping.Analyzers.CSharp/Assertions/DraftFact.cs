// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Assertions;

/// <summary>An assertion's facts before the cross-library rules of Spec 013 §7 run on them.</summary>
internal sealed class DraftFact
{
    /// <summary>The level the row or condition form gives.</summary>
    public required AssertionLevel Level { get; set; }

    /// <summary>The root's syntax, normalized and count-folded (§8); null without a subject.</summary>
    public ExpressionSyntax? Root { get; private set; }

    /// <summary>The root before count folding, for the same-text check (§7.3).</summary>
    public ExpressionSyntax? Unfolded { get; private set; }

    /// <summary>What about the root is checked.</summary>
    public SubjectAspect Aspect { get; set; }

    /// <summary>The numeric parameters.</summary>
    public List<DraftParameter> Parameters { get; init; } = [];

    /// <summary>The expected value.</summary>
    public ExpectedValue? Expected { get; set; }

    /// <summary>The expected argument's syntax, for the same-text check; null for an implied value.</summary>
    public ExpressionSyntax? ExpectedSyntax { get; set; }

    /// <summary>A throws assertion whose expected value is its exception type (§7.2 rule 2).</summary>
    public bool ExpectsExceptionType { get; set; }

    /// <summary>The normalized root text, or null.</summary>
    public string? RootText => Root is null ? null : SyntaxText.Normalized(Root);

    /// <summary>
    /// Sets the subject from an argument (§8.1, §8.2). An argument with a parameter that couldn't be
    /// mapped (§12.2) leaves the subject out.
    /// </summary>
    /// <param name="subject">The subject's syntax.</param>
    /// <param name="fold">Whether count folding may apply.</param>
    public void SetSubject(ExpressionSyntax? subject, bool fold)
    {
        if (subject is null || AssertionScopes.IsUnmapped(subject))
        {
            Root = null;
            Unfolded = null;
            return;
        }

        ExpressionSyntax root = SubjectNormalizer.Root(subject);
        Unfolded = root;
        if (fold && SubjectNormalizer.FoldCount(root) is { } collection)
        {
            root = SubjectNormalizer.Root(collection);
            Aspect = SubjectAspect.Count;
        }

        Root = root;
    }

    /// <summary>Sets a root that is already normalized (a throws subject, §8.3).</summary>
    /// <param name="root">The root.</param>
    public void SetRoot(ExpressionSyntax? root)
    {
        Root = root is null || AssertionScopes.IsUnmapped(root) ? null : root;
        Unfolded = Root;
    }

    /// <summary>Sets the expected value from an argument; one with an unmapped parameter leaves it out.</summary>
    /// <param name="expected">The argument.</param>
    public void SetExpected(ExpressionSyntax? expected)
    {
        ExpectedSyntax = expected;
        Expected = expected is null || AssertionScopes.IsUnmapped(expected) ? null : ExpectedValueReader.Of(expected);
    }
}

/// <summary>A numeric parameter with its strictness, which only §7.2 rule 3 reads.</summary>
/// <param name="Role">The role.</param>
/// <param name="Value">The value.</param>
/// <param name="Strict">For a bound: <c>&gt;</c> or <c>&lt;</c>.</param>
internal sealed record DraftParameter(ParameterRole Role, double Value, bool Strict);
