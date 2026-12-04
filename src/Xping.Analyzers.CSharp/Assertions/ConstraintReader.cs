// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Assertions;

/// <summary>
/// Reads an NUnit constraint (<c>Assert.That(actual, Is.EqualTo(3).Within(0.1))</c>, Spec 013
/// §6.3) through the table's <c>constraints</c> sub-table: the path from <c>Is</c>, <c>Has</c>,
/// <c>Does</c>, <c>Throws</c> or <c>Contains</c> to a row, <c>Not</c> anywhere, the
/// <c>Has.Count.</c> prefix, the modifiers after the row, <c>.And</c>/<c>&amp;</c> and
/// <c>.Or</c>/<c>|</c>, and the <c>.With.Message…</c> and <c>Has.Property(…)…</c> extras. A
/// constraint it can't read in full is unrecognized: the caller gets null.
/// </summary>
internal sealed class ConstraintReader
{
    private const string Not = "Not";
    private const string And = "And";
    private const string Or = "Or";
    private const string With = "With";

    // The constraint starts, in the order a continuation after .And or .Or tries them.
    private static readonly string[] Starts = ["Is", "Does", "Has", "Contains", "Throws"];

    private static readonly HashSet<string> CountPrefixes = new(StringComparer.Ordinal) { "Count", "Length" };

    // Rows that take the rest of the chain as an inner constraint on each element of actual.
    private static readonly HashSet<string> ElementPrefixes = new(StringComparer.Ordinal) { "Has.Some", "Has.All" };

    // After .Within(n), these put the tolerance in another unit: the level holds, the number doesn't.
    private static readonly HashSet<string> WithinUnits = new(StringComparer.Ordinal)
    {
        "Percent", "Ulps", "Days", "Hours", "Minutes", "Seconds", "Milliseconds", "Ticks",
    };

    // After .After(n) and .PollEvery(n): a polling delay, which Spec 014 owns.
    private static readonly HashSet<string> DelayUnits = new(StringComparer.Ordinal) { "Minutes", "Seconds", "MilliSeconds", "Milliseconds" };

    private static readonly HashSet<string> Loosening = new(StringComparer.Ordinal) { "IgnoreCase", "IgnoreWhiteSpace" };

    private readonly AssertionTable _table;
    private readonly AssertionScopes _scopes;
    private readonly List<string> _used = [];

    // Links that don't change the level (.Using(…), a unit after .Within(n)), left out of the ID.
    private readonly HashSet<Link> _dropped = new(ReferenceEqualityComparer.Instance);

    /// <summary>Prepares to read constraints of one table.</summary>
    /// <param name="table">The table with the <c>constraints</c> sub-table.</param>
    /// <param name="scopes">Where names are looked up and helper parameters substituted.</param>
    public ConstraintReader(AssertionTable table, AssertionScopes scopes)
    {
        _table = table;
        _scopes = scopes;
    }

    /// <summary>Reads a constraint.</summary>
    /// <param name="actual">The <c>actual</c> argument, unsubstituted.</param>
    /// <param name="constraint">The constraint argument, unsubstituted.</param>
    /// <returns>The facts with their IDs, and the sub-table rows used; null when the constraint isn't read in full.</returns>
    public ConstraintReading? Read(ExpressionSyntax actual, ExpressionSyntax constraint)
    {
        ArgumentNullException.ThrowIfNull(actual);
        ArgumentNullException.ThrowIfNull(constraint);

        if (Expression(actual, constraint) is not { } part)
            return null;

        List<(DraftFact, string)> facts = [.. part.Drafts.Select(d => (d, part.Id)), .. part.Extras];
        return new ConstraintReading(facts, [.. _used.Distinct(StringComparer.Ordinal)], part.Limits);
    }

    // `a & b` and `a | b` combine whole constraints; anything else is one chain.
    private Part? Expression(ExpressionSyntax actual, ExpressionSyntax expression)
    {
        ExpressionSyntax e = SyntaxText.Strip(expression);
        if (e is BinaryExpressionSyntax binary && binary.Kind() is SyntaxKind.BitwiseAndExpression or SyntaxKind.BitwiseOrExpression)
        {
            if (Expression(actual, binary.Left) is not { } left || Expression(actual, binary.Right) is not { } right)
                return null;
            bool both = binary.IsKind(SyntaxKind.BitwiseAndExpression);

            // Spec 014 §8.2: under `|` either side passing is enough, so neither is a limit.
            return new Part(
                Combine(both, [.. left.Drafts, .. right.Drafts]),
                left.Id + (both ? "&" : "|") + right.Id,
                [.. left.Extras, .. right.Extras],
                both ? left.Limits.Concat(right.Limits) : ElapsedLimits.None);
        }

        if (Flatten(e) is not [{ } start, _, ..] links || !IsStart(start))
            return null;
        return Chain(actual, start.Name, links.GetRange(1, links.Count - 1));
    }

