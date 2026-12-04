// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Analyzers.CSharp.Assertions;

namespace Xping.Analyzers.CSharp.Mocks;

/// <summary>
/// What Spec 016 needs from one tree, shared by its tests: which libraries are in play (§4.3), the
/// creation and factory rows a call matches (§5.1, §7.2), and how often each name is written in the
/// file (§5.3).
/// </summary>
internal sealed class MockFile
{
    private readonly HashSet<string> _inPlay = new(StringComparer.Ordinal);
    private readonly Lazy<Dictionary<string, int>> _writes;

    /// <summary>Reads the tree.</summary>
    /// <param name="assertions">The tree's declarations.</param>
    /// <param name="patterns">The mock table.</param>
    public MockFile(AssertionFile assertions, MockPatterns patterns)
    {
        ArgumentNullException.ThrowIfNull(assertions);
        ArgumentNullException.ThrowIfNull(patterns);
        Assertions = assertions;
        Patterns = patterns;
        foreach (MockLibrary library in patterns.Libraries)
        {
            if (library.Using is null || assertions.Uses(library.Using))
                _inPlay.Add(library.Name);
        }

        _writes = new Lazy<Dictionary<string, int>>(() => Writes(assertions.Tree.GetRoot()));
    }

    /// <summary>The tree's declarations.</summary>
    public AssertionFile Assertions { get; }

    /// <summary>The mock table.</summary>
    public MockPatterns Patterns { get; }

    /// <summary>Whether a library's rows apply in this file (§4.3).</summary>
    /// <param name="library">The library.</param>
    /// <returns>True when its <c>when</c> holds.</returns>
    public bool InPlay(string library) => _inPlay.Contains(library);

    /// <summary>
    /// How often a name is written in the file, by its last identifier (<c>_m = …</c>,
    /// <c>this._m = …</c>): one per plain assignment, more for anything else.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns>The count.</returns>
    public int WritesOf(string name) => _writes.Value.GetValueOrDefault(name);

    /// <summary>The type name of a receiver (Spec 013 §2), an alias read as its target.</summary>
    /// <param name="receiver">The receiver.</param>
    /// <returns>The type name, or null.</returns>
    public string? TypeName(ExpressionSyntax receiver) =>
        SyntaxText.TypeNameOf(receiver) is { } name ? Assertions.Aliases.GetValueOrDefault(name, name) : null;

    /// <summary>
    /// The mock creation an expression is (§5.1), by form and name: <c>new T&lt;…&gt;(…)</c> (a
    /// target-typed <c>new</c> by its declaration's type), <c>T.M&lt;…&gt;(…)</c>, or
    /// <c>x.M&lt;T&lt;U&gt;&gt;()</c>.
    /// </summary>
    /// <param name="expression">The expression.</param>
    /// <param name="inPlayOnly">Whether the row's library must be in play; false asks only whether it has a creation's form.</param>
    /// <returns>The row and the mocked type, or null.</returns>
    public Creation? CreationOf(ExpressionSyntax expression, bool inPlayOnly = true)
    {
        foreach (MockRow row in Patterns.Rows)
        {
            if (row.Kind != MockKind.Creation || (inPlayOnly && !InPlay(row.Library)))
                continue;

            if (Mocked(expression, row) is { } mocked)
                return new Creation(row, mocked);
        }

        return null;
    }

    /// <summary>
    /// The AutoFixture construction a call starts (§7.2): <c>x.Create&lt;T&gt;()</c>,
    /// <c>x.Freeze&lt;T&gt;()</c>, or <c>x.Build&lt;T&gt;()…Create()</c>, with AutoFixture in play.
    /// Not when <c>T</c> is <c>Mock&lt;U&gt;</c> (a creation, §4.3) or an interface name, nor on a
    /// <c>MockRepository</c>.
    /// </summary>
    /// <param name="call">The call.</param>
    /// <returns>The row, the constructed type and the construction's last call, or null.</returns>
    public Factory? FactoryOf(InvocationExpressionSyntax call)
    {
        ArgumentNullException.ThrowIfNull(call);
        if (call.Expression is not MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression, Name: GenericNameSyntax { TypeArgumentList.Arguments: [{ } type] } name } access
            || call.ArgumentList.Arguments.Count != 0
            || IsMockRepository(access.Expression))
        {
            return null;
        }

