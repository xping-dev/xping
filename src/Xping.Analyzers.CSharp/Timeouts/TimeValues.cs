// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Analyzers.CSharp.Assertions;

namespace Xping.Analyzers.CSharp.Timeouts;

/// <summary>
/// Folds an expression to a time value (Spec 014 §5): literals, <c>TimeSpan</c> forms, arithmetic,
/// and names declared in the same tree (§5.2). Syntax only; anything it isn't sure of is
/// <see cref="TimeValue.Unresolved"/>.
/// </summary>
internal sealed class TimeValues
{
    // §5.2: a value may pass through at most this many names.
    private const int MaxNames = 8;

    private const double TicksPerMs = 10_000;

    // §5.1's TimeSpan units, largest first, in ms; the .NET 9 integer overloads take them in this order.
    private static readonly string[] Units = ["days", "hours", "minutes", "seconds", "milliseconds", "microseconds"];
    private static readonly double[] UnitMs = [86_400_000, 3_600_000, 60_000, 1_000, 1, 0.001];

    private static readonly Dictionary<string, int> FromMethods = new(StringComparer.Ordinal)
    {
        ["FromDays"] = 0,
        ["FromHours"] = 1,
        ["FromMinutes"] = 2,
        ["FromSeconds"] = 3,
        ["FromMilliseconds"] = 4,
        ["FromMicroseconds"] = 5,
    };

    // FluentAssertions.Extensions and Humanizer: `250.Milliseconds()`.
    private static readonly Dictionary<string, double> Extensions = new(StringComparer.Ordinal)
    {
        ["Milliseconds"] = 1,
        ["Seconds"] = 1_000,
        ["Minutes"] = 60_000,
        ["Hours"] = 3_600_000,
        ["Days"] = 86_400_000,
        ["Ticks"] = 1 / TicksPerMs,
    };

    // `d.TotalSeconds` and the rest: how many ms one unit is.
    private static readonly Dictionary<string, double> Totals = new(StringComparer.Ordinal)
    {
        ["TotalMilliseconds"] = 1,
        ["TotalSeconds"] = 1_000,
        ["TotalMinutes"] = 60_000,
        ["TotalHours"] = 3_600_000,
        ["TotalDays"] = 86_400_000,
        ["TotalMicroseconds"] = 0.001,
    };

    private static readonly HashSet<string> IntegerTypes = new(StringComparer.Ordinal)
    {
        "int", "long", "short", "byte", "uint", "ulong", "ushort", "sbyte", "nint", "nuint",
        "Int32", "Int64", "Int16", "Byte", "UInt32", "UInt64", "UInt16", "SByte",
    };

    private static readonly HashSet<string> RealTypes = new(StringComparer.Ordinal) { "double", "float", "decimal", "Double", "Single", "Decimal" };

    private readonly AssertionFile _file;
    private readonly Lazy<HashSet<string>> _written;

    /// <summary>Prepares folding for one tree.</summary>
    /// <param name="file">The tree's declarations.</param>
    public TimeValues(AssertionFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        _file = file;
        _written = new Lazy<HashSet<string>>(() => WrittenNames(file.Tree.GetRoot()));
    }

    /// <summary>Folds an expression (§5.1).</summary>
    /// <param name="expression">The expression.</param>
    /// <param name="scope">The method whose locals its names may be; null outside a method body.</param>
    /// <returns>The value.</returns>
    public TimeValue Fold(ExpressionSyntax expression, FoldScope? scope)
    {
        ArgumentNullException.ThrowIfNull(expression);
        return Fold(expression, scope, new State());
    }

