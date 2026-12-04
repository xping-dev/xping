// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Analyzers.CSharp.Assertions;

namespace Xping.Analyzers.CSharp.Timeouts;

/// <summary>
/// Spec 014 §5.2's name lookup, shared by the folders that read values through names (Spec 014's
/// time values, Spec 015's skip reasons): a helper parameter's argument, a local never written
/// again, a <c>const</c> or <c>readonly</c> field, a get-only property. Syntax only, one tree.
/// </summary>
internal sealed class NameLookup
{
    private readonly AssertionFile _file;
    private readonly Lazy<HashSet<string>> _written;

    /// <summary>Prepares the lookup for one tree.</summary>
    /// <param name="file">The tree's declarations.</param>
    public NameLookup(AssertionFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        _file = file;
        _written = new Lazy<HashSet<string>>(() => WrittenNames(file.Tree.GetRoot()));
    }

    /// <summary>
    /// The value a name holds: <c>N</c>, <c>this.N</c> or <c>T.N</c>. Null when the expression
    /// isn't such a name, the lookup finds nothing or more than one declaration, or the declaration
    /// isn't one whose value is known (§5.2).
    /// </summary>
    /// <param name="expression">The expression, without parentheses.</param>
    /// <param name="scope">The method whose locals its names may be; null outside a method body.</param>
    /// <returns>The value's syntax and where to fold it, or null.</returns>
    public NamedValue? Find(ExpressionSyntax expression, FoldScope? scope)
    {
        ArgumentNullException.ThrowIfNull(expression);
        switch (expression)
        {
            case IdentifierNameSyntax name:
                {
                    string identifier = name.Identifier.ValueText;

                    // Spec 014 §10: a helper parameter is its call's argument, folded where it was
                    // written; one that can't be mapped leaves the value unknown.
                    if (scope is not null && scope.IsParameter(identifier, out ExpressionSyntax? argument, out FoldScope? argumentScope))
                        return argument is null ? null : new NamedValue(null, argument, argumentScope, scope.Locals.DeclaredType(identifier));

                    // §5.2 step 1: the nearest declaration decides, whatever its kind.
                    if (scope is not null && scope.Locals.Declares(identifier))
                    {
                        return scope.Locals.Unchanged(identifier) is { Initializer.Value: { } initializer } declarator
                            ? new NamedValue(declarator, initializer, scope, scope.Locals.DeclaredType(identifier))
                            : null;
                    }

                    return Declared(_file.MembersInScope(name, identifier));
                }

            case MemberAccessExpressionSyntax access:
                return Members(access, scope) is { } members ? Declared(members) : null;
            default:
                return null;
        }
    }

    /// <summary>
    /// <c>T.N</c> and <c>this.N</c>: the members they may bind to, or null when it isn't such a name
    /// or <c>T</c> is a local (C# binds it there, and its members aren't read).
    /// </summary>
    /// <param name="access">The member access.</param>
    /// <param name="scope">The method whose locals its names may be.</param>
    /// <returns>The candidates, or null.</returns>
    public IReadOnlyList<SyntaxNode>? Members(MemberAccessExpressionSyntax access, FoldScope? scope)
    {
        ArgumentNullException.ThrowIfNull(access);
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

    /// <summary>The same-file members a simple name may bind to (Spec 014 §5.2).</summary>
    /// <param name="name">The name.</param>
    /// <returns>The candidates of the nearest step.</returns>
    public IReadOnlyList<SyntaxNode> MembersInScope(IdentifierNameSyntax name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return _file.MembersInScope(name, name.Identifier.ValueText);
    }

    // §5.2 step 2: a const or readonly field, or a get-only property, folded in its own class.
    private NamedValue? Declared(IReadOnlyList<SyntaxNode> members) => members switch
    {
        [VariableDeclaratorSyntax field] => Field(field),
        [PropertyDeclarationSyntax property] => Property(property),
        _ => null,
    };

    private NamedValue? Field(VariableDeclaratorSyntax declarator)
    {
        if (declarator is not { Initializer.Value: { } initializer, Parent: VariableDeclarationSyntax { Parent: FieldDeclarationSyntax field } declaration })
            return null;

        bool isConst = field.Modifiers.Any(SyntaxKind.ConstKeyword);
        bool isReadonly = field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword);
        return isConst || (isReadonly && !_written.Value.Contains(declarator.Identifier.ValueText))
            ? new NamedValue(declarator, initializer, null, declaration.Type)
            : null;
    }

    private NamedValue? Property(PropertyDeclarationSyntax property)
    {
        // The value that runs may be a derived class's.
        if (property.Modifiers.Any(m => m.Kind() is SyntaxKind.VirtualKeyword or SyntaxKind.AbstractKeyword or SyntaxKind.OverrideKeyword))
            return null;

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

        return expression is null ? null : new NamedValue(property, expression, null, property.Type);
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
}

/// <summary>What a name holds (Spec 014 §5.2).</summary>
/// <param name="Declaration">The declaration passed through, for cycle checks; null for a helper parameter.</param>
/// <param name="Value">The syntax of the value.</param>
/// <param name="Scope">Where the value's own names are looked up; null for a member's initializer.</param>
/// <param name="Type">The type written on the declaration, if any.</param>
internal sealed record NamedValue(SyntaxNode? Declaration, ExpressionSyntax Value, FoldScope? Scope, TypeSyntax? Type);
