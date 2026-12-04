// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Assertions;

/// <summary>
/// A same-file helper the extractor followed from one call site (Spec 013 §12.1–§12.2), handed to
/// Spec 014 §10 so the helper's timeouts are read once per call site, in the caller's terms.
/// </summary>
/// <param name="Method">The helper.</param>
/// <param name="CallSite">The call in the test.</param>
/// <param name="Scope">The helper's locals.</param>
/// <param name="Arguments">
/// Each helper parameter's argument, unsubstituted: the caller's syntax, or the parameter's own
/// default value; null for a parameter that can't be mapped.
/// </param>
internal sealed record FollowedHelper(
    MethodDeclarationSyntax Method,
    InvocationExpressionSyntax CallSite,
    LocalScope Scope,
    IReadOnlyDictionary<string, ExpressionSyntax?> Arguments);

/// <summary>A row's subject and the argument bound to its upper bound (Spec 014 §8.2), both unsubstituted.</summary>
/// <param name="Subject">The subject argument (an NUnit constraint's <c>actual</c>).</param>
/// <param name="Bound">The upper-bound argument.</param>
internal sealed record ElapsedBound(ExpressionSyntax Subject, ExpressionSyntax Bound);

/// <summary>What an assertion hands Spec 014 §8.2: its upper bounds, and its condition's comparisons.</summary>
/// <param name="Bounds">Row and constraint upper bounds.</param>
/// <param name="Comparisons">A condition's comparisons, not yet mirrored.</param>
internal sealed record ElapsedLimits(IReadOnlyList<ElapsedBound> Bounds, IReadOnlyList<ConditionComparison> Comparisons)
{
    /// <summary>No limits.</summary>
    public static ElapsedLimits None { get; } = new([], []);

    /// <summary>Whether there is nothing to read.</summary>
    public bool IsEmpty => Bounds.Count == 0 && Comparisons.Count == 0;

    /// <summary>Both sets, this one first.</summary>
    /// <param name="other">The other set.</param>
    /// <returns>The union, in order.</returns>
    public ElapsedLimits Concat(ElapsedLimits other)
    {
        ArgumentNullException.ThrowIfNull(other);
        if (other.IsEmpty)
            return this;
        return IsEmpty ? other : new ElapsedLimits([.. Bounds, .. other.Bounds], [.. Comparisons, .. other.Comparisons]);
    }
}

/// <summary>
/// One assertion a row recognized (not unrecognized), as Spec 013 §16's internal hook hands it to
/// Spec 014: its span node, its upper bounds (§8.2) and, for an NUnit <c>Assert.That</c>, its
/// constraint (§9's polling links).
/// </summary>
/// <param name="Node">The syntax the assertion's span covers (Spec 013 §13).</param>
/// <param name="Limits">Its upper bounds and condition comparisons.</param>
/// <param name="Constraint">The NUnit constraint argument, unsubstituted; null for none.</param>
/// <param name="Helper">The followed helper it is written in; null when it is in the test.</param>
/// <param name="Scopes">Where its names are looked up and helper parameters substituted.</param>
internal sealed record AssertionHook(
    SyntaxNode Node,
    ElapsedLimits Limits,
    ExpressionSyntax? Constraint,
    FollowedHelper? Helper,
    AssertionScopes Scopes);

/// <summary>
/// One assertion as Spec 013 §16's internal hook hands it to Spec 016 (§8.1, §9.3): where it is
/// written and, with a subject, the traced expression.
/// </summary>
/// <param name="Node">The syntax the assertion's span covers (Spec 013 §13).</param>
/// <param name="Helper">The followed helper it is written in; null when it is in the test.</param>
/// <param name="Scopes">Where its names are looked up.</param>
/// <param name="Root">
/// The subject's root after the swap, count folding, the condition's root and helper substitution;
/// for a <c>throws</c> subject, the throwing code. Null without a subject. It may be detached from the
/// tree (a substituted or normalized root): its names are looked up through <paramref name="Scopes"/>.
/// </param>
/// <param name="Aspect">The subject's aspect.</param>
internal sealed record AssertionSource(
    SyntaxNode Node,
    FollowedHelper? Helper,
    AssertionScopes Scopes,
    ExpressionSyntax? Root,
    SubjectAspect Aspect);