    /// <summary>
    /// The type written on the declaration a name finds (§5.2, used by §7.3): a local's or
    /// parameter's, a field's or a property's. Null when the expression isn't a name, the lookup
    /// finds nothing or more than one, or no type is written.
    /// </summary>
    /// <param name="expression">The expression.</param>
    /// <param name="scope">The method whose locals its names may be.</param>
    /// <returns>The type syntax, or null.</returns>
    public TypeSyntax? DeclaredType(ExpressionSyntax expression, FoldScope? scope)
    {
        ArgumentNullException.ThrowIfNull(expression);
        return SyntaxText.Strip(expression) switch
        {
            IdentifierNameSyntax name when scope?.Locals.Declares(name.Identifier.ValueText) == true => scope.Locals.DeclaredType(name.Identifier.ValueText),
            IdentifierNameSyntax name => TypeOf(_file.MembersInScope(name, name.Identifier.ValueText)),
            MemberAccessExpressionSyntax access when Members(access, scope) is { } members => TypeOf(members),
            _ => null,
        };
    }

    /// <summary>The type name a type is written as: its rightmost identifier or keyword, <c>?</c> dropped.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The name, or null for a tuple, array or pointer.</returns>
    public static string? TypeNameOf(TypeSyntax? type) => type switch
    {
        NullableTypeSyntax nullable => TypeNameOf(nullable.ElementType),
        PredefinedTypeSyntax predefined => predefined.Keyword.ValueText,
        NameSyntax name => SyntaxText.TypeNameOf(name),
        _ => null,
    };

