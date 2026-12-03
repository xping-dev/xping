// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Xping.Analyzers.CSharp;

/// <summary>
/// A test body's tokens (Spec 012 §8.2): source text, with locals and parameters as <c>$</c>, so a
/// renamed variable leaves the body equal. Syntax only.
/// </summary>
internal static class BodyTokens
{
    /// <summary>The placeholder for a local or a parameter.</summary>
    public const string Local = "$";

    /// <summary>Reads the tokens of a method's body.</summary>
    /// <param name="method">The method.</param>
    /// <returns>The tokens; null when the method has no body (<c>extern</c>, <c>partial</c>).</returns>
    public static IReadOnlyList<string>? Of(MethodDeclarationSyntax method)
    {
        ArgumentNullException.ThrowIfNull(method);

        IEnumerable<SyntaxToken> tokens;
        if (method.Body is { } block)
            tokens = block.DescendantTokens().Where(t => t != block.OpenBraceToken && t != block.CloseBraceToken);
        else if (method.ExpressionBody is { } arrow)
            tokens = arrow.Expression.DescendantTokens();
        else
            return null;

        HashSet<string> locals = Locals(method);
        return [.. tokens.Select(t => IsLocal(t, locals) ? Local : t.Text)];
    }

    private static HashSet<string> Locals(MethodDeclarationSyntax method)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (ParameterSyntax parameter in method.ParameterList.Parameters)
            names.Add(parameter.Identifier.ValueText);

        SyntaxNode? body = (SyntaxNode?)method.Body ?? method.ExpressionBody;
        foreach (SyntaxNode node in body?.DescendantNodes() ?? [])
        {
            SyntaxToken identifier = node switch
            {
                VariableDeclaratorSyntax v => v.Identifier,
                SingleVariableDesignationSyntax d => d.Identifier,
                ForEachStatementSyntax f => f.Identifier,
                CatchDeclarationSyntax c => c.Identifier,
                ParameterSyntax p => p.Identifier,
                FromClauseSyntax q => q.Identifier,
                LetClauseSyntax q => q.Identifier,
                JoinClauseSyntax q => q.Identifier,
                JoinIntoClauseSyntax q => q.Identifier,
                QueryContinuationSyntax q => q.Identifier,
                _ => default,
            };

            if (identifier.IsKind(SyntaxKind.IdentifierToken))
                names.Add(identifier.ValueText);
        }

        return names;
    }

    // An identifier with a local's name, unless it names a member: after `.`, `?.` or `->`, a named
    // argument label, or an object or `with` initializer member.
    private static bool IsLocal(SyntaxToken token, HashSet<string> locals)
    {
        if (!token.IsKind(SyntaxKind.IdentifierToken) || !locals.Contains(token.ValueText))
            return false;

        if (token.GetPreviousToken().Kind() is SyntaxKind.DotToken or SyntaxKind.MinusGreaterThanToken)
            return false;

        if (token.Parent is not IdentifierNameSyntax name)
            return true;

        return name.Parent switch
        {
            NameColonSyntax label when label.Name == name => false,
            AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax init } assignment
                when assignment.Left == name
                && init.Kind() is SyntaxKind.ObjectInitializerExpression or SyntaxKind.WithInitializerExpression => false,
            _ => true,
        };
    }
}
