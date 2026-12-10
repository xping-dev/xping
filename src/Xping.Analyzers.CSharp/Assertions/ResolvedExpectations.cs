// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Analyzers.CSharp.Timeouts;

namespace Xping.Analyzers.CSharp.Assertions;

/// <summary>
/// The literal behind an expected value written as a name (Spec 014 §8.5, for XP009): <c>N</c> or
/// <c>T.N</c> through Spec 014 §5.2's lookup, when it ends at one literal. No arithmetic, no calls.
/// </summary>
internal sealed class ResolvedExpectations
{
    // Spec 014 §5.2: a value may pass through at most this many names.
    private const int MaxNames = 8;

    private readonly SyntaxTree _tree;
    private readonly NameLookup _lookup;

    /// <summary>Prepares the lookup for one tree.</summary>
    /// <param name="file">The tree's declarations.</param>
    public ResolvedExpectations(AssertionFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        _tree = file.Tree;
        _lookup = new NameLookup(file);
    }

    /// <summary>The normalized literal an expected argument's name holds.</summary>
    /// <param name="expected">The argument, in the caller's terms: it may be detached (Spec 013 §12.2).</param>
    /// <param name="own">The locals of the method the assertion is written in.</param>
    /// <param name="helper">The followed helper it is written in; null when it is in the test.</param>
    /// <param name="caller">The helper's caller's locals; null when it is in the test.</param>
    /// <returns>The literal; null when the argument isn't a name or doesn't end at one literal.</returns>
    public string? Find(ExpressionSyntax expected, LocalScope own, FollowedHelper? helper, LocalScope? caller)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(own);
        if (Attached(Unparenthesized(expected)) is not { } expression)
            return null;

        FoldScope? scope = ScopeOf(expression, own, helper, caller);
        HashSet<SyntaxNode> passed = [];
        while (true)
        {
            if (_lookup.Find(expression, scope) is not { } found)
                return null;
            if (found.Declaration is { } declaration && (passed.Count >= MaxNames || !passed.Add(declaration)))
                return null;
            if (ExpectedValueReader.Of(found.Value) is { Literal: true } literal)
                return literal.Fingerprint;

            expression = Unparenthesized(found.Value);
            scope = found.Scope;
        }
    }

    // A substituted name is looked up where it was written; one that isn't in the tree, nowhere.
    private ExpressionSyntax? Attached(ExpressionSyntax expression)
    {
        if (expression is not (IdentifierNameSyntax or MemberAccessExpressionSyntax))
            return null;
        if (expression.SyntaxTree == _tree)
            return expression;
        if (AssertionScopes.OriginalNameSpan(expression) is not { } span)
            return null;

        SyntaxNode root = _tree.GetRoot();
        return root.FullSpan.Contains(span)
            && root.FindNode(span, getInnermostNodeForTie: true) is ExpressionSyntax written
            && written.Span == span
                ? written
                : null;
    }

    // Where a name in the tree is looked up (Spec 014 §10): a helper's own syntax in the helper, a
    // parameter's default value in the helper's class, anything else in the caller.
    private static FoldScope? ScopeOf(ExpressionSyntax expression, LocalScope own, FollowedHelper? helper, LocalScope? caller)
    {
        if (helper is null || caller is null)
            return new FoldScope(own);

        FoldScope outer = new(caller);
        if (!helper.Method.Span.Contains(expression.Span))
            return outer;
        return helper.Method.ParameterList.Span.Contains(expression.Span) ? null : new FoldScope(helper, outer);
    }

    private static ExpressionSyntax Unparenthesized(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax p)
            expression = p.Expression;
        return expression;
    }
}
