// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Xping.Analyzers.CSharp.Skips;

/// <summary>
/// The compiled-out regions of a file (Spec 015 §10.3): the outermost <c>#if</c> branches whose
/// condition is false for every assignment of the symbols it names.
/// </summary>
internal static class PreprocessorRegions
{
    /// <summary>The most symbols a condition is enumerated over; more is never constant-false.</summary>
    public const int MaxSymbols = 12;

    /// <summary>Finds the regions.</summary>
    /// <param name="tree">A tree of the file; every tree has the same directives.</param>
    /// <param name="cancellationToken">Cancels the walk.</param>
    /// <returns>Each region's text, from the line after its directive to the start of the line of the next directive of its group.</returns>
    public static IReadOnlyList<TextSpan> Find(SyntaxTree tree, CancellationToken cancellationToken)
    {
        SourceText text = tree.GetText(cancellationToken);
        List<Branch> branches = [];
        Stack<Group> groups = new();
        Branch? open = null;
        foreach (DirectiveTriviaSyntax directive in CSharpParser.Directives(tree, cancellationToken))
        {
            switch (directive)
            {
                case IfDirectiveTriviaSyntax i:
                    {
                        Group group = new(open);
                        groups.Push(group);
                        open = group.Add(directive, new Atom(i.Condition), branches);
                        break;
                    }

                case ElifDirectiveTriviaSyntax e when groups.Count > 0:
                    open = groups.Peek().Add(directive, new Atom(e.Condition), branches);
                    break;
                case ElseDirectiveTriviaSyntax when groups.Count > 0:
                    open = groups.Peek().Add(directive, null, branches);
                    break;
                case EndIfDirectiveTriviaSyntax when groups.Count > 0:
                    {
                        Group group = groups.Pop();
                        group.Close(directive);
                        open = group.Parent;
                        break;
                    }
            }
        }

        List<TextSpan> regions = [];
        HashSet<Branch> compiledOut = [];
        foreach (Branch branch in branches)
        {
            if (branch.Next is null || Within(branch, compiledOut) || !IsConstantFalse(branch.Condition))
                continue;

            compiledOut.Add(branch);
            int line = text.Lines.GetLineFromPosition(branch.Directive.SpanStart).LineNumber;
            int nextLine = text.Lines.GetLineFromPosition(branch.Next.SpanStart).LineNumber;
            if (nextLine > line + 1)
                regions.Add(TextSpan.FromBounds(text.Lines[line + 1].Start, text.Lines[nextLine].Start));
        }

        return regions;
    }

    // False for every assignment of the symbols it names; never with more than MaxSymbols symbols
    // or an expression a directive can't hold.
    private static bool IsConstantFalse(Condition condition)
    {
        SortedSet<string> symbols = new(StringComparer.Ordinal);
        condition.Symbols(symbols);
        if (symbols.Count > MaxSymbols)
            return false;

        Dictionary<string, int> index = symbols.Select((s, i) => (s, i)).ToDictionary(p => p.s, p => p.i, StringComparer.Ordinal);
        for (int mask = 0; mask < 1 << symbols.Count; mask++)
        {
            if (condition.Evaluate(index, mask) is not false)
                return false;
        }

        return true;
    }

    private static bool Within(Branch branch, HashSet<Branch> compiledOut)
    {
        for (Branch? parent = branch.Parent; parent is not null; parent = parent.Parent)
        {
            if (compiledOut.Contains(parent))
                return true;
        }

        return false;
    }

    private sealed class Branch(DirectiveTriviaSyntax directive, Condition condition, Branch? parent)
    {
        public DirectiveTriviaSyntax Directive { get; } = directive;

        public Condition Condition { get; } = condition;

        public Branch? Parent { get; } = parent;

        public DirectiveTriviaSyntax? Next { get; set; }
    }

    // One #if … #endif group: its branches' conditions conjoin the enclosing branch's.
    private sealed class Group(Branch? parent)
    {
        private readonly List<Condition> _earlier = [];
        private Branch? _last;

