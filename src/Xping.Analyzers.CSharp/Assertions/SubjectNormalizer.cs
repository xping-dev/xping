// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Xping.Analyzers.CSharp.Assertions;

/// <summary>An assertion's subject (Spec 013 §8): roots, count folding, and the code a throws assertion runs.</summary>
internal static class SubjectNormalizer
{
    private static readonly HashSet<string> CountProperties = new(StringComparer.Ordinal) { "Count", "Length", "LongLength" };
    private static readonly HashSet<string> CountMethods = new(StringComparer.Ordinal) { "Count", "LongCount" };

    /// <summary>
    /// The root (§8.1): <c>this.</c> and <c>base.</c>, the null-forgiving <c>!</c> and <c>global::</c>
    /// dropped everywhere, outer parentheses dropped; a lambda is its body. Names keep the
    /// annotations of the syntax they replace, so constants are still looked up in the right scope.
    /// </summary>
    /// <param name="expression">The subject argument.</param>
    /// <returns>The root's syntax.</returns>
    public static ExpressionSyntax Root(ExpressionSyntax expression)
    {
        ArgumentNullException.ThrowIfNull(expression);
        expression = SyntaxText.Strip(expression);
        if (expression is LambdaExpressionSyntax { ExpressionBody: { } body })
            expression = SyntaxText.Strip(body);

        ExpressionSyntax rewritten = (ExpressionSyntax)new RootRewriter().Visit(expression);
        return SyntaxText.Strip(rewritten);
    }

    /// <summary>
    /// Count folding (§8.2): a root ending in <c>.Count</c>, <c>.Length</c>, <c>.LongLength</c>,
    /// <c>.Count()</c> or <c>.LongCount()</c> (after <c>.</c> or <c>?.</c>) is its receiver.
    /// </summary>
    /// <param name="root">A root from <see cref="Root"/>.</param>
    /// <returns>The receiver, or null when the root doesn't end in a count member.</returns>
    public static ExpressionSyntax? FoldCount(ExpressionSyntax root)
    {
        ArgumentNullException.ThrowIfNull(root);
        switch (root)
        {
            case MemberAccessExpressionSyntax access when IsCountProperty(access.Name):
                return access.Expression;
            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access, ArgumentList.Arguments.Count: 0 } when IsCountMethod(access.Name):
                return access.Expression;
            case ConditionalAccessExpressionSyntax conditional:
                {
                    ExpressionSyntax tail = conditional.WhenNotNull;
                    switch (tail)
                    {
                        case MemberBindingExpressionSyntax binding when IsCountProperty(binding.Name):
                        case InvocationExpressionSyntax { Expression: MemberBindingExpressionSyntax binding2, ArgumentList.Arguments.Count: 0 } when IsCountMethod(binding2.Name):
                            return conditional.Expression;
                        case MemberAccessExpressionSyntax access when IsCountProperty(access.Name):
                            return conditional.WithWhenNotNull(access.Expression);
                        case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access, ArgumentList.Arguments.Count: 0 } when IsCountMethod(access.Name):
                            return conditional.WithWhenNotNull(access.Expression);
                    }

                    return null;
                }

            default:
                return null;
        }
    }

    /// <summary>
    /// The code a <c>throws</c> argument runs (§8.3): a lambda's expression body, or the one
    /// expression statement of its block; a local delegate's lambda, one level; a leading
    /// <c>await</c> dropped. Anything else is the argument itself.
    /// </summary>
    /// <param name="argument">The argument.</param>
    /// <param name="scopes">Where a delegate local is looked up.</param>
    /// <returns>The root, or null when the code isn't one expression.</returns>
    public static ExpressionSyntax? ThrowingCode(ExpressionSyntax argument, AssertionScopes scopes)
    {
        ArgumentNullException.ThrowIfNull(argument);
        ArgumentNullException.ThrowIfNull(scopes);

        ExpressionSyntax stripped = SyntaxText.Strip(argument);
        if (stripped is IdentifierNameSyntax name
            && !AssertionScopes.IsUnmapped(name)
            && scopes.ScopeOf(name).Unchanged(name.Identifier.ValueText) is { Initializer.Value: { } initializer }
            && SyntaxText.Strip(initializer) is AnonymousFunctionExpressionSyntax)
        {
            stripped = SyntaxText.Strip(initializer);
        }

        if (stripped is AnonymousFunctionExpressionSyntax function)
        {
            ExpressionSyntax? body = function.ExpressionBody
                ?? (function.Block is { Statements: [ExpressionStatementSyntax only] } ? only.Expression : null);
            if (body is null)
                return null;
            stripped = SyntaxText.Strip(body);
        }

        if (stripped is AwaitExpressionSyntax awaited)
            stripped = awaited.Expression;

        return Root(stripped);
    }

    private static bool IsCountProperty(SimpleNameSyntax name) =>
        name is IdentifierNameSyntax && CountProperties.Contains(name.Identifier.ValueText);

    private static bool IsCountMethod(SimpleNameSyntax name) =>
        name is IdentifierNameSyntax && CountMethods.Contains(name.Identifier.ValueText);

    private sealed class RootRewriter : CSharpSyntaxRewriter
    {
        public override SyntaxNode? VisitMemberAccessExpression(MemberAccessExpressionSyntax node)
        {
            if (node.Expression is ThisExpressionSyntax or BaseExpressionSyntax && node.IsKind(SyntaxKind.SimpleMemberAccessExpression))
                return node.CopyAnnotationsTo(((SimpleNameSyntax)Visit(node.Name)).WithoutTrivia());
            return base.VisitMemberAccessExpression(node);
        }

        public override SyntaxNode? VisitPostfixUnaryExpression(PostfixUnaryExpressionSyntax node)
        {
            if (node.IsKind(SyntaxKind.SuppressNullableWarningExpression))
                return node.CopyAnnotationsTo((ExpressionSyntax)Visit(node.Operand));
            return base.VisitPostfixUnaryExpression(node);
        }

        public override SyntaxNode? VisitAliasQualifiedName(AliasQualifiedNameSyntax node)
        {
            if (node.Alias.Identifier.IsKind(SyntaxKind.GlobalKeyword))
                return node.CopyAnnotationsTo((SimpleNameSyntax)Visit(node.Name));
            return base.VisitAliasQualifiedName(node);
        }

        // Parentheses around a name, member access, element access or call never change what the
        // code means, so `(_cart.Items[0]).Sku` and `_cart.Items[0].Sku` share a root.
        public override SyntaxNode? VisitParenthesizedExpression(ParenthesizedExpressionSyntax node)
        {
            ExpressionSyntax inner = (ExpressionSyntax)Visit(node.Expression);
            return inner is SimpleNameSyntax or MemberAccessExpressionSyntax or ElementAccessExpressionSyntax or InvocationExpressionSyntax
                ? node.CopyAnnotationsTo(inner.WithTriviaFrom(node))
                : node.WithExpression(inner);
        }
    }
}