    private Part? Chain(ExpressionSyntax actual, string start, List<Link> links)
    {
        // Has.Property("P").…: the property's assertion has no subject.
        if (start == "Has" && links[0] is { Name: "Property", Arguments.Arguments.Count: 1 })
            return Extra("Has.Property", links.GetRange(1, links.Count - 1)) is { } only ? new Part([], string.Empty, [only], ElapsedLimits.None) : null;

        // .With.Message…, .With.Property(…)…: everything after With is about that, not actual.
        int with = links.FindIndex(l => l is { Name: With, Arguments: null });
        List<Link> main = with < 0 ? links : links.GetRange(0, with);
        if (Sequence(actual, start, main) is not { } part)
            return null;
        if (with < 0)
            return part;

        List<Link> rest = links.GetRange(with + 1, links.Count - with - 1);
        (string prefix, int skip) = rest switch
        {
            [{ Name: "Message", Arguments: null }, ..] => ("With.Message", 1),
            [{ Name: "Property", Arguments.Arguments.Count: 1 }, ..] => ("With.Property", 1),
            _ => (string.Empty, 0),
        };
        if (skip == 0 || Extra(prefix, rest.GetRange(skip, rest.Count - skip)) is not { } extra)
            return null;
        return part with { Extras = [.. part.Extras, extra] };
    }

    // An assertion on something other than actual: its level, no subject.
    private (DraftFact, string)? Extra(string prefix, List<Link> links)
    {
        if (Sequence(actual: null, start: null, links) is not { Drafts: [{ } draft] } part)
            return null;
        return (draft, prefix + "." + part.Id);
    }

    // Segments joined by .And and .Or: .And binds tighter, as in NUnit.
    private Part? Sequence(ExpressionSyntax? actual, string? start, List<Link> links)
    {
        List<DraftFact> merged = [];
        ElapsedLimits limits = ElapsedLimits.None;
        List<string> id = [];
        int groups = 0;
        bool first = true;
        foreach (List<Link> group in Split(links, Or))
        {
            List<DraftFact> all = [];
            bool firstInGroup = true;
            foreach (List<Link> segment in Split(group, And))
            {
                if (segment.Count == 0 || Term(actual, first ? start : null, start ?? "Is", segment) is not { } term)
                    return null;
                if (!first)
                    id.Add(firstInGroup ? Or : And);
                id.AddRange(term.Id);
                all.AddRange(term.Drafts);
                limits = limits.Concat(term.Limits);
                first = false;
                firstInGroup = false;
            }

            merged.AddRange(Combine(both: true, all));
            groups++;
        }

        List<DraftFact> drafts = groups > 1 ? Combine(both: false, merged) : merged;

        // Spec 014 §8.2: under .Or no part is a limit.
        return new Part(drafts, string.Join('.', id), [], groups > 1 ? ElapsedLimits.None : limits);
    }

