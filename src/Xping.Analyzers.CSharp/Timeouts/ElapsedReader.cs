// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Analyzers.CSharp.Assertions;

namespace Xping.Analyzers.CSharp.Timeouts;

/// <summary>
/// Spec 014 §8.1 and §9's NUnit chain: whether an assertion's subject is elapsed time and in what
/// unit a value compared with it is, and the <c>.After(n)</c> links of an NUnit constraint. Shapes,
/// not table rows (§15): matching is by name.
/// </summary>
internal static class ElapsedReader
{
    // A chain of locals deeper than this isn't followed, as §5.2's eight names.
    private const int MaxDepth = 8;

    private const double TicksPerMs = 10_000;

    // `d.TotalSeconds` and the rest on an elapsed duration: how many ms one unit is.
    private static readonly Dictionary<string, double> Totals = new(StringComparer.Ordinal)
    {
        ["TotalMilliseconds"] = 1,
        ["TotalSeconds"] = 1_000,
        ["TotalMinutes"] = 60_000,
        ["TotalHours"] = 3_600_000,
        ["TotalDays"] = 86_400_000,
        ["TotalMicroseconds"] = 0.001,
        ["Ticks"] = 1 / TicksPerMs,
    };

    // §9: NUnit's unit links after `.After(n)`; without one, n is ms.
    private static readonly Dictionary<string, double> DelayUnits = new(StringComparer.Ordinal)
    {
        ["Minutes"] = 60_000,
        ["Seconds"] = 1_000,
        ["MilliSeconds"] = 1,
    };

