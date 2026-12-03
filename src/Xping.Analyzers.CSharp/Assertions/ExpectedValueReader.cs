// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Assertions;

/// <summary>An assertion's expected value (Spec 013 §10.2), with C#'s quoting.</summary>
internal static class ExpectedValueReader
{
    /// <summary>
    /// The expected value of an expression: a literal in its canonical form with
    /// <c>literal: true</c>, anything else as its tokens joined with one space, locals kept and
    /// never resolved.
    /// </summary>
    /// <param name="expression">The expected argument.</param>
    /// <returns>The value.</returns>
    public static ExpectedValue Of(ExpressionSyntax expression)
    {
        ArgumentNullException.ThrowIfNull(expression);

        ExpressionSyntax e = expression;
        while (e is ParenthesizedExpressionSyntax p)
            e = p.Expression;

        if (ConstantValues.NumericLiteral(e) is { } number)
            return Literal(number);

        switch (e)
        {
            case LiteralExpressionSyntax literal:
                switch (literal.Kind())
                {
                    case SyntaxKind.StringLiteralExpression:
                        return Literal(ExpectedValues.String(literal.Token.ValueText));
                    case SyntaxKind.CharacterLiteralExpression:
                        return Literal(ExpectedValues.Char(literal.Token.ValueText));
                    case SyntaxKind.TrueLiteralExpression:
                    case SyntaxKind.FalseLiteralExpression:
                    case SyntaxKind.NullLiteralExpression:
                    case SyntaxKind.DefaultLiteralExpression:
                        return Literal(literal.Token.Text);
                }

                break;
            case InterpolatedStringExpressionSyntax interpolated when interpolated.Contents.All(c => c is InterpolatedStringTextSyntax):
                {
                    StringBuilder value = new();
                    foreach (InterpolatedStringTextSyntax text in interpolated.Contents.Cast<InterpolatedStringTextSyntax>())
                        value.Append(text.TextToken.ValueText);
                    return Literal(ExpectedValues.String(value.ToString()));
                }

            case TypeOfExpressionSyntax type:
                // A type is its tokens (§10.2), so typeof(T) agrees with a type argument T.
                return OfType(type.Type);
        }

        return new ExpectedValue { Fingerprint = SyntaxText.Tokens(e) };
    }

    /// <summary>The expected value of a type (a type argument, §10.2): its tokens, not a literal.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The value.</returns>
    public static ExpectedValue OfType(TypeSyntax type)
    {
        ArgumentNullException.ThrowIfNull(type);
        return new ExpectedValue { Fingerprint = SyntaxText.Tokens(type) };
    }

    /// <summary>A literal expected value written in a table (<c>0</c>, <c>null</c>), read as source text.</summary>
    /// <param name="source">The source text.</param>
    /// <returns>The value.</returns>
    public static ExpectedValue OfSource(string source) => Of(SyntaxFactory.ParseExpression(source));

    private static ExpectedValue Literal(string fingerprint) => new() { Fingerprint = fingerprint, Literal = true };
}