    // One constraint between .And/.Or links: an optional start, Not anywhere, the Has.Count prefix,
    // the row's path, then modifiers.
    private TermReading? Term(ExpressionSyntax? actual, string? start, string preferred, List<Link> links)
    {
        bool negated = links.Any(l => l is { Name: Not, Arguments: null });
        List<Link> path = [.. links.Where(l => l is not { Name: Not, Arguments: null })];

        SubjectAspect? aspect = null;
        string[] starts = start is not null ? [start] : [preferred, .. Starts.Where(s => s != preferred)];
        if (start == "Has" && path is [{ Arguments: null } prefix, _, ..] && CountPrefixes.Contains(prefix.Name))
        {
            aspect = SubjectAspect.Count;
            path.RemoveAt(0);
            starts = ["Is"];
        }

        if (Find(starts, path) is not (AssertionRow row, int length))
            return null;
        _used.Add(row.MatcherId);
        List<Link> rowLinks = path.GetRange(0, length);
        List<Link> rest = path.GetRange(length, path.Count - length);

        List<DraftFact> drafts;
        ElapsedLimits limits = ElapsedLimits.None;
        if (ElementPrefixes.Contains(row.Member))
        {
            // Has.Some.EqualTo(3): the inner constraint must be read, and its Not counts, but the
            // assertion is about actual: bounded, no parameters.
            if (Term(actual: null, start: null, "Is", rest) is not { } inner)
                return null;
            negated |= inner.Negated;
            DraftFact draft = new() { Level = row.Level!.Value };
            if (actual is not null)
                draft.SetSubject(_scopes.Substitute(actual), fold: true);
            drafts = [draft];
            rest = [];
        }
        else if (Match(row, rowLinks) is not { } match)
        {
            return null;
        }
        else if (row.Level is null)
        {
            // Is.True, Is.False: actual is a condition (§9); Not flips it, and is then spent.
            if (actual is null)
                return null;
            ExpressionSyntax condition = SyntaxText.Strip(actual) is LambdaExpressionSyntax { ExpressionBody: { } body } ? body : actual;
            bool falseForm = row.Member.EndsWith("False", StringComparison.Ordinal);
            drafts = new ConditionReader(_scopes).Read(_scopes.Substitute(condition), falseForm ^ negated);
            limits = new ElapsedLimits([], ConditionReader.Comparisons(condition, falseForm ^ negated));
            negated = false;
        }
        else
        {
            bool throws = row.Aspect == SubjectAspect.Throws;
            drafts = [RowDrafts.Of(match, _scopes, throws ? null : actual, throws ? actual : null, aspect ?? row.Aspect)];
            if (actual is not null && aspect is null && UpperBound(row, match, negated) is { } bound)
                limits = new ElapsedLimits([new ElapsedBound(actual, bound)], []);
        }

        if (Modifiers(rest) is not { } modifiers)
            return null;
        (bool loosened, double? tolerance) = modifiers;

        foreach (DraftFact draft in drafts)
        {
            if (loosened && draft.Level > AssertionLevel.Bounded)
                draft.Level = AssertionLevel.Bounded;
            if (tolerance is { } value)
                draft.Parameters.Add(new DraftParameter(ParameterRole.Tolerance, value, Strict: false));

            // §7.2 rule 1: excluding one value pins almost nothing.
            if (negated)
            {
                draft.Level = AssertionLevel.Shape;
                draft.Parameters.Clear();
                draft.Expected = null;
                draft.ExpectedSyntax = null;
                draft.ExpectsExceptionType = false;
            }
        }

        // The ID is the path as written, without the parts that don't change the level.
        List<string> id = start is null ? [] : [start];
        id.AddRange(links.Where(l => !_dropped.Contains(l)).Select(l => l.Name));
        return new TermReading(drafts, id, negated, limits);
    }

    // Spec 014 §8.2: the upper-bound argument, none under Not, except that Is.Not.GreaterThan(n),
    // Is.Not.GreaterThanOrEqualTo(n) and Is.Not.AtLeast(n) say the value is at most n.
    private static ExpressionSyntax? UpperBound(AssertionRow row, RowMatch match, bool negated)
    {
        if (!negated)
            return match.Argument(ParameterRoleKind.UpperBound);
        return row.Member is "Is.GreaterThan" or "Is.GreaterThanOrEqualTo" or "Is.AtLeast"
            ? match.Argument(ParameterRoleKind.LowerBound)
            : null;
    }

    // The longest path from one of the starts that the sub-table has.
    private (AssertionRow Row, int Length)? Find(string[] starts, List<Link> path)
    {
        for (int length = path.Count; length > 0; length--)
        {
            string tail = string.Join('.', path.Take(length).Select(l => l.Name));
            foreach (string start in starts)
            {
                if (_table.Constraints.TryGetValue(start + "." + tail, out AssertionRow? row))
                    return (row, length);
            }
        }

        return null;
    }

    // The row's arguments sit on at most one link of its path (Is.EqualTo(3), Has.Exactly(2).Items);
    // a type argument on at most one. A row whose type argument is the expected value also takes
    // the non-generic form with one typeof argument (Is.TypeOf(typeof(T))).
    private static RowMatch? Match(AssertionRow row, List<Link> links)
    {
        List<Link> withArguments = [.. links.Where(l => l.Arguments is not null)];
        List<Link> generic = [.. links.Where(l => l.Syntax is GenericNameSyntax)];
        if (withArguments.Count > 1 || generic.Count > 1)
            return null;

        IReadOnlyList<ArgumentSyntax> arguments = withArguments is [{ Arguments: { } list }] ? [.. list.Arguments] : [];
        IReadOnlyList<TypeSyntax> typeArguments = generic is [{ Syntax: { } name }] ? RowMatcher.TypeArguments(name) : [];

        if (row.TypeArgs == RowTypeArgs.Expected && typeArguments.Count == 0)
        {
            return arguments is [{ NameColon: null, Expression: TypeOfExpressionSyntax type }]
                ? new RowMatch(row, new Dictionary<RowParameter, IReadOnlyList<ExpressionSyntax>>(), type.Type)
                : null;
        }

        return RowMatcher.Match([row], arguments, typeArguments) is [{ } match] ? match : null;
    }

