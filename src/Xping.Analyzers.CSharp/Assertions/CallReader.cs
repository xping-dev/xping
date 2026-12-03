// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Assertions;

/// <summary>
/// A mock verification's draft (Spec 013 §6.7–§6.9): its <c>calls</c> root (§8.4), its level and
/// counts, from the row or from the <c>times</c> sub-table.
/// </summary>
internal static class CallReader
{
    /// <summary>Reads a matched row whose aspect is <c>calls</c>.</summary>
    /// <param name="table">The row's table, for its <c>times</c> sub-table.</param>
    /// <param name="match">The match.</param>
    /// <param name="scopes">Where names are looked up and helper parameters substituted.</param>
    /// <param name="verifiedMember">The member verified after the call (NSubstitute's <c>Received().Send</c>); null for none.</param>
    /// <returns>The reading; null when the <c>times</c> argument is one the sub-table doesn't know.</returns>
    public static CallReading? Read(AssertionTable table, RowMatch match, AssertionScopes scopes, string? verifiedMember)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(match);
        ArgumentNullException.ThrowIfNull(scopes);

        AssertionRow row = match.Row;
        AssertionRow? timesRow = null;
        IReadOnlyDictionary<RowParameter, IReadOnlyList<ExpressionSyntax>>? timesArguments = null;
        if (match.Argument(ParameterRoleKind.Times) is { } times)
        {
            if (Times(table, match, times) is not { } sub)
                return null;
            (timesRow, timesArguments) = sub;
        }

        DraftFact draft = new() { Level = (timesRow ?? row).Level!.Value, Aspect = SubjectAspect.Calls };
        draft.SetRoot(Root(match, scopes, verifiedMember));
        RowDrafts.AddParameters(draft, row, match.Arguments, scopes);
        if (timesRow is not null)
        {
            RowDrafts.AddParameters(draft, timesRow, timesArguments!, scopes);
            Range(draft, timesRow, timesArguments!);
        }