    private TimeValue Fold(ExpressionSyntax expression, FoldScope? scope, State state)
    {
        switch (expression)
        {
            case ParenthesizedExpressionSyntax p:
                return Fold(p.Expression, scope, state);
            case CheckedExpressionSyntax c:
                return Fold(c.Expression, scope, state);
            case PostfixUnaryExpressionSyntax s when s.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                return Fold(s.Operand, scope, state);
            case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.NumericLiteralExpression):
                return Literal(literal.Token);
            case PrefixUnaryExpressionSyntax minus when minus.IsKind(SyntaxKind.UnaryMinusExpression):
                return Fold(minus.Operand, scope, state).Negated();
            case PrefixUnaryExpressionSyntax plus when plus.IsKind(SyntaxKind.UnaryPlusExpression):
                return Fold(plus.Operand, scope, state);
            case CastExpressionSyntax cast:
                return Cast(cast.Type, Fold(cast.Expression, scope, state));
            case BinaryExpressionSyntax binary:
                return Binary(binary.Kind(), Fold(binary.Left, scope, state), Fold(binary.Right, scope, state));
            case InvocationExpressionSyntax call:
                return Call(call, scope, state);
            case ObjectCreationExpressionSyntax creation when SyntaxText.TypeNameOf(creation.Type) == "TimeSpan":
                return NewTimeSpan(creation.ArgumentList?.Arguments ?? default, scope, state);
            case MemberAccessExpressionSyntax access:
                return Member(access, scope, state);
            case IdentifierNameSyntax name:
                return Name(name, scope, state);
            default:
                return TimeValue.Unresolved;
        }
    }

    private static TimeValue Literal(SyntaxToken token) => token.Value switch
    {
        int or uint or long or ulong => TimeValue.Number(Convert.ToDouble(token.Value, CultureInfo.InvariantCulture), integer: true),
        float or double or decimal => TimeValue.Number(Convert.ToDouble(token.Value, CultureInfo.InvariantCulture), integer: false),
        _ => TimeValue.Unresolved,
    };

    private static TimeValue Cast(TypeSyntax type, TimeValue value)
    {
        if (value.Kind != TimeValueKind.Number)
            return TimeValue.Unresolved;
        string? name = TypeNameOf(type);
        if (name is not null && IntegerTypes.Contains(name))
            return TimeValue.Number(Math.Truncate(value.Value), integer: true);
        if (name is not null && RealTypes.Contains(name))
            return TimeValue.Number(value.Value, integer: false);
        return TimeValue.Unresolved;
    }

    private static TimeValue Binary(SyntaxKind kind, TimeValue left, TimeValue right)
    {
        if (left.Kind == TimeValueKind.Unresolved || right.Kind == TimeValueKind.Unresolved)
            return TimeValue.Unresolved;

        bool numbers = left.Kind == TimeValueKind.Number && right.Kind == TimeValueKind.Number;
        bool durations = left.Kind == TimeValueKind.Duration && right.Kind == TimeValueKind.Duration;
        bool integer = numbers && left.IsInteger && right.IsInteger;
        switch (kind)
        {
            case SyntaxKind.AddExpression when numbers:
                return TimeValue.Number(left.Value + right.Value, integer);
            case SyntaxKind.SubtractExpression when numbers:
                return TimeValue.Number(left.Value - right.Value, integer);
            case SyntaxKind.MultiplyExpression when numbers:
                return TimeValue.Number(left.Value * right.Value, integer);
            case SyntaxKind.DivideExpression when numbers:
                // C# truncates an integer division; one by zero throws.
                if (integer)
                    return right.Value == 0 ? TimeValue.Unresolved : TimeValue.Number(Math.Truncate(left.Value / right.Value), integer: true);
                return TimeValue.Number(left.Value / right.Value, integer: false);
            case SyntaxKind.AddExpression when durations:
                return TimeValue.Duration(left.Value + right.Value);
            case SyntaxKind.SubtractExpression when durations:
                return TimeValue.Duration(left.Value - right.Value);
            case SyntaxKind.MultiplyExpression when left.Kind == TimeValueKind.Duration && right.Kind == TimeValueKind.Number:
                return TimeValue.Duration(left.Value * right.Value);
            case SyntaxKind.MultiplyExpression when left.Kind == TimeValueKind.Number && right.Kind == TimeValueKind.Duration:
                return TimeValue.Duration(left.Value * right.Value);
            case SyntaxKind.DivideExpression when left.Kind == TimeValueKind.Duration && right.Kind == TimeValueKind.Number:
                return TimeValue.Duration(left.Value / right.Value);
            default:
                return TimeValue.Unresolved;
        }
    }

    private TimeValue Call(InvocationExpressionSyntax call, FoldScope? scope, State state)
    {
        if (call.Expression is not MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access)
            return TimeValue.Unresolved;
        string method = access.Name.Identifier.ValueText;
        SeparatedSyntaxList<ArgumentSyntax> arguments = call.ArgumentList.Arguments;

        // TimeSpan.FromX(…).
        if (SyntaxText.TypeNameOf(access.Expression) == "TimeSpan")
        {
            if (method == "FromTicks")
            {
                return arguments is [{ NameColon: null or { Name.Identifier.ValueText: "value" or "ticks" } } ticks]
                    && Fold(ticks.Expression, scope, state) is { Kind: TimeValueKind.Number } t
                        ? TimeValue.Duration(t.Value / TicksPerMs)
                        : TimeValue.Unresolved;
            }

            return FromMethods.TryGetValue(method, out int start) ? FromUnits(start, arguments, scope, state) : TimeValue.Unresolved;
        }

        // `n.Seconds()` on a number.
        if (arguments.Count == 0 && Extensions.TryGetValue(method, out double ms)
            && Fold(access.Expression, scope, state) is { Kind: TimeValueKind.Number } n)
        {
            return TimeValue.Duration(n.Value * ms);
        }

        return TimeValue.Unresolved;
    }

    // `TimeSpan.FromSeconds(2)`, `FromSeconds(1, 500)`, `FromMinutes(minutes: 1, seconds: 30)`: each
    // extra argument is the next smaller unit, named ones by their unit (§5.1).
    private TimeValue FromUnits(int start, SeparatedSyntaxList<ArgumentSyntax> arguments, FoldScope? scope, State state)
    {
        if (arguments.Count == 0)
            return TimeValue.Unresolved;

        bool[] bound = new bool[Units.Length];
        double total = 0;
        int position = start;
        foreach (ArgumentSyntax argument in arguments)
        {
            int unit;
            if (argument.NameColon is { } label)
            {
                string name = label.Name.Identifier.ValueText;
                unit = name == "value" ? start : Array.IndexOf(Units, name);
                if (unit < start)
                    return TimeValue.Unresolved;
            }
            else
            {
                unit = position++;
            }

            if (unit >= Units.Length || bound[unit])
                return TimeValue.Unresolved;
            bound[unit] = true;

            if (Fold(argument.Expression, scope, state) is not { Kind: TimeValueKind.Number } value)
                return TimeValue.Unresolved;
            total += value.Value * UnitMs[unit];
        }

        return TimeValue.Duration(total);
    }

    // `new TimeSpan(ticks)`, `(h, m, s)`, `(d, h, m, s)`, `(d, h, m, s, ms)`, `(d, h, m, s, ms, µs)`.
    private TimeValue NewTimeSpan(SeparatedSyntaxList<ArgumentSyntax> arguments, FoldScope? scope, State state)
    {
        if (arguments.Any(a => a.NameColon is not null))
            return TimeValue.Unresolved;

        List<TimeValue> values = [.. arguments.Select(a => Fold(a.Expression, scope, state))];
        if (values.Any(v => v.Kind != TimeValueKind.Number))
            return TimeValue.Unresolved;

        int first = values.Count switch
        {
            1 => -1,
            3 => 1,
            4 or 5 or 6 => 0,
            _ => -2,
        };
        if (first == -2)
            return TimeValue.Unresolved;
        if (first == -1)
            return TimeValue.Duration(values[0].Value / TicksPerMs);

        double total = 0;
        for (int i = 0; i < values.Count; i++)
            total += values[i].Value * UnitMs[first + i];
        return TimeValue.Duration(total);
    }

    private TimeValue Member(MemberAccessExpressionSyntax access, FoldScope? scope, State state)
    {
        if (!access.IsKind(SyntaxKind.SimpleMemberAccessExpression))
            return TimeValue.Unresolved;

        string name = access.Name.Identifier.ValueText;
        string? typeName = access.Expression is PredefinedTypeSyntax predefined
            ? predefined.Keyword.ValueText
            : SyntaxText.TypeNameOf(access.Expression);

        switch (typeName, name)
        {
            case ("int" or "Int32", "MaxValue"):
                return TimeValue.Number(int.MaxValue, integer: true);
            case ("TimeSpan", "Zero"):
                return TimeValue.Duration(0);
            case ("Timeout", "Infinite"):
                return TimeValue.Number(-1, integer: true);
            case ("Timeout", "InfiniteTimeSpan"):
                return TimeValue.Duration(-1);
            case ("TestTimeout", "Infinite"):
                return TimeValue.Number(int.MaxValue, integer: true);
        }

        // `d.TotalSeconds`, `d.Ticks` on a duration.
        if (Totals.TryGetValue(name, out double unit) || name == "Ticks")
        {
            TimeValue of = Fold(access.Expression, scope, state);
            if (of.Kind == TimeValueKind.Duration)
                return name == "Ticks" ? TimeValue.Number(Math.Truncate(of.Value * TicksPerMs), integer: true) : TimeValue.Number(of.Value / unit, integer: false);
        }

        return Members(access, scope) is { } members ? Declared(members, state) : TimeValue.Unresolved;
    }

    // `T.N` and `this.N`: the members they may bind to, or null when it isn't such a name or `T` is
    // a local (C# binds it there, and its members aren't read).
    private IReadOnlyList<SyntaxNode>? Members(MemberAccessExpressionSyntax access, FoldScope? scope)
    {
        if (!access.IsKind(SyntaxKind.SimpleMemberAccessExpression))
            return null;

        string name = access.Name.Identifier.ValueText;
        switch (access.Expression)
        {
            case ThisExpressionSyntax:
                return _file.MembersInScope(access, name);
            case IdentifierNameSyntax receiver when scope?.Locals.Declares(receiver.Identifier.ValueText) == true:
                return null;
            case IdentifierNameSyntax or MemberAccessExpressionSyntax or AliasQualifiedNameSyntax:
                return SyntaxText.TypeNameOf(access.Expression) is { } typeName ? _file.MembersOfType(typeName, name) : null;
            default:
                return null;
        }
    }

    private TimeValue Name(IdentifierNameSyntax name, FoldScope? scope, State state)
    {
        string identifier = name.Identifier.ValueText;

        // §10: a helper parameter is its call's argument, folded where it was written; one that
        // can't be mapped leaves the value unknown.
        if (scope is not null && scope.IsParameter(identifier, out ExpressionSyntax? argument, out FoldScope? argumentScope))
            return argument is null ? TimeValue.Unresolved : Typed(scope.Locals.DeclaredType(identifier), Fold(argument, argumentScope, state));

        if (scope is not null && scope.Locals.Declares(identifier))
        {
            // §5.2 step 1: the nearest declaration decides, whatever its kind.
            if (scope.Locals.Unchanged(identifier) is not { Initializer.Value: { } initializer } declarator || !state.Enter(declarator))
                return TimeValue.Unresolved;
            TimeValue value = Typed(scope.Locals.DeclaredType(identifier), Fold(initializer, scope, state));
            state.Leave(declarator);
            return value;
        }

        return Declared(_file.MembersInScope(name, identifier), state);
    }

    // §5.2 step 2: a const or readonly field, or a get-only property, folded in its own class.
    private TimeValue Declared(IReadOnlyList<SyntaxNode> members, State state)
    {
        if (members is not [{ } member] || !state.Enter(member))
            return TimeValue.Unresolved;

        TimeValue value = member switch
        {
            VariableDeclaratorSyntax field => Field(field, state),
            PropertyDeclarationSyntax property => Property(property, state),
            _ => TimeValue.Unresolved,
        };
        state.Leave(member);
        return value;
    }

    private TimeValue Field(VariableDeclaratorSyntax declarator, State state)
    {
        if (declarator is not { Initializer.Value: { } initializer, Parent: VariableDeclarationSyntax { Parent: FieldDeclarationSyntax field } declaration })
            return TimeValue.Unresolved;

        bool isConst = field.Modifiers.Any(SyntaxKind.ConstKeyword);
        bool isReadonly = field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword);
        if (!isConst && !(isReadonly && !_written.Value.Contains(declarator.Identifier.ValueText)))
            return TimeValue.Unresolved;

        return Typed(declaration.Type, Fold(initializer, null, state));
    }

    private TimeValue Property(PropertyDeclarationSyntax property, State state)
    {
        // The value that runs may be a derived class's.
        if (property.Modifiers.Any(m => m.Kind() is SyntaxKind.VirtualKeyword or SyntaxKind.AbstractKeyword or SyntaxKind.OverrideKeyword))
            return TimeValue.Unresolved;

        ExpressionSyntax? expression = null;
        if (property.ExpressionBody is { } arrow)
        {
            expression = arrow.Expression;
        }
        else if (property.AccessorList is { Accessors: [{ } get] } && get.IsKind(SyntaxKind.GetAccessorDeclaration))
        {
            if (get.ExpressionBody is { } getArrow)
                expression = getArrow.Expression;
            else if (get.Body is { Statements: [ReturnStatementSyntax { Expression: { } returned }] })
                expression = returned;
            else if (get.Body is null && property.Initializer is { } initializer && !_written.Value.Contains(property.Identifier.ValueText))
                expression = initializer.Value;
        }

        return expression is null ? TimeValue.Unresolved : Typed(property.Type, Fold(expression, null, state));
    }

    // §5.1: a written type sets whether a number is an integer or a real; a number where a
    // TimeSpan is declared, or back, isn't a value this spec trusts.
    private static TimeValue Typed(TypeSyntax? type, TimeValue value)
    {
        if (value.Kind == TimeValueKind.Unresolved)
            return value;

        string? name = TypeNameOf(type);
        if (name is null || name == "var")
            return value;
        if (IntegerTypes.Contains(name))
            return value.Kind == TimeValueKind.Number ? TimeValue.Number(value.Value, integer: true) : TimeValue.Unresolved;
        if (RealTypes.Contains(name))
            return value.Kind == TimeValueKind.Number ? TimeValue.Number(value.Value, integer: false) : TimeValue.Unresolved;
        if (name == "TimeSpan")
            return value.Kind == TimeValueKind.Duration ? value : TimeValue.Unresolved;
        return value;
    }

    // §5.2: names assigned, incremented or passed by ref or out anywhere in the tree, by their last
    // identifier: `Timeout = …`, `this.Timeout = …` and `Settings.Timeout = …` all write `Timeout`.
    private static HashSet<string> WrittenNames(SyntaxNode root)
    {
        HashSet<string> written = new(StringComparer.Ordinal);
        foreach (SyntaxNode node in root.DescendantNodes())
        {
            switch (node)
            {
                case AssignmentExpressionSyntax a:
                    Add(a.Left);
                    break;
                case PrefixUnaryExpressionSyntax u when u.Kind() is SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression:
                    Add(u.Operand);
                    break;
                case PostfixUnaryExpressionSyntax u when u.Kind() is SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression:
                    Add(u.Operand);
                    break;
                case ArgumentSyntax a when a.RefKindKeyword.Kind() is SyntaxKind.RefKeyword or SyntaxKind.OutKeyword:
                    Add(a.Expression);
                    break;
            }
        }

        return written;

        void Add(ExpressionSyntax target)
        {
            switch (target)
            {
                case IdentifierNameSyntax name:
                    written.Add(name.Identifier.ValueText);
                    break;
                case MemberAccessExpressionSyntax access:
                    written.Add(access.Name.Identifier.ValueText);
                    break;
                case TupleExpressionSyntax tuple:
                    foreach (ArgumentSyntax element in tuple.Arguments)
                        Add(element.Expression);
                    break;
                case ParenthesizedExpressionSyntax parenthesized:
                    Add(parenthesized.Expression);
                    break;
            }
        }
    }

    private static TypeSyntax? TypeOf(IReadOnlyList<SyntaxNode>? members) => members switch
    {
        [VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax declaration }] => declaration.Type,
        [PropertyDeclarationSyntax property] => property.Type,
        _ => null,
    };

    // The names a value is passing through: at most eight, none twice (a cycle).
    private sealed class State
    {
        private readonly HashSet<SyntaxNode> _open = [];

        public bool Enter(SyntaxNode declaration) => _open.Count < MaxNames && _open.Add(declaration);

        public void Leave(SyntaxNode declaration) => _open.Remove(declaration);
    }
}

