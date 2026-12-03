// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Xping.Analyzers.CSharp.Assertions;

/// <summary>Matches a call to a table row (Spec 013 §5.3): binds its arguments as C# does, then checks their classes.</summary>
internal static class RowMatcher
{
    private static readonly HashSet<string> ConstraintStarts = new(StringComparer.Ordinal) { "Is", "Has", "Does", "Throws", "Contains" };

    /// <summary>
    /// The rows of one member that the call matches. More than one means the call is
    /// unrecognized; none, that the member has no row for it.
    /// </summary>
    /// <param name="rows">The rows of the call's member.</param>
    /// <param name="invocation">The call.</param>
    /// <param name="name">The invoked name, for its type arguments.</param>
    /// <returns>The matches, in row order.</returns>
    public static IReadOnlyList<RowMatch> Match(IReadOnlyList<AssertionRow> rows, InvocationExpressionSyntax invocation, SimpleNameSyntax name)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(invocation);
        ArgumentNullException.ThrowIfNull(name);

        return Match(rows, invocation.ArgumentList.Arguments, TypeArguments(name));
    }

    /// <summary>The rows the arguments and type arguments match: a call's, an attribute's or a constraint link's.</summary>
    /// <param name="rows">The candidate rows.</param>
    /// <param name="callArguments">The arguments, named ones with a <c>name:</c> label.</param>
    /// <param name="typeArguments">The written type arguments.</param>
    /// <returns>The matches, in row order.</returns>
    public static IReadOnlyList<RowMatch> Match(IReadOnlyList<AssertionRow> rows, IReadOnlyList<ArgumentSyntax> callArguments, IReadOnlyList<TypeSyntax> typeArguments) =>
        Match(rows, receiver: null, callArguments, typeArguments);

    /// <summary>
    /// The rows a chain link or prefix call matches (§4.3): the receiver binds to each row's first
    /// parameter, as an extension method's <c>this</c> does, and the arguments to the rest.
    /// </summary>
    /// <param name="rows">The candidate rows.</param>
    /// <param name="receiver">The receiver: the subject, or a placeholder for none (<see cref="AssertionScopes.NoSubject"/>); null for a call without one.</param>
    /// <param name="callArguments">The arguments, named ones with a <c>name:</c> label.</param>
    /// <param name="typeArguments">The written type arguments.</param>
    /// <returns>The matches, in row order.</returns>
    public static IReadOnlyList<RowMatch> Match(
        IReadOnlyList<AssertionRow> rows,
        ExpressionSyntax? receiver,
        IReadOnlyList<ArgumentSyntax> callArguments,
        IReadOnlyList<TypeSyntax> typeArguments)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(callArguments);
        ArgumentNullException.ThrowIfNull(typeArguments);

        int skip = receiver is null ? 0 : 1;
        HashSet<string> lambdaCalls = new(rows.SelectMany(r => r.LambdaCalls ?? []), StringComparer.Ordinal);

        List<RowMatch> matches = [];
        foreach (AssertionRow row in rows)
        {
            bool typesFit = row.TypeArgs switch
            {
                RowTypeArgs.None => typeArguments.Count == 0,
                RowTypeArgs.Expected => typeArguments.Count == 1,
                _ => true,
            };
            if (!typesFit || row.Parameters.Count < skip)
                continue;

            List<ArgumentBinder.Slot> slots = [.. row.Parameters.Skip(skip).Select(p => new ArgumentBinder.Slot(p.Name, p.Optional, p.IsParams))];
            if (ArgumentBinder.Bind(slots, callArguments) is not { } rest)
                continue;
            IReadOnlyList<IReadOnlyList<ExpressionSyntax>> bound = receiver is null ? rest : [[receiver], .. rest];

            Dictionary<RowParameter, IReadOnlyList<ExpressionSyntax>> arguments = [];
            bool accepted = true;
            for (int i = 0; i < row.Parameters.Count && accepted; i++)
            {
                RowParameter parameter = row.Parameters[i];
                IReadOnlyList<ExpressionSyntax> values = bound[i];
                accepted = values.All(v => parameter.Accepts.Contains(ClassOf(v)));
                if (values.Count > 0)
                    arguments[parameter] = values;
            }

            if (!accepted || !LambdaCallsMatch(row, arguments, lambdaCalls))
                continue;

            matches.Add(new RowMatch(row, arguments, row.TypeArgs == RowTypeArgs.Expected ? typeArguments[0] : null));
        }

        return matches;
    }

    /// <summary>The type arguments written on a name (<c>T</c> in <c>Throws&lt;T&gt;</c>).</summary>
    /// <param name="name">The name.</param>
    /// <returns>The type arguments; empty for a non-generic name.</returns>
    public static IReadOnlyList<TypeSyntax> TypeArguments(SimpleNameSyntax name) =>
        name is GenericNameSyntax generic ? [.. generic.TypeArgumentList.Arguments] : [];

    /// <summary>The class of an argument (§5.3).</summary>
    /// <param name="argument">The argument's expression.</param>
    /// <returns>The class.</returns>
    public static ArgumentClass ClassOf(ExpressionSyntax argument)
    {
        ArgumentNullException.ThrowIfNull(argument);
        ExpressionSyntax e = SyntaxText.Strip(argument);
        ExpressionSyntax unsigned = e is PrefixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.UnaryMinusExpression } minus
            ? SyntaxText.Strip(minus.Operand)
            : e;

        if (unsigned is LiteralExpressionSyntax number && number.IsKind(SyntaxKind.NumericLiteralExpression))
            return number.Token.Value is float or double or decimal ? ArgumentClass.Real : ArgumentClass.Int;

        switch (e)
        {
            case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression):
            case InterpolatedStringExpressionSyntax:
                return ArgumentClass.String;
            case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.TrueLiteralExpression):
                return ArgumentClass.True;
            case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.FalseLiteralExpression):
                return ArgumentClass.False;
            case AnonymousFunctionExpressionSyntax:
                return ArgumentClass.Lambda;
            case ObjectCreationExpressionSyntax creation when SyntaxText.TypeNameOf(creation.Type) == "TimeSpan":
                return ArgumentClass.TimeSpan;
        }

        string? start = LeadingName(e);
        if (start == "TimeSpan")
            return ArgumentClass.TimeSpan;
        if (start == "Times")
            return ArgumentClass.Times;
        if (start is not null && ConstraintStarts.Contains(start))
            return ArgumentClass.Constraint;

        return e is BaseObjectCreationExpressionSyntax or ArrayCreationExpressionSyntax
            or ImplicitArrayCreationExpressionSyntax or AnonymousObjectCreationExpressionSyntax
            ? ArgumentClass.Creation
            : ArgumentClass.Other;
    }

    // The identifier an expression starts with when a `.` follows it: `Is` in `Is.EqualTo(3)`.
    private static string? LeadingName(ExpressionSyntax expression)
    {
        SyntaxToken first = expression.GetFirstToken();
        return first.IsKind(SyntaxKind.IdentifierToken) && first.GetNextToken().IsKind(SyntaxKind.DotToken)
            ? first.ValueText
            : null;
    }

    // §5.2 lambdaCalls: a row with the list needs its lambda's body to call one of them; a row of
    // the same member without it needs the body to call none of the member's lists.
    private static bool LambdaCallsMatch(
        AssertionRow row,
        Dictionary<RowParameter, IReadOnlyList<ExpressionSyntax>> arguments,
        HashSet<string> memberLambdaCalls)
    {
        if (memberLambdaCalls.Count == 0)
            return true;

        HashSet<string> called = new(StringComparer.Ordinal);
        foreach (ExpressionSyntax value in arguments.Values.SelectMany(v => v))
        {
            if (SyntaxText.Strip(value) is AnonymousFunctionExpressionSyntax lambda)
            {
                foreach (InvocationExpressionSyntax call in lambda.DescendantNodes().OfType<InvocationExpressionSyntax>())
                {
                    if (SyntaxText.InvokedName(call) is { } name)
                        called.Add(name.Identifier.ValueText);
                }
            }
        }

        return row.LambdaCalls is { } wanted
            ? wanted.Any(called.Contains)
            : !memberLambdaCalls.Any(called.Contains);
    }
}

