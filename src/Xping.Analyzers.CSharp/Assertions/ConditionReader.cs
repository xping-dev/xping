// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Assertions;

/// <summary>
/// Reads a boolean condition (<c>Assert.True(c)</c>, Spec 013 §9) by its form: comparisons give
/// bounds, equalities an expected value, <c>&amp;&amp;</c> splits into one fact per root and
/// <c>||</c> keeps the weakest part. A false-form row reads its condition negated.
/// </summary>
internal sealed class ConditionReader(AssertionScopes scopes)
{
    /// <summary>Reads a condition.</summary>
    /// <param name="condition">The condition, substituted (§12.2).</param>
    /// <param name="negated">A false-form row (<c>Assert.False</c>).</param>
    /// <returns>One fact per root; a literal failing value gives one fact with no subject (§7.3).</returns>
    public List<DraftFact> Read(ExpressionSyntax condition, bool negated)
    {
        ArgumentNullException.ThrowIfNull(condition);

        ExpressionSyntax e = SyntaxText.Strip(condition);
        bool not = negated;
        while (e is PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalNotExpression } bang)
        {
            not = !not;
            e = SyntaxText.Strip(bang.Operand);
        }

        // §7.3: Assert.True(false) can't pass; it reads as Fail, exact with no subject.
        if (e.IsKind(not ? SyntaxKind.TrueLiteralExpression : SyntaxKind.FalseLiteralExpression))
            return [new DraftFact { Level = AssertionLevel.Exact }];