        string matcher = timesRow is null ? row.MatcherId : $"{table.Library}:{row.Member}({timesRow.Member})";
        return new CallReading(draft, matcher, timesRow);
    }

    // The times row of a `Times.…` argument: `Times.Exactly(2)` binds its own arguments;
    // `Times.Once` (Moq's method group) and FakeItEasy's `Times.Exactly` take theirs from the owning
    // call's parameters of the same name (`MustHaveHappened(2, Times.Exactly)`).
    private static (AssertionRow Row, IReadOnlyDictionary<RowParameter, IReadOnlyList<ExpressionSyntax>> Arguments)? Times(
        AssertionTable table,
        RowMatch match,
        ExpressionSyntax times)
    {
        ExpressionSyntax stripped = SyntaxText.Strip(times);
        ExpressionSyntax path = stripped is InvocationExpressionSyntax call ? call.Expression : stripped;
        if (path is not MemberAccessExpressionSyntax || !table.Times.TryGetValue(SyntaxText.Normalized(path), out AssertionRow? row))
            return null;

        if (stripped is InvocationExpressionSyntax invocation)
            return RowMatcher.Match([row], [.. invocation.ArgumentList.Arguments], []) is [{ } bound] ? (row, bound.Arguments) : null;

        Dictionary<RowParameter, IReadOnlyList<ExpressionSyntax>> arguments = [];
        foreach (RowParameter parameter in row.Parameters)
        {
            RowParameter? owner = match.Row.Parameters.FirstOrDefault(p => string.Equals(p.Name, parameter.Name, StringComparison.Ordinal));
            if (owner is null
                || !match.Arguments.TryGetValue(owner, out IReadOnlyList<ExpressionSyntax>? values)
                || !values.All(v => parameter.Accepts.Contains(RowMatcher.ClassOf(v))))
            {
                return null;
            }

            arguments[parameter] = values;
        }

        return (row, arguments);
    }

    // Moq's `Times.Between(a, b, Range.Exclusive)` counts a + 1 to b − 1. A range kind that is
    // neither spelled out can't be read, so the counts are dropped and the level stays.
    private static void Range(DraftFact draft, AssertionRow row, IReadOnlyDictionary<RowParameter, IReadOnlyList<ExpressionSyntax>> arguments)
    {
        if (row.Parameters.FirstOrDefault(p => p.Name == "rangeKind") is not { } kind
            || !arguments.TryGetValue(kind, out IReadOnlyList<ExpressionSyntax>? values)
            || values is not [{ } value])
        {
            return;
        }

        string? name = SyntaxText.Strip(value) switch
        {
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            _ => null,
        };
        if (name == "Inclusive")
            return;

        bool exclusive = name == "Exclusive";
        for (int i = draft.Parameters.Count - 1; i >= 0; i--)
        {
            DraftParameter parameter = draft.Parameters[i];
            if (parameter.Role is not (ParameterRole.MinCount or ParameterRole.MaxCount))
                continue;
            if (!exclusive)
                draft.Parameters.RemoveAt(i);
            else
                draft.Parameters[i] = parameter with { Value = parameter.Value + (parameter.Role == ParameterRole.MinCount ? 1 : -1) };
        }
    }

    // §8.4: `<mock>.<member>`. A lambda with one parameter (Moq's `g => g.Inner.Send(…)`) gives the
    // member path from its parameter, rooted at the mock, the call's receiver; a lambda with none
    // (FakeItEasy's `() => fake.Send(…)`) its body's member path, rooted where the path starts.
    // Anything else (a mock, a fake) is the root itself. Arguments are never part of it.
    private static ExpressionSyntax? Root(RowMatch match, AssertionScopes scopes, string? verifiedMember)
    {
        if (match.Argument(ParameterRoleKind.Calls) is not { } calls)
            return null;

        ExpressionSyntax substituted = scopes.Substitute(calls);
        if (AssertionScopes.IsUnmapped(substituted))
            return null;

        ExpressionSyntax? root;
        if (SyntaxText.Strip(substituted) is AnonymousFunctionExpressionSyntax lambda)
        {
            if (Body(lambda) is not { } body)
                return null;
            List<string> path = Path(body, out ExpressionSyntax start);
            switch (Parameters(lambda))
            {
                case [{ } parameter]:
                    {
                        // The mock is the receiver, bound to the row's first parameter.
                        if (path.Count == 0
                            || start is not IdentifierNameSyntax name
                            || name.Identifier.ValueText != parameter.Identifier.ValueText
                            || match.Row.Parameters[0].Role == ParameterRoleKind.Calls
                            || !match.Arguments.TryGetValue(match.Row.Parameters[0], out IReadOnlyList<ExpressionSyntax>? receivers)
                            || receivers is not [{ } receiver])
                        {
                            return null;
                        }

                        ExpressionSyntax mock = scopes.Substitute(receiver);
                        root = AssertionScopes.IsUnmapped(mock) ? null : Append(SubjectNormalizer.Root(mock), path);
                        break;
                    }

                case []:
                    root = start is ThisExpressionSyntax
                        ? path.Count == 0 ? null : Append(SyntaxFactory.IdentifierName(path[0]), path[1..])
                        : Append(SubjectNormalizer.Root(start), path);
                    break;
                default:
                    return null;
            }
        }
        else
        {
            root = SubjectNormalizer.Root(substituted);
        }

        return root is not null && verifiedMember is not null ? Append(root, [verifiedMember]) : root;
    }

    // The member path an expression reaches from where it starts: `g.Inner.Send(x)` gives
    // [Inner, Send] from `g`; a setter `g.Name = v` (Moq's VerifySet), or an event subscription
    // (`VerifyAdd`), reads its left side.
    private static List<string> Path(ExpressionSyntax expression, out ExpressionSyntax start)
    {
        List<string> path = [];
        ExpressionSyntax current = SyntaxText.Strip(expression);
        if (current is AssignmentExpressionSyntax assignment)
            current = SyntaxText.Strip(assignment.Left);

        while (true)
        {
            switch (current)
            {
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax } call:
                    current = call.Expression;
                    continue;
                case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access:
                    path.Insert(0, access.Name.Identifier.ValueText);
                    current = SyntaxText.Strip(access.Expression);
                    continue;
            }

            start = current;
            return path;
        }
    }

    private static ExpressionSyntax Append(ExpressionSyntax root, IEnumerable<string> path)
    {
        ExpressionSyntax result = root is SimpleNameSyntax or MemberAccessExpressionSyntax or InvocationExpressionSyntax or ElementAccessExpressionSyntax
            or ThisExpressionSyntax
            ? root
            : SyntaxFactory.ParenthesizedExpression(root);
        foreach (string member in path)
            result = SyntaxFactory.MemberAccessExpression(SyntaxKind.SimpleMemberAccessExpression, result, SyntaxFactory.IdentifierName(member));
        return result;
    }

    // A lambda's expression body, or the one expression statement of its block.
    private static ExpressionSyntax? Body(AnonymousFunctionExpressionSyntax function) =>
        function.ExpressionBody ?? (function.Block is { Statements: [ExpressionStatementSyntax only] } ? only.Expression : null);

    private static List<ParameterSyntax> Parameters(AnonymousFunctionExpressionSyntax function) => function switch
    {
        SimpleLambdaExpressionSyntax simple => [simple.Parameter],
        ParenthesizedLambdaExpressionSyntax parenthesized => [.. parenthesized.ParameterList.Parameters],
        AnonymousMethodExpressionSyntax method => [.. method.ParameterList?.Parameters ?? default],
        _ => [],
    };
}

/// <summary>A mock verification's draft, its matcher ID, and the <c>times</c> row that gave its level.</summary>
/// <param name="Draft">The draft.</param>
/// <param name="Matcher">The matcher ID (§5.4): the row's, or <c>library:Member(Times.Path)</c>.</param>
/// <param name="TimesRow">The <c>times</c> sub-table row; null when the row gave the level.</param>
internal sealed record CallReading(DraftFact Draft, string Matcher, AssertionRow? TimesRow);
