// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Xping.Spikes.RoslynPerf;

/// <summary>Which kind of symbol a conditional region depends on (Spec 009 §7, C6).</summary>
internal enum ConditionKind
{
    None,
    DebugTrace,
    Framework,
    Other,
}

/// <summary>One branch of an <c>#if</c> chain: its span and the symbols named by the conditions that lead to it.</summary>
internal sealed record Region(int Start, int End, HashSet<string> Symbols);

/// <summary>Spec 009 §8: what P1 (no symbols) and P4 (two-pass union) find in one file.</summary>
internal static partial class Preprocessor
{
    // SDK framework symbols (NET8_0, NET8_0_OR_GREATER, NETCOREAPP3_1, NETSTANDARD2_0, NET48 …)
    // and the OS symbols a platform TFM defines (net8.0-windows → WINDOWS). P2 derives all of them.
    [GeneratedRegex("^(NET|NETCOREAPP|NETFRAMEWORK|NETSTANDARD|NETCOREAPP\\d.*|NETSTANDARD\\d.*|NET\\d.*|WINDOWS|ANDROID|IOS|MACCATALYST|MACOS|TVOS|BROWSER|WASI)$", RegexOptions.CultureInvariant)]
    private static partial Regex FrameworkSymbol();

    // A test attribute inside disabled text, which has no syntax: the methods P4 can't see.
    [GeneratedRegex(@"\[\s*(?:[\w.:]+\.)?(Fact|Theory|ConditionalFact|ConditionalTheory|SkippableFact|SkippableTheory|Test|TestCase|TestCaseSource|TestMethod|DataTestMethod)(Attribute)?\s*[\](,]", RegexOptions.CultureInvariant)]
    private static partial Regex TestAttributeText();

    public static ConditionKind Kind(string symbol) =>
        symbol is "DEBUG" or "TRACE" ? ConditionKind.DebugTrace
        : FrameworkSymbol().IsMatch(symbol) ? ConditionKind.Framework
        : ConditionKind.Other;

    /// <summary>The strongest kind among the symbols: other over framework over DEBUG/TRACE.</summary>
    public static ConditionKind Kind(IEnumerable<string> symbols) =>
        symbols.Select(Kind).DefaultIfEmpty(ConditionKind.None).Max();

    public static bool HasConditionals(SyntaxTree tree) =>
        tree.GetRoot().ContainsDirectives && Directives(tree).Any(d => d is IfDirectiveTriviaSyntax);

    /// <summary>Every directive in the file, in order, in active and disabled text alike.</summary>
    public static IEnumerable<DirectiveTriviaSyntax> Directives(SyntaxTree tree)
    {
        for (DirectiveTriviaSyntax? d = tree.GetCompilationUnitRoot().GetFirstDirective(); d is not null; d = d.GetNextDirective())
            yield return d;
    }

    /// <summary>Every symbol any <c>#if</c>/<c>#elif</c> names, active or not.</summary>
    public static HashSet<string> NamedSymbols(SyntaxTree tree)
    {
        HashSet<string> symbols = new(StringComparer.Ordinal);
        foreach (DirectiveTriviaSyntax d in Directives(tree))
        {
            ExpressionSyntax? condition = d switch
            {
                IfDirectiveTriviaSyntax i => i.Condition,
                ElifDirectiveTriviaSyntax e => e.Condition,
                _ => null,
            };
            if (condition is null)
                continue;
            foreach (IdentifierNameSyntax id in condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
                symbols.Add(id.Identifier.ValueText);
        }

        return symbols;
    }

    /// <summary>The branches of every <c>#if</c> chain, each with the symbols of the conditions up to it.</summary>
    public static List<Region> Regions(SyntaxTree tree)
    {
        List<Region> regions = [];
        Stack<(int Start, HashSet<string> Symbols)> open = new();
        foreach (DirectiveTriviaSyntax d in Directives(tree))
        {
            switch (d)
            {
                case IfDirectiveTriviaSyntax i:
                    open.Push((d.Span.End, Symbols(i.Condition)));
                    break;
                case ElifDirectiveTriviaSyntax e when open.Count > 0:
                    {
                        (int start, HashSet<string> symbols) = open.Pop();
                        regions.Add(new Region(start, d.SpanStart, [.. symbols]));
                        symbols.UnionWith(Symbols(e.Condition));
                        open.Push((d.Span.End, symbols));
                        break;
                    }
                case ElseDirectiveTriviaSyntax when open.Count > 0:
                    {
                        (int start, HashSet<string> symbols) = open.Pop();
                        regions.Add(new Region(start, d.SpanStart, [.. symbols]));
                        open.Push((d.Span.End, symbols));
                        break;
                    }
                case EndIfDirectiveTriviaSyntax when open.Count > 0:
                    {
                        (int start, HashSet<string> symbols) = open.Pop();
                        regions.Add(new Region(start, d.SpanStart, symbols));
                        break;
                    }
            }
        }

        return regions;
    }

    /// <summary>The symbols of every region enclosing a position.</summary>
    public static HashSet<string> SymbolsAt(List<Region> regions, int position)
    {
        HashSet<string> symbols = new(StringComparer.Ordinal);
        foreach (Region r in regions)
        {
            if (r.Start <= position && position < r.End)
                symbols.UnionWith(r.Symbols);
        }

        return symbols;
    }

    /// <summary>Positions of test attributes in text that is disabled in both trees: tests P4 loses.</summary>
    public static List<int> LostTestPositions(SyntaxTree none, SyntaxTree all)
    {
        List<TextSpan> disabledNone = Disabled(none);
        List<TextSpan> disabledAll = Disabled(all);
        string text = none.GetText().ToString();
        List<int> lost = [];
        foreach (TextSpan span in disabledNone)
        {
            foreach (TextSpan other in disabledAll)
            {
                TextSpan? both = span.Intersection(other);
                if (both is not { IsEmpty: false } overlap)
                    continue;
                foreach (Match m in TestAttributeText().Matches(text.Substring(overlap.Start, overlap.Length)))
                    lost.Add(overlap.Start + m.Index);
            }
        }

        return lost;
    }

    private static List<TextSpan> Disabled(SyntaxTree tree) =>
        [.. tree.GetRoot().DescendantTrivia(descendIntoTrivia: true)
            .Where(t => t.IsKind(SyntaxKind.DisabledTextTrivia))
            .Select(t => t.Span)];

    private static HashSet<string> Symbols(ExpressionSyntax condition) =>
        new(condition.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Select(i => i.Identifier.ValueText), StringComparer.Ordinal);
}