        return Part(e, not);
    }

    /// <summary>
    /// The ordering comparisons of a condition as Spec 014 §8.2 reads them: each one in each
    /// <c>&amp;&amp;</c> part, after <c>!</c> push-through and before any mirroring. Nothing from
    /// an <c>||</c> or from a negated <c>&amp;&amp;</c>, as <see cref="Read"/> reads neither as bounds.
    /// </summary>
    /// <param name="condition">The condition, unsubstituted.</param>
    /// <param name="negated">A false-form row (<c>Assert.False</c>).</param>
    /// <returns>The comparisons, in source order.</returns>
    public static List<ConditionComparison> Comparisons(ExpressionSyntax condition, bool negated)
    {
        ArgumentNullException.ThrowIfNull(condition);

        List<ConditionComparison> comparisons = [];
        Collect(condition, negated);
        return comparisons;

        void Collect(ExpressionSyntax expression, bool not)
        {
            ExpressionSyntax e = SyntaxText.Strip(expression);
            switch (e)
            {
                case PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalNotExpression } bang:
                    Collect(bang.Operand, !not);
                    break;
                case BinaryExpressionSyntax both when both.IsKind(SyntaxKind.LogicalAndExpression) && !not:
                    Collect(both.Left, false);
                    Collect(both.Right, false);
                    break;
                case BinaryExpressionSyntax comparison when comparison.Kind() is SyntaxKind.GreaterThanExpression
                    or SyntaxKind.GreaterThanOrEqualExpression or SyntaxKind.LessThanExpression or SyntaxKind.LessThanOrEqualExpression:
                    comparisons.Add(new ConditionComparison(comparison.Left, not ? Flip(comparison.Kind()) : comparison.Kind(), comparison.Right));
                    break;
            }
        }
    }

    private List<DraftFact> Part(ExpressionSyntax expression, bool negated)
    {
        ExpressionSyntax e = SyntaxText.Strip(expression);
        if (e is PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalNotExpression } bang)
            return Part(bang.Operand, !negated);

        switch (e)
        {
            case BinaryExpressionSyntax both when both.IsKind(SyntaxKind.LogicalAndExpression) && !negated:
                return Merge([.. Part(both.Left, false), .. Part(both.Right, false)]);
            case BinaryExpressionSyntax either when either.IsKind(SyntaxKind.LogicalOrExpression) && !negated:
                return [Either([.. Part(either.Left, false), .. Part(either.Right, false)])];
            case BinaryExpressionSyntax comparison when Comparison(comparison.Kind()) is { } kind:
                return [Compare(comparison.Left, negated ? Flip(kind) : kind, comparison.Right)];
            case BinaryExpressionSyntax isType when isType.IsKind(SyntaxKind.IsExpression):
                return [TypeCheck(isType.Left, isType.Right as TypeSyntax, negated)];
            case IsPatternExpressionSyntax pattern when Pattern(pattern, negated) is { } fact:
                return [fact];
            case InvocationExpressionSyntax call when Call(call, negated) is { } fact:
                return [fact];
        }

        // Any other expression c: exact, expected true (false under `!`). A `!` never stays in a root.
        DraftFact other = new() { Level = AssertionLevel.Exact };
        other.SetSubject(e, fold: true);
        other.Expected = new ExpectedValue { Fingerprint = negated ? "false" : "true", Literal = true };
        return [other];
    }

    private DraftFact Compare(ExpressionSyntax left, SyntaxKind kind, ExpressionSyntax right)
    {
        switch (kind)
        {
            case SyntaxKind.EqualsExpression:
                return Equality(left, right);
            case SyntaxKind.NotEqualsExpression:
                return Inequality(left, right);
        }

        double? bound = Number(right);
        ExpressionSyntax root = left;
        if (bound is null && Number(left) is { } mirrored)
        {
            bound = mirrored;
            root = right;
            kind = Mirror(kind);
        }

        DraftFact fact = new() { Level = AssertionLevel.Bounded };
        fact.SetSubject(root, fold: true);
        if (bound is { } value)
        {
            ExpressionSyntax boundSyntax = ReferenceEquals(root, left) ? right : left;
            if (!AssertionScopes.IsUnmapped(boundSyntax))
            {
                fact.Parameters.Add(kind switch
                {
                    SyntaxKind.GreaterThanExpression => new DraftParameter(ParameterRole.LowerBound, value, Strict: true),
                    SyntaxKind.GreaterThanOrEqualExpression => new DraftParameter(ParameterRole.LowerBound, value, Strict: false),
                    SyntaxKind.LessThanExpression => new DraftParameter(ParameterRole.UpperBound, value, Strict: true),
                    _ => new DraftParameter(ParameterRole.UpperBound, value, Strict: false),
                });
            }
        }

        return fact;
    }

    // a == b: the non-constant side is the root (left if both), the other the expected value.
    private DraftFact Equality(ExpressionSyntax left, ExpressionSyntax right)
    {
        (ExpressionSyntax root, ExpressionSyntax expected) = Constant(left) && !Constant(right) ? (right, left) : (left, right);
        DraftFact fact = new() { Level = AssertionLevel.Exact };
        fact.SetSubject(root, fold: true);
        fact.SetExpected(expected);
        return fact;
    }

    private DraftFact Inequality(ExpressionSyntax left, ExpressionSyntax right)
    {
        ExpressionSyntax root = Constant(left) && !Constant(right) ? right : left;
        DraftFact fact = new() { Level = AssertionLevel.Shape };
        fact.SetSubject(root, fold: true);
        return fact;
    }

    private static DraftFact TypeCheck(ExpressionSyntax subject, TypeSyntax? type, bool negated)
    {
        DraftFact fact = new() { Level = AssertionLevel.Shape };
        fact.SetSubject(subject, fold: false);
        if (!negated && type is not null)
            fact.Expected = ExpectedValueReader.OfType(type);
        return fact;
    }

    private static DraftFact? Pattern(IsPatternExpressionSyntax pattern, bool negated)
    {
        PatternSyntax p = pattern.Pattern;
        bool not = negated;
        while (p is UnaryPatternSyntax { RawKind: (int)SyntaxKind.NotPattern } inner)
        {
            not = !not;
            p = inner.Pattern;
        }

        switch (p)
        {
            case ConstantPatternSyntax { Expression: LiteralExpressionSyntax { RawKind: (int)SyntaxKind.NullLiteralExpression } }:
                {
                    DraftFact fact = new() { Level = not ? AssertionLevel.Shape : AssertionLevel.Exact };
                    fact.SetSubject(pattern.Expression, fold: false);
                    if (!not)
                        fact.Expected = new ExpectedValue { Fingerprint = "null", Literal = true };
                    return fact;
                }

            case TypePatternSyntax type:
                return TypeCheck(pattern.Expression, type.Type, not);
            case DeclarationPatternSyntax declaration:
                return TypeCheck(pattern.Expression, declaration.Type, not);
            case ConstantPatternSyntax { Expression: TypeSyntax name }:
                // `is not Foo` parses as a constant pattern; an outer `!` or `Assert.False` can cancel
                // its `not`, so the net polarity decides (`Assert.False(x is not Foo)` is `x is Foo`).
                return TypeCheck(pattern.Expression, name, not);
            default:
                return null;
        }
    }

    private DraftFact? Call(InvocationExpressionSyntax call, bool negated)
    {
        if (SyntaxText.InvokedName(call) is not { } name)
            return null;

        SeparatedSyntaxList<ArgumentSyntax> arguments = call.ArgumentList.Arguments;
        ExpressionSyntax? receiver = (call.Expression as MemberAccessExpressionSyntax)?.Expression;
        bool staticObject = receiver is PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.ObjectKeyword or (int)SyntaxKind.StringKeyword }
            || (receiver is not null && SyntaxText.TypeNameOf(receiver) is "Object" or "String" && receiver is IdentifierNameSyntax or MemberAccessExpressionSyntax);
        bool unqualified = call.Expression is IdentifierNameSyntax;

        switch (name.Identifier.ValueText)
        {
            case "Equals" when (unqualified || staticObject) && arguments.Count == 2:
            case "ReferenceEquals" when (unqualified || staticObject) && arguments.Count == 2:
                return negated ? Inequality(arguments[0].Expression, arguments[1].Expression) : Equality(arguments[0].Expression, arguments[1].Expression);
            case "Equals" when receiver is not null && !staticObject && arguments.Count == 1:
            case "SequenceEqual" when receiver is not null && arguments.Count == 1:
                return negated ? Inequality(receiver, arguments[0].Expression) : Equality(receiver, arguments[0].Expression);
            case "Contains" or "StartsWith" or "EndsWith" when receiver is not null && arguments.Count >= 1:
                return Partial(receiver, arguments[0].Expression, negated);
            case "IsMatch" when receiver is not null && SyntaxText.TypeNameOf(receiver) == "Regex" && arguments.Count >= 2:
                return Partial(arguments[0].Expression, arguments[1].Expression, negated);
            case "Any" when receiver is not null && arguments.Count == 0:
                {
                    DraftFact fact = new() { Level = negated ? AssertionLevel.Exact : AssertionLevel.Shape };
                    fact.SetSubject(receiver, fold: false);
                    fact.Aspect = SubjectAspect.Count;
                    if (negated)
                        fact.Expected = new ExpectedValue { Fingerprint = "0", Literal = true };
                    return fact;
                }

            case "Any" or "All" when receiver is not null && arguments.Count == 1 && !negated:
                {
                    DraftFact fact = new() { Level = AssertionLevel.Bounded };
                    fact.SetSubject(receiver, fold: false);
                    return fact;
                }

            default:
                return null;
        }
    }

    private static DraftFact Partial(ExpressionSyntax subject, ExpressionSyntax expected, bool negated)
    {
        DraftFact fact = new() { Level = negated ? AssertionLevel.Shape : AssertionLevel.Bounded };
        fact.SetSubject(subject, fold: false);
        if (!negated)
            fact.SetExpected(expected);
        return fact;
    }

    /// <summary>
    /// <c>x &amp;&amp; y</c> (and NUnit's <c>.And</c>, §6.3): parts with the same root are one fact,
    /// the strongest level and all their parameters.
    /// </summary>
    /// <param name="parts">The parts.</param>
    /// <returns>One fact per root.</returns>
    internal static List<DraftFact> Merge(List<DraftFact> parts)
    {
        List<DraftFact> merged = [];
        Dictionary<string, DraftFact> byRoot = new(StringComparer.Ordinal);
        foreach (DraftFact part in parts)
        {
            if (part.RootText is not { } root || !byRoot.TryGetValue(root, out DraftFact? existing))
            {
                merged.Add(part);
                if (part.RootText is { } text)
                    byRoot[text] = part;
                continue;
            }

            existing.Parameters.AddRange(part.Parameters);
            if (part.Level > existing.Level)
            {
                existing.Level = part.Level;
                existing.Aspect = part.Aspect;
                existing.Expected = part.Expected;
                existing.ExpectedSyntax = part.ExpectedSyntax;
            }
            else if (existing.Expected is null && part.Level == existing.Level)
            {
                existing.Expected = part.Expected;
                existing.ExpectedSyntax = part.ExpectedSyntax;
            }
        }

        return merged;
    }

    /// <summary>
    /// <c>x || y</c> (and NUnit's <c>.Or</c>, §6.3): the weakest part's level, at most bounded, no
    /// parameters, no expected value; the parts' root when they share one.
    /// </summary>
    /// <param name="parts">The parts; at least one.</param>
    /// <returns>The one fact.</returns>
    internal static DraftFact Either(List<DraftFact> parts)
    {
        AssertionLevel level = parts.Min(p => p.Level);
        DraftFact fact = new() { Level = level > AssertionLevel.Bounded ? AssertionLevel.Bounded : level };
        if (parts.Select(p => p.RootText).Distinct(StringComparer.Ordinal).ToList() is [{ } _] && parts[0].Root is { } root)
        {
            fact.SetRoot(root);
            fact.Aspect = parts[0].Aspect;
        }

        return fact;
    }

    private bool Constant(ExpressionSyntax expression) => ConstantValues.IsConstant(expression, scopes.ScopeOf);

    private double? Number(ExpressionSyntax expression) => ConstantValues.Number(expression, scopes.ScopeOf);

    private static SyntaxKind? Comparison(SyntaxKind kind) => kind switch
    {
        SyntaxKind.GreaterThanExpression or SyntaxKind.GreaterThanOrEqualExpression
            or SyntaxKind.LessThanExpression or SyntaxKind.LessThanOrEqualExpression
            or SyntaxKind.EqualsExpression or SyntaxKind.NotEqualsExpression => kind,
        _ => null,
    };

    // !(a > b) is a <= b, and so on.
    private static SyntaxKind Flip(SyntaxKind kind) => kind switch
    {
        SyntaxKind.GreaterThanExpression => SyntaxKind.LessThanOrEqualExpression,
        SyntaxKind.GreaterThanOrEqualExpression => SyntaxKind.LessThanExpression,
        SyntaxKind.LessThanExpression => SyntaxKind.GreaterThanOrEqualExpression,
        SyntaxKind.LessThanOrEqualExpression => SyntaxKind.GreaterThanExpression,
        SyntaxKind.EqualsExpression => SyntaxKind.NotEqualsExpression,
        _ => SyntaxKind.EqualsExpression,
    };

    // n < a is a > n.
    private static SyntaxKind Mirror(SyntaxKind kind) => kind switch
    {
        SyntaxKind.GreaterThanExpression => SyntaxKind.LessThanExpression,
        SyntaxKind.GreaterThanOrEqualExpression => SyntaxKind.LessThanOrEqualExpression,
        SyntaxKind.LessThanExpression => SyntaxKind.GreaterThanExpression,
        _ => SyntaxKind.GreaterThanOrEqualExpression,
    };
}

/// <summary>One ordering comparison of a condition, as written but with <c>!</c> pushed through (Spec 014 §8.2).</summary>
/// <param name="Left">The left operand, unsubstituted.</param>
/// <param name="Kind">The operator: one of <c>&lt;</c>, <c>&lt;=</c>, <c>&gt;</c>, <c>&gt;=</c>.</param>
/// <param name="Right">The right operand, unsubstituted.</param>
internal sealed record ConditionComparison(ExpressionSyntax Left, SyntaxKind Kind, ExpressionSyntax Right);