/// <summary>The kind of a <see cref="TimeValue"/>.</summary>
internal enum TimeValueKind
{
    /// <summary>Not folded.</summary>
    Unresolved,

    /// <summary>A number, in the API's unit (ms for every API this spec reads).</summary>
    Number,

    /// <summary>A <c>TimeSpan</c>, kept in ms.</summary>
    Duration,
}

/// <summary>A folded value (§5.1).</summary>
/// <param name="Kind">Its kind.</param>
/// <param name="Value">A number's value, or a duration in ms.</param>
/// <param name="IsInteger">For a number: an integer rather than a real.</param>
internal readonly record struct TimeValue(TimeValueKind Kind, double Value, bool IsInteger)
{
    /// <summary>Not folded.</summary>
    public static TimeValue Unresolved { get; } = new(TimeValueKind.Unresolved, 0, false);

    /// <summary>A number; not finite is unresolved.</summary>
    /// <param name="value">The value.</param>
    /// <param name="integer">Whether it is an integer.</param>
    /// <returns>The value.</returns>
    public static TimeValue Number(double value, bool integer) =>
        double.IsFinite(value) ? new(TimeValueKind.Number, value, integer) : Unresolved;

    /// <summary>A duration in ms; not finite is unresolved.</summary>
    /// <param name="ms">The duration.</param>
    /// <returns>The value.</returns>
    public static TimeValue Duration(double ms) =>
        double.IsFinite(ms) ? new(TimeValueKind.Duration, ms, false) : Unresolved;

    /// <summary>The value negated.</summary>
    /// <returns>The negation; unresolved stays so.</returns>
    public TimeValue Negated() => Kind == TimeValueKind.Unresolved ? this : this with { Value = -Value };
}