/// <summary>A row a call matched, with the arguments bound to each of its parameters.</summary>
/// <param name="Row">The row.</param>
/// <param name="Arguments">The arguments of each parameter that has any; a <c>params</c> parameter may have several.</param>
/// <param name="TypeArgument">The type argument, for a row whose type argument is the expected value.</param>
internal sealed record RowMatch(
    AssertionRow Row,
    IReadOnlyDictionary<RowParameter, IReadOnlyList<ExpressionSyntax>> Arguments,
    TypeSyntax? TypeArgument)
{
    /// <summary>The single argument of the first parameter with the role, or null.</summary>
    /// <param name="role">The role.</param>
    /// <returns>The argument.</returns>
    public ExpressionSyntax? Argument(ParameterRoleKind role) =>
        Row.WithRole(role) is { } parameter && Arguments.TryGetValue(parameter, out IReadOnlyList<ExpressionSyntax>? values) && values.Count == 1
            ? values[0]
            : null;
}

/// <summary>Binds call arguments to parameters as C# does (§5.3, §12.2): positional, then named, a <c>params</c> array taking the rest.</summary>
internal static class ArgumentBinder
{
    /// <summary>Binds the arguments.</summary>
    /// <param name="slots">The parameters, in declaration order.</param>
    /// <param name="arguments">The call's arguments.</param>
    /// <returns>Each parameter's arguments, or null when the call doesn't bind: an argument left over or unknown, or a required parameter unbound.</returns>
    public static IReadOnlyList<IReadOnlyList<ExpressionSyntax>>? Bind(IReadOnlyList<Slot> slots, IReadOnlyList<ArgumentSyntax> arguments)
    {
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(arguments);

        List<ExpressionSyntax>[] bound = [.. slots.Select(_ => new List<ExpressionSyntax>())];
        int position = 0;
        bool positionalAllowed = true;
        foreach (ArgumentSyntax argument in arguments)
        {
            if (argument.NameColon is { } label)
            {
                int index = IndexOf(slots, label.Name.Identifier.ValueText);
                if (index < 0 || bound[index].Count > 0)
                    return null;
                bound[index].Add(argument.Expression);

                // C# 7.2: a named argument in its own position lets positional ones follow.
                if (index == position)
                    position++;
                else
                    positionalAllowed = false;
                continue;
            }

            if (!positionalAllowed || position >= slots.Count)
                return null;

            bound[position].Add(argument.Expression);
            if (!slots[position].IsParams)
                position++;
        }

        for (int i = 0; i < slots.Count; i++)
        {
            if (bound[i].Count == 0 && !slots[i].Optional && !slots[i].IsParams)
                return null;
        }

        return bound;
    }

    private static int IndexOf(IReadOnlyList<Slot> slots, string name)
    {
        for (int i = 0; i < slots.Count; i++)
        {
            if (string.Equals(slots[i].Name, name, StringComparison.Ordinal))
                return i;
        }

        return -1;
    }

    /// <summary>One parameter.</summary>
    /// <param name="Name">Its name, for named arguments.</param>
    /// <param name="Optional">It may be left out.</param>
    /// <param name="IsParams">A <c>params</c> array.</param>
    internal sealed record Slot(string Name, bool Optional, bool IsParams);
}