        public Branch? Parent { get; } = parent;

        // `#if C`: C. `#elif C`: C ∧ ¬(earlier). `#else` (null): ¬(earlier).
        public Branch Add(DirectiveTriviaSyntax directive, Condition? own, List<Branch> branches)
        {
            if (_last is not null)
                _last.Next = directive;

            Condition local = _earlier.Count == 0
                ? own ?? new Literal(true)
                : new And(own ?? new Literal(true), new Not(_earlier.Aggregate((a, b) => new Or(a, b))));
            if (own is not null)
                _earlier.Add(own);

            Condition condition = Parent is null ? local : new And(Parent.Condition, local);
            Branch branch = new(directive, condition, Parent);
            branches.Add(branch);
            _last = branch;
            return branch;
        }

        public void Close(DirectiveTriviaSyntax endIf)
        {
            if (_last is not null)
                _last.Next = endIf;
        }
    }

    private abstract record Condition
    {
        public abstract void Symbols(ISet<string> into);

        // Null for an expression a directive can't hold.
        public abstract bool? Evaluate(IReadOnlyDictionary<string, int> index, int mask);
    }

    private sealed record Literal(bool Value) : Condition
    {
        public override void Symbols(ISet<string> into)
        {
        }

        public override bool? Evaluate(IReadOnlyDictionary<string, int> index, int mask) => Value;
    }

    private sealed record Not(Condition Operand) : Condition
    {
        public override void Symbols(ISet<string> into) => Operand.Symbols(into);

        public override bool? Evaluate(IReadOnlyDictionary<string, int> index, int mask) => !Operand.Evaluate(index, mask);
    }

    private sealed record And(Condition Left, Condition Right) : Condition
    {
        public override void Symbols(ISet<string> into)
        {
            Left.Symbols(into);
            Right.Symbols(into);
        }

        public override bool? Evaluate(IReadOnlyDictionary<string, int> index, int mask) =>
            Left.Evaluate(index, mask) is { } l && Right.Evaluate(index, mask) is { } r ? l && r : null;
    }

    private sealed record Or(Condition Left, Condition Right) : Condition
    {
        public override void Symbols(ISet<string> into)
        {
            Left.Symbols(into);
            Right.Symbols(into);
        }

        public override bool? Evaluate(IReadOnlyDictionary<string, int> index, int mask) =>
            Left.Evaluate(index, mask) is { } l && Right.Evaluate(index, mask) is { } r ? l || r : null;
    }

    // A directive's own condition expression.
    private sealed record Atom(ExpressionSyntax Expression) : Condition
    {
        public override void Symbols(ISet<string> into)
        {
            foreach (IdentifierNameSyntax name in Expression.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>())
                into.Add(name.Identifier.ValueText);
        }

        public override bool? Evaluate(IReadOnlyDictionary<string, int> index, int mask) => Value(Expression, index, mask);

        private static bool? Value(ExpressionSyntax expression, IReadOnlyDictionary<string, int> index, int mask) => expression switch
        {
            IdentifierNameSyntax name => ((mask >> index[name.Identifier.ValueText]) & 1) == 1,
            LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.TrueLiteralExpression) => true,
            LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.FalseLiteralExpression) => false,
            ParenthesizedExpressionSyntax p => Value(p.Expression, index, mask),
            PrefixUnaryExpressionSyntax u when u.IsKind(SyntaxKind.LogicalNotExpression) => !Value(u.Operand, index, mask),
            BinaryExpressionSyntax b when Value(b.Left, index, mask) is { } l && Value(b.Right, index, mask) is { } r => b.Kind() switch
            {
                SyntaxKind.LogicalAndExpression => l && r,
                SyntaxKind.LogicalOrExpression => l || r,
                SyntaxKind.EqualsExpression => l == r,
                SyntaxKind.NotEqualsExpression => l != r,
                _ => null,
            },
            _ => null,
        };
    }
}
