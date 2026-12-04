// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Xping.Analyzers.CSharp.Assertions;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Mocks;

/// <summary>
/// A test's constructions (Spec 016 §7): every object creation and AutoFixture factory call in its
/// body and in the initializers of the members it uses, and the <c>sut</c>-named declarations.
/// Read after the mocks, which win where both could apply.
/// </summary>
internal static class ConstructionExtractor
{
    // Delegate types a `new` may create (§7.1); a syntax-only reader can't tell another delegate
    // from a class, except by a lone lambda argument.
    private static readonly HashSet<string> DelegateTypes = new(StringComparer.Ordinal)
    {
        "Action", "Func", "Predicate", "EventHandler", "Comparison", "Converter",
    };

    /// <summary>Reads the constructions of one test.</summary>
    /// <param name="scope">The test's names, its mocks already read.</param>
    /// <returns>The constructions, in span order.</returns>
    public static IReadOnlyList<ConstructionFact> Read(MockScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        List<Draft> drafts = [];

        if (scope.Body is { } body)
            drafts.AddRange(body.DescendantNodes().Select(n => Of(scope, n)).OfType<Draft>());

        // §5.3, §7.4: a used member's initializer, when the member isn't assigned anywhere else.
        foreach (SyntaxNode member in scope.UsedMembers)
        {
            if (scope.HoldsMock(new HolderKey(null, member))
                || MockScope.MemberInitializer(member) is not { } initializer
                || scope.File.WritesOf(MockScope.MemberName(member)) > 0)
            {
                continue;
            }

            drafts.AddRange(initializer.DescendantNodesAndSelf().Select(n => Of(scope, n)).OfType<Draft>());
        }

        drafts.AddRange(Declared(scope, drafts));

        SyntaxTree tree = scope.Test.SyntaxTree;
        return [.. drafts
            .OrderBy(d => d.Span.Start)
            .ThenBy(d => d.Span.End)
            .Select(d => new ConstructionFact
            {
                Type = d.Type,
                Variable = d.Variable,
                Via = d.Via,
                Span = SyntaxText.SpanOf(tree, d.Span),
            })];
    }

    // §7.1, §7.2.
    private static Draft? Of(MockScope scope, SyntaxNode node)
    {
        switch (node)
        {
            case BaseObjectCreationExpressionSyntax creation:
                {
                    // A mock creation's form is never a construction, its library in play or not.
                    if (scope.File.CreationOf(creation, inPlayOnly: false) is not null)
                        return null;

                    TypeSyntax? type = creation switch
                    {
                        ObjectCreationExpressionSyntax o => o.Type,
                        ImplicitObjectCreationExpressionSyntax i => MockFile.TargetType(i),
                        _ => null,
                    };

                    if (type is null || IsDelegate(type, creation.ArgumentList))
                        return null;

                    (string Name, HolderKey? Key)? variable = scope.VariableOf(creation);
                    return new Draft(TypeText.Of(type), variable?.Name, variable?.Key, ConstructionVia.New, creation.Span);
                }

            case InvocationExpressionSyntax call when scope.File.FactoryOf(call) is { } factory:
                {
                    scope.UsedRows.Add(factory.Row.Id);
                    (string Name, HolderKey? Key)? variable = scope.VariableOf(factory.Last);
                    return new Draft(TypeText.Of(factory.Type), variable?.Name, variable?.Key, ConstructionVia.Factory, factory.Last.Span);
                }

            default:
                return null;
        }
    }

    // §7.3: a sut-named local, test parameter or used member with a declared type, unless a mock
    // or construction already holds it or its initializer traces to a mock.
    private static IEnumerable<Draft> Declared(MockScope scope, List<Draft> constructions)
    {
        HashSet<HolderKey> held = [.. constructions.Select(c => c.Key).OfType<HolderKey>()];
        List<(string Name, TypeSyntax? Type, ExpressionSyntax? Initializer, HolderKey Key, TextSpan Span)> candidates = [];

        foreach (VariableDeclaratorSyntax local in scope.Body?.DescendantNodes().OfType<VariableDeclaratorSyntax>() ?? [])
        {
            if (local.Parent is VariableDeclarationSyntax { Parent: LocalDeclarationStatementSyntax } declaration)
                candidates.Add((local.Identifier.ValueText, declaration.Type, local.Initializer?.Value, new HolderKey(local.Identifier.ValueText, null), local.Span));
        }

        foreach (ParameterSyntax parameter in scope.Test.ParameterList.Parameters)
        {
            // AutoFixture's auto-mocking fills an interface-typed parameter with a mock (§7.2).
            if (parameter.Type is { } type && !TypeText.IsInterfaceName(type))
                candidates.Add((parameter.Identifier.ValueText, type, null, new HolderKey(parameter.Identifier.ValueText, null), MockScope.ParameterSpan(parameter)));
        }

        foreach (SyntaxNode member in scope.UsedMembers)
        {
            candidates.Add((
                MockScope.MemberName(member),
                MockScope.MemberType(member),
                MockScope.MemberInitializer(member),
                new HolderKey(null, member),
                MockScope.MemberSpan(member)));
        }

        foreach ((string name, TypeSyntax? type, ExpressionSyntax? initializer, HolderKey key, TextSpan span) in candidates)
        {
            if (!MockScope.IsSutName(name)
                || type is null
                || TypeText.IsVar(type)
                || TypeText.LastName(type)?.Identifier.ValueText is "Mock" or "Fake"
                || held.Contains(key)
                || scope.HoldsMock(key)
                || (initializer is not null && scope.Resolve(initializer) is not null))
            {
                continue;
            }

            yield return new Draft(TypeText.Of(type), name, key, ConstructionVia.Declared, span);
        }
    }

    private static bool IsDelegate(TypeSyntax type, ArgumentListSyntax? arguments) =>
        TypeText.LastName(type)?.Identifier.ValueText is { } name && DelegateTypes.Contains(name)
        || arguments is { Arguments: [{ } only] } && SyntaxText.Strip(only.Expression) is AnonymousFunctionExpressionSyntax;

    private sealed record Draft(string Type, string? Variable, HolderKey? Key, ConstructionVia Via, TextSpan Span);
}