        foreach (MockRow row in Patterns.Rows)
        {
            if (row.Kind != MockKind.Factory || !InPlay(row.Library) || name.Identifier.ValueText != row.Name)
                continue;

            if (CreationOf(call) is not null || TypeText.IsInterfaceName(type))
                return null;

            if (row.Until is null)
                return new Factory(row, type, call);

            return Until(call, row.Until) is { } last ? new Factory(row, type, last) : null;
        }

        return null;
    }

    /// <summary>
    /// The type a target-typed <c>new(…)</c> gets from its own declaration (§7.1): a local's or
    /// field's written type, or a property's. Null when the declaration doesn't write it.
    /// </summary>
    /// <param name="creation">The creation.</param>
    /// <returns>The type, or null.</returns>
    public static TypeSyntax? TargetType(ImplicitObjectCreationExpressionSyntax creation)
    {
        ArgumentNullException.ThrowIfNull(creation);
        TypeSyntax? type = creation.Parent switch
        {
            EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax declaration } } => declaration.Type,
            EqualsValueClauseSyntax { Parent: PropertyDeclarationSyntax property } => property.Type,
            _ => null,
        };

        return type is null || TypeText.IsVar(type) ? null : type;
    }

    private TypeSyntax? Mocked(ExpressionSyntax expression, MockRow row)
    {
        switch (row.Form)
        {
            case MockForm.New:
                {
                    TypeSyntax? type = expression switch
                    {
                        ObjectCreationExpressionSyntax creation => creation.Type,
                        ImplicitObjectCreationExpressionSyntax implicitCreation => TargetType(implicitCreation),
                        _ => null,
                    };

                    return type is not null && TypeText.LastName(type)?.Identifier.ValueText == row.Type && TypeText.Arguments(type) is [{ } mocked, ..]
                        ? mocked
                        : null;
                }

            case MockForm.Static:
                return expression is InvocationExpressionSyntax
                {
                    Expression: MemberAccessExpressionSyntax { Name: GenericNameSyntax { TypeArgumentList.Arguments: [{ } first, ..] } name } access,
                }
                    && name.Identifier.ValueText == row.Name
                    && TypeName(access.Expression) == row.StaticType
                        ? first
                        : null;
            case MockForm.Call:
                return expression is InvocationExpressionSyntax
                {
                    ArgumentList.Arguments.Count: 0,
                    Expression: MemberAccessExpressionSyntax { Name: GenericNameSyntax { TypeArgumentList.Arguments: [{ } outer] } called } receiver,
                }
                    && called.Identifier.ValueText == row.Name
                    && TypeText.LastName(outer)?.Identifier.ValueText == row.Type
                    && TypeText.Arguments(outer) is [{ } inner]
                    && !IsMockRepository(receiver.Expression)
                        ? inner
                        : null;
            default:
                return null;
        }
    }

    // §4.3: Moq's MockRepository is out of scope in v1, and its Create<T>() is nothing. A
    // receiver is one when it is created as one, or names a holder (a local, a parameter, or a
    // member, `this.` or not) declared as one: nothing else fits in it, however it is assigned. Only
    // a `var` local is read through its initializer.
    private bool IsMockRepository(ExpressionSyntax receiver)
    {
        ExpressionSyntax value = MockScope.Unwrap(receiver);
        if (value is MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax, Name: IdentifierNameSyntax member })
            return MemberIsMockRepository(member);

        if (value is IdentifierNameSyntax name)
        {
            string identifier = name.Identifier.ValueText;
            if (name.Ancestors().OfType<BaseMethodDeclarationSyntax>().FirstOrDefault() is { } method
                && new LocalScope(method) is { } locals
                && locals.Declares(identifier))
            {
                if (locals.DeclaredType(identifier) is { IsVar: false } declared)
                    return IsMockRepositoryType(declared);
                return locals.Unchanged(identifier)?.Initializer?.Value is { } initializer && CreatesMockRepository(initializer);
            }

            return MemberIsMockRepository(name);
        }

        return CreatesMockRepository(value);
    }

    private bool MemberIsMockRepository(IdentifierNameSyntax name) =>
        Assertions.MembersInScope(name, name.Identifier.ValueText) is [{ } member]
        && (MockScope.MemberType(member) is { } type && IsMockRepositoryType(type)
            || MockScope.MemberInitializer(member) is { } initializer && CreatesMockRepository(initializer));

    // A target-typed `new(…)` is read by its declared type, as everywhere else.
    private static bool CreatesMockRepository(ExpressionSyntax value) => MockScope.Unwrap(value) switch
    {
        ObjectCreationExpressionSyntax creation => IsMockRepositoryType(creation.Type),
        ImplicitObjectCreationExpressionSyntax implicitCreation => TargetType(implicitCreation) is { } type && IsMockRepositoryType(type),
        _ => false,
    };

    private static bool IsMockRepositoryType(TypeSyntax type) =>
        TypeText.LastName(type)?.Identifier.ValueText == "MockRepository";

    // A Build<T>() chain's last call: the first `.Create()` chained on it.
    private static InvocationExpressionSyntax? Until(InvocationExpressionSyntax start, string name)
    {
        SyntaxNode current = start;
        while (current.Parent is MemberAccessExpressionSyntax access && access.Expression == current
            && access.Parent is InvocationExpressionSyntax next && next.Expression == access)
        {
            if (access.Name is IdentifierNameSyntax { Identifier.ValueText: var called } && called == name && next.ArgumentList.Arguments.Count == 0)
                return next;
            current = next;
        }

        return null;
    }

    private static Dictionary<string, int> Writes(SyntaxNode root)
    {
        Dictionary<string, int> writes = new(StringComparer.Ordinal);
        foreach (SyntaxNode node in root.DescendantNodes())
        {
            switch (node)
            {
                case AssignmentExpressionSyntax a:
                    Add(a.Left, a.IsKind(SyntaxKind.SimpleAssignmentExpression) ? 1 : 2);
                    break;
                case PrefixUnaryExpressionSyntax u when u.Kind() is SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression:
                    Add(u.Operand, 2);
                    break;
                case PostfixUnaryExpressionSyntax u when u.Kind() is SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression:
                    Add(u.Operand, 2);
                    break;
                case ArgumentSyntax a when a.RefKindKeyword.Kind() is SyntaxKind.RefKeyword or SyntaxKind.OutKeyword:
                    Add(a.Expression, 2);
                    break;
            }
        }

        return writes;

        void Add(ExpressionSyntax target, int count)
        {
            switch (target)
            {
                // An object initializer's `P = …` sets the new object's member, not a name in scope.
                case IdentifierNameSyntax name when target.Parent?.Parent is not InitializerExpressionSyntax:
                    writes[name.Identifier.ValueText] = writes.GetValueOrDefault(name.Identifier.ValueText) + count;
                    break;
                case MemberAccessExpressionSyntax access:
                    writes[access.Name.Identifier.ValueText] = writes.GetValueOrDefault(access.Name.Identifier.ValueText) + count;
                    break;
                case TupleExpressionSyntax tuple:
                    foreach (ArgumentSyntax element in tuple.Arguments)
                        Add(element.Expression, count);
                    break;
                case ParenthesizedExpressionSyntax parenthesized:
                    Add(parenthesized.Expression, count);
                    break;
            }
        }
    }
}

/// <summary>A mock creation (§5.1).</summary>
/// <param name="Row">Its row.</param>
/// <param name="Mocked">The mocked type.</param>
internal sealed record Creation(MockRow Row, TypeSyntax Mocked);

/// <summary>An AutoFixture construction (§7.2).</summary>
/// <param name="Row">Its row.</param>
/// <param name="Type">The constructed type.</param>
/// <param name="Last">The construction's last call: the factory call, or a <c>Build</c> chain's <c>Create()</c>.</param>
internal sealed record Factory(MockRow Row, TypeSyntax Type, InvocationExpressionSyntax Last);
