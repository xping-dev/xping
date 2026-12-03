// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Xping.Analyzers.CSharp;

/// <summary>
/// Parses one C# file under policy P4 (Spec 012 §3): once with no preprocessor symbols and, when the
/// file has an <c>#if</c> or <c>#elif</c>, once more with every symbol its conditions name.
/// </summary>
internal static class CSharpParser
{
    // An active #error is the usual "#else #error Unsupported framework" fallback, live in the
    // no-symbols tree; it says nothing about the shape of the code.
    private const string ErrorDirective = "CS1029";

    private static readonly CSharpParseOptions NoSymbols = new(
        LanguageVersion.Preview, DocumentationMode.None, SourceCodeKind.Regular);

    /// <summary>Parses the text.</summary>
    /// <param name="text">The file's text.</param>
    /// <param name="cancellationToken">Cancels the parse.</param>
    /// <returns>Both trees, and whether either has a syntax error.</returns>
    public static ParsedSource Parse(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);

        SyntaxTree first = CSharpSyntaxTree.ParseText(text, NoSymbols, cancellationToken: cancellationToken);
        SyntaxTree? second = null;
        if (first.GetRoot(cancellationToken).ContainsDirectives && HasConditional(first, cancellationToken))
        {
            SortedSet<string> symbols = ConditionSymbols(first, cancellationToken);
            second = CSharpSyntaxTree.ParseText(text, NoSymbols.WithPreprocessorSymbols(symbols), cancellationToken: cancellationToken);
        }

        bool errors = HasErrors(first, cancellationToken) || (second is not null && HasErrors(second, cancellationToken));
        return new ParsedSource(first, second, errors);
    }

    private static bool HasErrors(SyntaxTree tree, CancellationToken cancellationToken) =>
        tree.GetDiagnostics(cancellationToken).Any(d =>
            d.Severity == DiagnosticSeverity.Error && !string.Equals(d.Id, ErrorDirective, StringComparison.Ordinal));

    private static bool HasConditional(SyntaxTree tree, CancellationToken cancellationToken) =>
        Directives(tree, cancellationToken).Any(d => d is IfDirectiveTriviaSyntax or ElifDirectiveTriviaSyntax);

    // Directives in disabled text are parsed too, so a symbol named only under an inactive #if is
    // still defined in the second tree.
    private static SortedSet<string> ConditionSymbols(SyntaxTree tree, CancellationToken cancellationToken)
    {
        SortedSet<string> symbols = new(StringComparer.Ordinal);
        foreach (DirectiveTriviaSyntax directive in Directives(tree, cancellationToken))
        {
            ExpressionSyntax? condition = directive switch
            {
                IfDirectiveTriviaSyntax i => i.Condition,
                ElifDirectiveTriviaSyntax e => e.Condition,
                _ => null,
            };

            // true and false are literals, never identifiers, so they are not collected.
            foreach (IdentifierNameSyntax name in condition?.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>() ?? [])
                symbols.Add(name.Identifier.ValueText);
        }

        return symbols;
    }

    private static IEnumerable<DirectiveTriviaSyntax> Directives(SyntaxTree tree, CancellationToken cancellationToken)
    {
        CompilationUnitSyntax root = (CompilationUnitSyntax)tree.GetRoot(cancellationToken);
        for (DirectiveTriviaSyntax? d = root.GetFirstDirective(); d is not null; d = d.GetNextDirective())
            yield return d;
    }
}

/// <summary>The trees of one file (Spec 012 §3.2).</summary>
/// <param name="First">The tree with no symbols defined.</param>
/// <param name="Second">The tree with every condition symbol defined; null when the file has no <c>#if</c>.</param>
/// <param name="HasErrors">Whether either tree has a syntax error other than an active <c>#error</c> (§3.1).</param>
internal sealed record ParsedSource(SyntaxTree First, SyntaxTree? Second, bool HasErrors)
{
    /// <summary>The trees, second first: facts come from the second tree when it has the test (§3.2).</summary>
    public IEnumerable<SyntaxTree> Trees => Second is null ? [First] : [Second, First];
}
