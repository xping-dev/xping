// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Analyzers.CSharp.Assertions;
using Xping.Analyzers.CSharp.Timeouts;

namespace Xping.Analyzers.CSharp.Skips;

/// <summary>
/// Folds a skip argument to a string, <c>null</c> or a <c>bool</c> (Spec 015 §6, §4.3): literals,
/// <c>+</c> of strings, and names through Spec 014 §5.2's lookup. Anything else is unresolved.
/// </summary>
internal sealed class ArgumentValues
{
    // Spec 014 §5.2: a value may pass through at most this many names.
    private const int MaxNames = 8;

    private readonly NameLookup _lookup;

    /// <summary>Prepares folding for one tree.</summary>
    /// <param name="file">The tree's declarations.</param>
    public ArgumentValues(AssertionFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        _lookup = new NameLookup(file);
    }

    /// <summary>Folds an argument.</summary>
    /// <param name="expression">The argument.</param>
    /// <param name="scope">The method whose locals its names may be; null outside a method body.</param>
    /// <returns>The value.</returns>
    public Folded Fold(ExpressionSyntax expression, FoldScope? scope)
    {
        ArgumentNullException.ThrowIfNull(expression);
        return Fold(expression, scope, []);
    }

    private Folded Fold(ExpressionSyntax expression, FoldScope? scope, HashSet<SyntaxNode> open)
    {
        switch (SyntaxText.Strip(expression))
        {
            case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression):
                return Folded.String(literal.Token.ValueText);
            case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.NullLiteralExpression):
                return Folded.Null;
            case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.TrueLiteralExpression):
                return Folded.Bool(true);
            case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.FalseLiteralExpression):
                return Folded.Bool(false);
            case InterpolatedStringExpressionSyntax interpolated when interpolated.Contents.All(c => c is InterpolatedStringTextSyntax):
                {
                    StringBuilder text = new();
                    foreach (InterpolatedStringTextSyntax part in interpolated.Contents.Cast<InterpolatedStringTextSyntax>())
                        text.Append(part.TextToken.ValueText);

                    // The token's value keeps a non-raw string's doubled braces; a raw string has none.
                    if (interpolated.StringStartToken.Kind() is SyntaxKind.InterpolatedStringStartToken or SyntaxKind.InterpolatedVerbatimStringStartToken)
                    {
                        text.Replace("{{", "{", 0, text.Length);
                        text.Replace("}}", "}", 0, text.Length);
                    }

                    return Folded.String(text.ToString());
                }

            case BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AddExpression):
                {
                    Folded left = Fold(binary.Left, scope, open);
                    Folded right = Fold(binary.Right, scope, open);

                    // C# joins a null string as "".
                    return left.Kind is FoldedKind.String or FoldedKind.Null && right.Kind is FoldedKind.String or FoldedKind.Null
                        && (left.Kind == FoldedKind.String || right.Kind == FoldedKind.String)
                            ? Folded.String(left.Text + right.Text)
                            : Folded.Unresolved;
                }

            case IdentifierNameSyntax or MemberAccessExpressionSyntax:
                {
                    ExpressionSyntax name = SyntaxText.Strip(expression);
                    if (_lookup.Find(name, scope) is not { } found)
                        return Folded.Unresolved;
                    if (found.Declaration is { } declaration && (open.Count >= MaxNames || !open.Add(declaration)))
                        return Folded.Unresolved;

                    Folded value = Fold(found.Value, found.Scope, open);
                    if (found.Declaration is { } entered)
                        open.Remove(entered);
                    return value;
                }

            default:
                return Folded.Unresolved;
        }
    }
}

/// <summary>The kind of a <see cref="Folded"/> value.</summary>
internal enum FoldedKind
{
    /// <summary>Not folded.</summary>
    Unresolved,

    /// <summary>A string.</summary>
    String,

    /// <summary><c>null</c>.</summary>
    Null,

    /// <summary>A <c>bool</c>.</summary>
    Bool,
}

/// <summary>A folded argument.</summary>
/// <param name="Kind">Its kind.</param>
/// <param name="Text">A string's value.</param>
/// <param name="Flag">A bool's value.</param>
internal readonly record struct Folded(FoldedKind Kind, string? Text, bool Flag)
{
    /// <summary>Not folded.</summary>
    public static Folded Unresolved { get; } = new(FoldedKind.Unresolved, null, false);

    /// <summary><c>null</c>.</summary>
    public static Folded Null { get; } = new(FoldedKind.Null, null, false);

    /// <summary>A string.</summary>
    /// <param name="text">The value.</param>
    /// <returns>The value.</returns>
    public static Folded String(string text) => new(FoldedKind.String, text, false);

    /// <summary>A bool.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The value.</returns>
    public static Folded Bool(bool value) => new(FoldedKind.Bool, null, value);
}
