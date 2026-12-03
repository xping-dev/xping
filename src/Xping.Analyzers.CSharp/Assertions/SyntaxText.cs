// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Span = Xping.Core.Facts.Span;

namespace Xping.Analyzers.CSharp.Assertions;

/// <summary>The text forms of syntax that facts use (Spec 013 §2, Spec 003 §2).</summary>
internal static class SyntaxText
{
    // Spec 003 §2: a fact's text is cut to this many UTF-16 code units, then '…' is appended.
    private const int MaxTextLength = 200;

    /// <summary>
    /// The normalized text (§2): the tokens, trivia dropped, joined with nothing except one space
    /// between two tokens that are both words (identifier, keyword or literal).
    /// </summary>
    /// <param name="node">The syntax.</param>
    /// <returns>The text.</returns>
    public static string Normalized(SyntaxNode node)
    {
        StringBuilder text = new();
        bool previousWord = false;
        foreach (SyntaxToken token in node.DescendantTokens())
        {
            if (token.IsMissing || token.Span.IsEmpty && token.Text.Length == 0)
                continue;
            bool word = IsWord(token);
            if (word && previousWord)
                text.Append(' ');
            text.Append(token.Text);
            previousWord = word;
        }

        return text.ToString();
    }

    /// <summary>The tokens joined with one space (§10.2's "anything else").</summary>
    /// <param name="node">The syntax.</param>
    /// <returns>The text.</returns>
    public static string Tokens(SyntaxNode node) =>
        string.Join(' ', node.DescendantTokens().Where(t => !t.IsMissing && t.Text.Length > 0).Select(t => t.Text));

    /// <summary>A fact's <c>text</c> (Spec 003 §2): the source at the span, whitespace runs collapsed, cut.</summary>
    /// <param name="tree">The tree the span is in.</param>
    /// <param name="span">The span.</param>
    /// <returns>The text.</returns>
    public static string FactText(SyntaxTree tree, TextSpan span)
    {
        string source = tree.GetText().ToString(span);
        StringBuilder text = new(source.Length);
        bool space = false;
        foreach (char c in source)
        {
            if (char.IsWhiteSpace(c))
            {
                space = true;
                continue;
            }

            if (space && text.Length > 0)
                text.Append(' ');
            space = false;
            text.Append(c);
        }

        return text.Length > MaxTextLength ? text.ToString(0, MaxTextLength) + "…" : text.ToString();
    }

    /// <summary>A span in Spec 003's form: 1-based lines and columns, the end exclusive.</summary>
    /// <param name="tree">The tree.</param>
    /// <param name="span">The span.</param>
    /// <returns>The span.</returns>
    public static Span SpanOf(SyntaxTree tree, TextSpan span)
    {
        FileLinePositionSpan lines = tree.GetLineSpan(span);
        return new Span
        {
            Line = lines.StartLinePosition.Line + 1,
            Column = lines.StartLinePosition.Character + 1,
            EndLine = lines.EndLinePosition.Line + 1,
            EndColumn = lines.EndLinePosition.Character + 1,
        };
    }

    /// <summary>The expression without outer parentheses and null-forgiving <c>!</c>.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The inner expression.</returns>
    public static ExpressionSyntax Strip(ExpressionSyntax expression)
    {
        while (true)
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax p:
                    expression = p.Expression;
                    break;
                case PostfixUnaryExpressionSyntax s when s.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                    expression = s.Operand;
                    break;
                default:
                    return expression;
            }
        }
    }

    /// <summary>The simple name a call invokes (<c>Equal</c> in <c>Assert.Equal&lt;T&gt;(…)</c>), or null.</summary>
    /// <param name="invocation">The call.</param>
    /// <returns>The name syntax.</returns>
    public static SimpleNameSyntax? InvokedName(InvocationExpressionSyntax invocation) => invocation.Expression switch
    {
        SimpleNameSyntax name => name,
        MemberAccessExpressionSyntax access => access.Name,
        MemberBindingExpressionSyntax binding => binding.Name,
        _ => null,
    };

    /// <summary>The rightmost identifier of a name or member access chain (<c>Assert</c> in <c>Xunit.Assert</c>), or null.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The identifier's text.</returns>
    public static string? TypeNameOf(ExpressionSyntax expression) => expression switch
    {
        SimpleNameSyntax name => name.Identifier.ValueText,
        MemberAccessExpressionSyntax access when IsNameChain(access.Expression) => access.Name.Identifier.ValueText,
        QualifiedNameSyntax qualified => qualified.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax alias => alias.Name.Identifier.ValueText,
        _ => null,
    };

    /// <summary>Whether the token is a word for <see cref="Normalized"/>: an identifier, keyword or literal.</summary>
    private static bool IsWord(SyntaxToken token)
    {
        SyntaxKind kind = token.Kind();
        return kind is SyntaxKind.IdentifierToken
            or SyntaxKind.NumericLiteralToken
            or SyntaxKind.StringLiteralToken
            or SyntaxKind.CharacterLiteralToken
            or SyntaxKind.Utf8StringLiteralToken
            or SyntaxKind.SingleLineRawStringLiteralToken
            or SyntaxKind.MultiLineRawStringLiteralToken
            or SyntaxKind.Utf8SingleLineRawStringLiteralToken
            or SyntaxKind.Utf8MultiLineRawStringLiteralToken
            || SyntaxFacts.IsKeywordKind(kind);
    }

    private static bool IsNameChain(ExpressionSyntax expression) => expression switch
    {
        SimpleNameSyntax => true,
        AliasQualifiedNameSyntax => true,
        MemberAccessExpressionSyntax access => IsNameChain(access.Expression),
        _ => false,
    };
}
