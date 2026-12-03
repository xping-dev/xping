// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Assertions;

/// <summary>Picks the <see cref="LocalScope"/> a name in an expression is looked up in.</summary>
/// <param name="node">The name.</param>
/// <returns>The scope.</returns>
internal delegate LocalScope ScopeOf(SyntaxNode node);

/// <summary>
/// What a constant is (Spec 013 §7.3), shared with Spec 016's <c>valueOrigin: literal</c>, and the
/// numeric value of a constant (§10.1).
/// </summary>
internal static class ConstantValues
{
    // A chain of constant locals deeper than this isn't followed: real code has one or two links.
    private const int MaxDepth = 8;

    /// <summary>
    /// Whether the expression is constant: a literal; <c>nameof</c>, <c>typeof</c>, <c>sizeof</c>;
    /// a unary, binary, conditional, parenthesized or cast expression of constants; or a local
    /// with a constant initializer that is never written again.
    /// </summary>
    /// <param name="expression">The expression.</param>
    /// <param name="scopeOf">Where its names are looked up.</param>
    /// <returns>True when it is constant.</returns>
    public static bool IsConstant(ExpressionSyntax expression, ScopeOf scopeOf)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(scopeOf);
        return IsConstant(expression, scopeOf, 0);
    }

    /// <summary>
    /// The value of a numeric constant (§10.1): a numeric literal, a negated one, or a local whose
    /// initializer is one, never written again. The language suffix is dropped and the digits go
    /// through <see cref="ExpectedValues.Number"/>.
    /// </summary>
    /// <param name="expression">The expression.</param>
    /// <param name="scopeOf">Where its names are looked up.</param>
    /// <returns>The value, or null when it isn't a numeric constant.</returns>
    public static double? Number(ExpressionSyntax expression, ScopeOf scopeOf)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(scopeOf);
        return NumberText(expression, scopeOf, 0) is { } text
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            && double.IsFinite(value)
                ? value
                : null;
    }

    /// <summary>
    /// The canonical text of a numeric literal, or a negated one (§10.2): the suffix dropped as C#'s
    /// grammar defines it, then <see cref="ExpectedValues.Number"/>. Not resolved through locals.
    /// </summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The text, or null when it isn't one.</returns>
    public static string? NumericLiteral(ExpressionSyntax expression)
    {
        ArgumentNullException.ThrowIfNull(expression);
        expression = Unparenthesized(expression);
        bool negative = false;
        if (expression is PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.UnaryMinusExpression } minus)
        {
            negative = true;
            expression = Unparenthesized(minus.Operand);
        }

        if (expression is not LiteralExpressionSyntax literal || !literal.IsKind(SyntaxKind.NumericLiteralExpression))
            return null;

        string digits = WithoutSuffix(literal.Token);
        return ExpectedValues.Number(negative ? "-" + digits : digits);
    }

    private static bool IsConstant(ExpressionSyntax expression, ScopeOf scopeOf, int depth)
    {
        if (depth > MaxDepth || AssertionScopes.IsUnmapped(expression))
            return false;

        switch (expression)
        {
            case LiteralExpressionSyntax:
            case TypeOfExpressionSyntax:
            case SizeOfExpressionSyntax:
            case DefaultExpressionSyntax:
                return true;
            case InterpolatedStringExpressionSyntax interpolated:
                return interpolated.Contents.All(c => c is InterpolatedStringTextSyntax);
            case InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "nameof" } }:
                return true;
            case ParenthesizedExpressionSyntax p:
                return IsConstant(p.Expression, scopeOf, depth);
            case CheckedExpressionSyntax c:
                return IsConstant(c.Expression, scopeOf, depth);
            case CastExpressionSyntax cast:
                return IsConstant(cast.Expression, scopeOf, depth);
            case PrefixUnaryExpressionSyntax unary when unary.Kind() is SyntaxKind.UnaryMinusExpression
                or SyntaxKind.UnaryPlusExpression or SyntaxKind.LogicalNotExpression or SyntaxKind.BitwiseNotExpression:
                return IsConstant(unary.Operand, scopeOf, depth);
            case BinaryExpressionSyntax binary when binary.Kind() is SyntaxKind.IsExpression or SyntaxKind.AsExpression:
                return IsConstant(binary.Left, scopeOf, depth);
            case BinaryExpressionSyntax binary:
                return IsConstant(binary.Left, scopeOf, depth) && IsConstant(binary.Right, scopeOf, depth);
            case ConditionalExpressionSyntax conditional:
                return IsConstant(conditional.Condition, scopeOf, depth)
                    && IsConstant(conditional.WhenTrue, scopeOf, depth)
                    && IsConstant(conditional.WhenFalse, scopeOf, depth);
            case IdentifierNameSyntax name:
                {
                    LocalScope scope = scopeOf(name);
                    if (scope.Unchanged(name.Identifier.ValueText) is not { Initializer.Value: { } initializer })
                        return false;

                    // The initializer is in the scope's own body: its names are that scope's.
                    return IsConstant(initializer, _ => scope, depth + 1);
                }

            default:
                return false;
        }
    }

    private static string? NumberText(ExpressionSyntax expression, ScopeOf scopeOf, int depth)
    {
        if (depth > MaxDepth || AssertionScopes.IsUnmapped(expression))
            return null;

        if (NumericLiteral(expression) is { } literal)
            return literal;

        if (Unparenthesized(expression) is not IdentifierNameSyntax name)
            return null;

        LocalScope scope = scopeOf(name);
        return scope.Unchanged(name.Identifier.ValueText) is { Initializer.Value: { } initializer }
            ? NumberText(initializer, _ => scope, depth + 1)
            : null;
    }

    // §10.2: `u`, `l`, `ul`, `lu` on any integer literal; `f`, `d`, `m` only on a real one, so the
    // `D` of `0xFD` is a digit. The token's value says which it is.
    private static string WithoutSuffix(SyntaxToken token)
    {
        string text = token.Text;
        return token.Value switch
        {
            float or double or decimal when text.Length > 1 && text[^1] is 'f' or 'F' or 'd' or 'D' or 'm' or 'M' => text[..^1],
            float or double or decimal => text,
            _ => text.TrimEnd('u', 'U', 'l', 'L'),
        };
    }

    private static ExpressionSyntax Unparenthesized(ExpressionSyntax expression)
    {
        while (expression is ParenthesizedExpressionSyntax p)
            expression = p.Expression;
        return expression;
    }
}