    // The links after the row: .Within(n) and the loosening flags change the level; .Using(…),
    // .AsCollection and .After(…) don't. Anything else is a path the sub-table doesn't have.
    private (bool Loosened, double? Tolerance)? Modifiers(List<Link> rest)
    {
        bool loosened = false;
        double? tolerance = null;
        for (int i = 0; i < rest.Count; i++)
        {
            Link link = rest[i];
            switch (link)
            {
                case { Name: "Within", Arguments.Arguments: [{ NameColon: null } amount] }:
                    loosened = true;
                    if (i + 1 < rest.Count && rest[i + 1] is { Arguments: null } unit && WithinUnits.Contains(unit.Name))
                        _dropped.Add(rest[++i]);
                    else
                        tolerance = RowDrafts.Number(amount.Expression, _scopes);
                    break;
                case { Arguments: null } when Loosening.Contains(link.Name):
                    loosened = true;
                    break;
                case { Name: "Using", Arguments: not null }:
                case { Name: "AsCollection", Arguments: null }:
                    _dropped.Add(link);
                    break;
                case { Name: "After", Arguments: not null }:
                    _dropped.Add(link);
                    while (i + 1 < rest.Count
                        && ((rest[i + 1] is { Arguments: null } unit2 && DelayUnits.Contains(unit2.Name))
                            || rest[i + 1] is { Name: "PollEvery", Arguments: not null }))
                    {
                        _dropped.Add(rest[++i]);
                    }

                    break;
                default:
                    return null;
            }
        }

        return (loosened, tolerance);
    }

    private static List<DraftFact> Combine(bool both, List<DraftFact> drafts) => drafts.Count switch
    {
        0 => [],
        _ when both => ConditionReader.Merge(drafts),
        _ => [ConditionReader.Either(drafts)],
    };

    private static IEnumerable<List<Link>> Split(List<Link> links, string separator)
    {
        List<Link> current = [];
        foreach (Link link in links)
        {
            if (link.Name == separator && link.Arguments is null)
            {
                yield return current;
                current = [];
            }
            else
            {
                current.Add(link);
            }
        }

        yield return current;
    }

    private static bool IsStart(Link link) =>
        link is { Arguments: null, Syntax: IdentifierNameSyntax } && Starts.Contains(link.Name, StringComparer.Ordinal);

    // Is.EqualTo(3).Within(0.1) gives Is, EqualTo(3), Within(0.1); null for anything that isn't a
    // chain of names, member accesses and calls from one identifier.
    private static List<Link>? Flatten(ExpressionSyntax expression)
    {
        switch (SyntaxText.Strip(expression))
        {
            case IdentifierNameSyntax name:
                return [new Link(name, null)];
            case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access:
                {
                    List<Link>? links = Flatten(access.Expression);
                    links?.Add(new Link(access.Name, null));
                    return links;
                }

            case InvocationExpressionSyntax call:
                {
                    List<Link>? links = Flatten(call.Expression);
                    if (links is null || links[^1].Arguments is not null || call.Expression is not MemberAccessExpressionSyntax)
                        return null;
                    links[^1] = links[^1] with { Arguments = call.ArgumentList };
                    return links;
                }

            default:
                return null;
        }
    }

    private sealed record Link(SimpleNameSyntax Syntax, ArgumentListSyntax? Arguments)
    {
        public string Name => Syntax.Identifier.ValueText;
    }

    private sealed record TermReading(List<DraftFact> Drafts, List<string> Id, bool Negated, ElapsedLimits Limits);

    private sealed record Part(List<DraftFact> Drafts, string Id, List<(DraftFact Draft, string Id)> Extras, ElapsedLimits Limits);
}

/// <summary>What an NUnit constraint reads as.</summary>
/// <param name="Facts">Each fact with its path ID (<c>Is.EqualTo.Within</c>), before the library and owner.</param>
/// <param name="UsedRows">The matcher IDs of the sub-table rows it used.</param>
/// <param name="Limits">The upper bounds on <c>actual</c> that Spec 014 §8.2 reads.</param>
internal sealed record ConstraintReading(IReadOnlyList<(DraftFact Draft, string Id)> Facts, IReadOnlyList<string> UsedRows, ElapsedLimits Limits);
