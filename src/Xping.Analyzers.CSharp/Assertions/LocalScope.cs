// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Xping.Analyzers.CSharp.Assertions;

/// <summary>
/// The locals of one method body (a test or a helper), with what Spec 013 §7.3 asks of each: its
/// initializer, and whether it is ever written again. Syntax only: a name declared twice in the
/// body (two scopes) is not trusted.
/// </summary>
internal sealed class LocalScope
{
    private readonly Dictionary<string, LocalVariable?> _locals = new(StringComparer.Ordinal);
    private readonly HashSet<string> _written = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LocalFunctionStatementSyntax?> _functions = new(StringComparer.Ordinal);

    /// <summary>Reads the locals of a method.</summary>
    /// <param name="method">The method.</param>
    public LocalScope(BaseMethodDeclarationSyntax method)
    {
        ArgumentNullException.ThrowIfNull(method);
        Body = (SyntaxNode?)method.Body ?? method.ExpressionBody;

        foreach (ParameterSyntax parameter in method.ParameterList.Parameters)
            Declare(parameter.Identifier, null, parameter.Type);

        foreach (SyntaxNode node in Body?.DescendantNodes() ?? [])
        {
            switch (node)
            {
                case VariableDeclaratorSyntax v:
                    Declare(v.Identifier, v, (v.Parent as VariableDeclarationSyntax)?.Type);
                    break;
                case LocalFunctionStatementSyntax f:
                    _functions[f.Identifier.ValueText] = _functions.ContainsKey(f.Identifier.ValueText) ? null : f;
                    break;
                case SingleVariableDesignationSyntax d:
                    Declare(d.Identifier, null, d.Parent switch
                    {
                        DeclarationExpressionSyntax e => e.Type,
                        DeclarationPatternSyntax e => e.Type,
                        _ => null,
                    });
                    break;
                case ForEachStatementSyntax f:
                    Declare(f.Identifier, null, f.Type);
                    break;
                case CatchDeclarationSyntax c when c.Identifier.IsKind(SyntaxKind.IdentifierToken):
                    Declare(c.Identifier, null, c.Type);
                    break;
                case ParameterSyntax p:
                    Declare(p.Identifier, null, p.Type);
                    break;
                case FromClauseSyntax q:
                    Declare(q.Identifier, null, null);
                    break;
                case LetClauseSyntax q:
                    Declare(q.Identifier, null, null);
                    break;
                case JoinClauseSyntax q:
                    Declare(q.Identifier, null, null);
                    break;
                case QueryContinuationSyntax q:
                    Declare(q.Identifier, null, null);
                    break;
                case AssignmentExpressionSyntax a:
                    Written(a.Left);
                    break;
                case PrefixUnaryExpressionSyntax u when u.Kind() is SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression:
                    Written(u.Operand);
                    break;
                case PostfixUnaryExpressionSyntax u when u.Kind() is SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression:
                    Written(u.Operand);
                    break;
                case ArgumentSyntax a when a.RefKindKeyword.Kind() is SyntaxKind.RefKeyword or SyntaxKind.OutKeyword:
                    Written(a.Expression);
                    break;
            }
        }
    }

    /// <summary>The body the locals are declared in: a block or an arrow expression; null without one.</summary>
    public SyntaxNode? Body { get; }

    /// <summary>The local's declarator, when it is declared once in the body with an initializer and never written again.</summary>
    /// <param name="name">The local's name.</param>
    /// <returns>The declarator, or null.</returns>
    public VariableDeclaratorSyntax? Unchanged(string name) =>
        !_written.Contains(name) && _locals.TryGetValue(name, out LocalVariable? local) && local?.Declarator is { Initializer: not null } declarator
            ? declarator
            : null;

    /// <summary>Whether the name is assigned, incremented or passed by <c>ref</c> or <c>out</c> anywhere in the body.</summary>
    /// <param name="name">The name.</param>
    /// <returns>True when it is.</returns>
    public bool IsWritten(string name) => _written.Contains(name);

    /// <summary>
    /// Whether the name is declared in the method at all (Spec 014 §5.2): a parameter, a local, a
    /// lambda or local function parameter, a <c>foreach</c>, <c>catch</c>, <c>using</c>,
    /// <c>out var</c> or pattern variable. A name lookup stops here, whether or not it folds.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <returns>True when it is.</returns>
    public bool Declares(string name) => _locals.ContainsKey(name);

    /// <summary>The type written on the name's one declaration (<c>var</c> as written).</summary>
    /// <param name="name">The name.</param>
    /// <returns>The type syntax, or null when it isn't declared once or has no written type.</returns>
    public TypeSyntax? DeclaredType(string name) => _locals.GetValueOrDefault(name)?.Type;

    /// <summary>The local function declared once in the body with this name, or null.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The local function.</returns>
    public LocalFunctionStatementSyntax? LocalFunction(string name) => _functions.GetValueOrDefault(name);

    /// <summary>Whether the body declares a local function with this name.</summary>
    /// <param name="name">The name.</param>
    /// <returns>True when it does.</returns>
    public bool HasLocalFunction(string name) => _functions.ContainsKey(name);

    private void Declare(SyntaxToken identifier, VariableDeclaratorSyntax? declarator, TypeSyntax? type)
    {
        string name = identifier.ValueText;
        _locals[name] = _locals.ContainsKey(name) ? null : new LocalVariable(declarator, type);
    }

    private void Written(ExpressionSyntax target)
    {
        switch (target)
        {
            case IdentifierNameSyntax name:
                _written.Add(name.Identifier.ValueText);
                break;
            case TupleExpressionSyntax tuple:
                foreach (ArgumentSyntax element in tuple.Arguments)
                    Written(element.Expression);
                break;
            case ParenthesizedExpressionSyntax parenthesized:
                Written(parenthesized.Expression);
                break;
        }
    }

    private sealed record LocalVariable(VariableDeclaratorSyntax? Declarator, TypeSyntax? Type);
}