    /// <summary>The unit of a value compared with the subject, or null when the subject isn't elapsed time (§8.1).</summary>
    /// <param name="root">The subject's root (Spec 013 §8.1), in the caller's terms.</param>
    /// <param name="scopeOf">Where its names are looked up.</param>
    /// <returns>The unit, or null.</returns>
    public static ElapsedUnit? UnitOf(ExpressionSyntax root, ScopeOf scopeOf)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(scopeOf);
        return UnitOf(root, scopeOf, 0);
    }

    /// <summary>
    /// The <c>.After(n)</c> links of an NUnit constraint (§9), each with the scale its unit link
    /// gives (<c>.Seconds</c>: 1000; none: 1). <c>&amp;</c> and <c>|</c> are read on both sides.
    /// </summary>
    /// <param name="constraint">The constraint.</param>
    /// <returns>Each link's delay argument and scale, in source order.</returns>
    public static List<(ExpressionSyntax Delay, double MsPerUnit)> AfterLinks(ExpressionSyntax constraint)
    {
        ArgumentNullException.ThrowIfNull(constraint);
        List<(ExpressionSyntax, double)> links = [];
        Collect(constraint);
        return links;

        void Collect(ExpressionSyntax expression)
        {
            ExpressionSyntax e = SyntaxText.Strip(expression);
            if (e is BinaryExpressionSyntax binary && binary.Kind() is SyntaxKind.BitwiseAndExpression or SyntaxKind.BitwiseOrExpression)
            {
                Collect(binary.Left);
                Collect(binary.Right);
                return;
            }

            List<(SimpleNameSyntax Name, ArgumentListSyntax? Arguments)> chain = Chain(e);
            for (int i = 0; i < chain.Count; i++)
            {
                if (chain[i] is not { Name.Identifier.ValueText: "After", Arguments: { } arguments }
                    || Delay(arguments) is not { } delay)
                {
                    continue;
                }

                double scale = i + 1 < chain.Count && chain[i + 1] is { Arguments: null } unit
                    && DelayUnits.TryGetValue(unit.Name.Identifier.ValueText, out double ms)
                        ? ms
                        : 1;
                links.Add((delay, scale));
            }
        }
    }

    private static ElapsedUnit? UnitOf(ExpressionSyntax expression, ScopeOf scopeOf, int depth)
    {
        if (depth > MaxDepth)
            return null;

        switch (SyntaxText.Strip(expression))
        {
            case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access:
                switch (access.Name.Identifier.ValueText)
                {
                    case "Elapsed":
                        return ElapsedUnit.Duration;
                    case "ElapsedMilliseconds":
                        return ElapsedUnit.Number(1);
                    case "ElapsedTicks":
                        // Stopwatch ticks have no fixed length: Stopwatch.Frequency is per machine.
                        return ElapsedUnit.Unknown;
                    case { } total when Totals.TryGetValue(total, out double ms)
                        && UnitOf(access.Expression, scopeOf, depth) is { Kind: ElapsedUnitKind.Duration }:
                        return ElapsedUnit.Number(ms);
                    default:
                        return null;
                }

            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access } call:
                return access.Name.Identifier.ValueText switch
                {
                    "GetElapsedTime" when SyntaxText.TypeNameOf(access.Expression) == "Stopwatch" => ElapsedUnit.Duration,
                    "ExecutionTime" when call.ArgumentList.Arguments.Count == 0 => ElapsedUnit.Duration,
                    "ExecutionTimeOf" => ElapsedUnit.Duration,
                    _ => null,
                };

            case IdentifierNameSyntax name:
                {
                    // A local never written again is its initializer, read in its own method.
                    LocalScope scope = scopeOf(name);
                    return scope.Unchanged(name.Identifier.ValueText) is { Initializer.Value: { } initializer }
                        ? UnitOf(initializer, _ => scope, depth + 1)
                        : null;
                }

            default:
                return null;
        }
    }

    // `After(n)`, `After(n, pollingInterval)`: the delay, by position or name.
    private static ExpressionSyntax? Delay(ArgumentListSyntax arguments) => arguments.Arguments switch
    {
        [{ NameColon: null } first, ..] when arguments.Arguments.Count <= 2 => first.Expression,
        _ => arguments.Arguments.FirstOrDefault(a => a.NameColon?.Name.Identifier.ValueText is "delayInMilliseconds" or "delay")?.Expression,
    };

    // `Is.EqualTo(3).After(5).Seconds` gives Is, EqualTo(3), After(5), Seconds.
    private static List<(SimpleNameSyntax Name, ArgumentListSyntax? Arguments)> Chain(ExpressionSyntax expression)
    {
        List<(SimpleNameSyntax, ArgumentListSyntax?)> links = [];
        ExpressionSyntax current = expression;
        while (true)
        {
            switch (current)
            {
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax access } call:
                    links.Add((access.Name, call.ArgumentList));
                    current = access.Expression;
                    continue;
                case MemberAccessExpressionSyntax access:
                    links.Add((access.Name, null));
                    current = access.Expression;
                    continue;
            }

            links.Reverse();
            return links;
        }
    }
}

/// <summary>The kind of an <see cref="ElapsedUnit"/>.</summary>
internal enum ElapsedUnitKind
{
    /// <summary>Compared with a duration (<c>sw.Elapsed</c>).</summary>
    Duration,

    /// <summary>Compared with a number in a fixed unit (<c>sw.ElapsedMilliseconds</c>).</summary>
    Number,

    /// <summary>No fixed unit (<c>sw.ElapsedTicks</c>): always unresolved.</summary>
    Unknown,
}

/// <summary>What a value compared with an elapsed subject is read as (§8.1).</summary>
/// <param name="Kind">Its kind.</param>
/// <param name="MsPerUnit">For a number: how many ms one unit is.</param>
internal readonly record struct ElapsedUnit(ElapsedUnitKind Kind, double MsPerUnit)
{
    /// <summary>Compared with a duration.</summary>
    public static ElapsedUnit Duration { get; } = new(ElapsedUnitKind.Duration, 1);

    /// <summary>No fixed unit.</summary>
    public static ElapsedUnit Unknown { get; } = new(ElapsedUnitKind.Unknown, 0);

    /// <summary>Compared with a number in a unit.</summary>
    /// <param name="msPerUnit">How many ms one unit is.</param>
    /// <returns>The unit.</returns>
    public static ElapsedUnit Number(double msPerUnit) => new(ElapsedUnitKind.Number, msPerUnit);
}
