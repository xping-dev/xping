// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Xping.Analyzers.CSharp.Assertions;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Mocks;

/// <summary>
/// Reads a test's mocks and constructions from syntax (Spec 016 §3–§7, §10): the creations in its
/// body and in the declarations of its parameters and the members it uses, their partial marks and
/// setups, and every construction.
/// </summary>
/// <remarks>
/// TODO(spec): Spec 016 phase 2 — setups and partial marks in followed helpers (§3), value
/// origins (§8), the class-under-test guess and <c>actedOn</c> (§9).
/// </remarks>
internal sealed class MockExtractor
{
    private readonly MockFile _file;
    private readonly ILookup<string, MockRow> _setups;

    /// <summary>Prepares extraction for one tree of one file.</summary>
    /// <param name="file">The tree's declarations.</param>
    /// <param name="patterns">The mock table.</param>
    public MockExtractor(AssertionFile file, MockPatterns patterns)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(patterns);
        _file = new MockFile(file, patterns);
        _setups = patterns.Rows.Where(r => r.Kind == MockKind.Setup).ToLookup(r => r.Name!, StringComparer.Ordinal);
    }

    /// <summary>Reads one test.</summary>
    /// <param name="test">The test method.</param>
    /// <returns>Its mocks and constructions, in span order, and the rows matched.</returns>
    public ExtractedMocks Extract(MethodDeclarationSyntax test)
    {
        ArgumentNullException.ThrowIfNull(test);
        MockScope scope = new(_file, test);

        BodyCreations(scope);
        MemberMocks(scope);
        ParameterMocks(scope);
        PartialAssignments(scope);
        Setups(scope);
        IReadOnlyList<ConstructionFact> constructions = ConstructionExtractor.Read(scope);

        SyntaxTree tree = test.SyntaxTree;
        List<MockFact> mocks = [.. scope.Mocks
            .OrderBy(m => m.Span.Start)
            .ThenBy(m => m.Span.End)
            .Select(m => new MockFact
            {
                Variable = m.Variable,
                Library = m.Library,
                Type = m.Type,
                Partial = m.Partial,
                Setups = [.. m.Setups.Select(s => s.Setup).OrderBy(s => s.Span.Line).ThenBy(s => s.Span.Column)],
                Span = SyntaxText.SpanOf(tree, m.Span),
                Text = SyntaxText.FactText(tree, m.Span),
            })];

        return new ExtractedMocks(mocks, constructions, scope.UsedRows);
    }

    // §5.1: a creation in the body is a mock when it has a variable.
    private void BodyCreations(MockScope scope)
    {
        foreach (ExpressionSyntax expression in scope.Body?.DescendantNodes().OfType<ExpressionSyntax>() ?? [])
        {
            if (_file.CreationOf(expression) is not { } creation)
                continue;

            scope.UsedRows.Add(creation.Row.Id);
            if (scope.VariableOf(expression) is not { } variable)
                continue;

            scope.Add(new MockDraft
            {
                Variable = variable.Name,
                Key = variable.Key,
                Row = creation.Row,
                Library = creation.Row.Makes,
                Type = TypeText.Of(creation.Mocked),
                Partial = creation.Row.Partial || PartialFrom(scope, expression, creation.Row),
                Span = expression.Span,
                Creation = expression,
                Traceable = variable.Key is { } key && (scope.WrittenOnce(key) || (key.Member is { } member && MockTyped(MockScope.MemberType(member)) is not null)),
            });
        }
    }

    // §5.3: a used member is a mock by its declared type, or by a creation initializer it is never
    // assigned after.
    private void MemberMocks(MockScope scope)
    {
        foreach (SyntaxNode member in scope.UsedMembers)
        {
            HolderKey key = new(null, member);
            if (scope.HoldsMock(key))
                continue;

            ExpressionSyntax? initializer = MockScope.MemberInitializer(member);
            Creation? creation = initializer is null ? null : _file.CreationOf(SyntaxText.Strip(initializer));
            if (creation is not null)
                scope.UsedRows.Add(creation.Row.Id);

            if (MockTyped(MockScope.MemberType(member)) is { } typed)
            {
                scope.Add(new MockDraft
                {
                    Variable = MockScope.MemberName(member),
                    Key = key,
                    Row = typed.Row,
                    Library = typed.Row.Makes,
                    Type = TypeText.Of(typed.Mocked),
                    Partial = creation is not null && PartialFrom(scope, SyntaxText.Strip(initializer!), creation.Row),
                    Span = creation is not null ? SyntaxText.Strip(initializer!).Span : MockScope.MemberSpan(member),
                    Creation = creation is not null ? SyntaxText.Strip(initializer!) : null,
                    Traceable = true,
                });
            }
            else if (creation is not null && _file.WritesOf(MockScope.MemberName(member)) == 0)
            {
                ExpressionSyntax value = SyntaxText.Strip(initializer!);
                scope.Add(new MockDraft
                {
                    Variable = MockScope.MemberName(member),
                    Key = key,
                    Row = creation.Row,
                    Library = creation.Row.Makes,
                    Type = TypeText.Of(creation.Mocked),
                    Partial = creation.Row.Partial || PartialFrom(scope, value, creation.Row),
                    Span = value.Span,
                    Creation = value,
                    Traceable = true,
                });
            }
        }
    }

    // §5.3: a Mock<T> or Fake<T> test parameter (AutoFixture's [Frozen]).
    private void ParameterMocks(MockScope scope)
    {
        foreach (ParameterSyntax parameter in scope.Test.ParameterList.Parameters)
        {
            HolderKey key = new(parameter.Identifier.ValueText, null);
            if (scope.HoldsMock(key) || MockTyped(parameter.Type) is not { } typed)
                continue;

            scope.Add(new MockDraft
            {
                Variable = parameter.Identifier.ValueText,
                Key = key,
                Row = typed.Row,
                Library = typed.Row.Makes,
                Type = TypeText.Of(typed.Mocked),
                Span = MockScope.ParameterSpan(parameter),
                Traceable = scope.WrittenOnce(key),
            });
        }
    }

    // §5.1: `m.CallBase = true;` on a Moq wrapper.
    private void PartialAssignments(MockScope scope)
    {
        IReadOnlyList<MockRow> rows = [.. _file.Patterns.Rows.Where(r => r.Kind == MockKind.Partial && r.Form == MockForm.Assignment && _file.InPlay(r.Library))];
        foreach (AssignmentExpressionSyntax assignment in scope.Body?.DescendantNodes().OfType<AssignmentExpressionSyntax>() ?? [])
        {
            if (assignment is not { RawKind: (int)SyntaxKind.SimpleAssignmentExpression, Left: MemberAccessExpressionSyntax access }
                || !SyntaxText.Strip(assignment.Right).IsKind(SyntaxKind.TrueLiteralExpression))
            {
                continue;
            }

            foreach (MockRow row in rows)
            {
                if (access.Name.Identifier.ValueText == row.Member
                    && scope.Resolve(access.Expression) is { Wrapper: true } wrapper
                    && wrapper.Mock.Library == row.Library)
                {
                    wrapper.Mock.Partial = true;
                    scope.UsedRows.Add(row.Id);
                    break;
                }
            }
        }
    }

    private void Setups(MockScope scope)
    {
        foreach (MockDraft mock in scope.Mocks.ToList())
            PredicateSetups(mock);

        foreach (InvocationExpressionSyntax call in scope.Body?.DescendantNodes().OfType<InvocationExpressionSyntax>() ?? [])
        {
            if (SyntaxText.InvokedName(call)?.Identifier.ValueText is not { } name)
                continue;

            foreach (MockRow row in _setups[name])
            {
                if (_file.InPlay(row.Library) && Setup(scope, call, row))
                    break;
            }
        }
    }

    // §6.1: each `==` part of Mock.Of's predicate whose left side is a member path of its parameter.
    private static void PredicateSetups(MockDraft mock)
    {
        if (mock.Row.Predicate is not { } index
            || mock.Creation is not InvocationExpressionSyntax creation
            || creation.ArgumentList.Arguments.ElementAtOrDefault(index)?.Expression is not { } argument
            || SyntaxText.Strip(argument) is not LambdaExpressionSyntax lambda
            || Parameter(lambda) is not { } parameter
            || Body(lambda) is not { } body)
        {
            return;
        }

        foreach (BinaryExpressionSyntax part in Parts(SyntaxText.Strip(body)))
        {
            if (!part.IsKind(SyntaxKind.EqualsExpression)
                || PathFrom(part.Left, e => e is IdentifierNameSyntax id && id.Identifier.ValueText == parameter ? mock : null) is not { } path)
            {
                continue;
            }

            mock.Setups.Add((new MockSetup
            {
                Member = path.Path,
                Returns = ExpectedValueReader.Of(part.Right),
                Span = SyntaxText.SpanOf(part.SyntaxTree, part.Span),
            }, true));
        }

        static IEnumerable<BinaryExpressionSyntax> Parts(ExpressionSyntax expression) =>
            expression is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalAndExpression } and
                ? Parts(SyntaxText.Strip(and.Left)).Concat(Parts(SyntaxText.Strip(and.Right)))
                : expression is BinaryExpressionSyntax binary ? [binary] : [];
    }

    // §6.1–§6.4: one setup row on one call. True when the row matched, whatever it gave.
    private bool Setup(MockScope scope, InvocationExpressionSyntax call, MockRow row)
    {
        MockDraft? receiver = null;
        (MockDraft Mock, string Path)? target = null;
        switch (row.Form)
        {
            case MockForm.WrapperCall or MockForm.HandleCall:
                {
                    bool wrapper = row.Form == MockForm.WrapperCall;
                    if (call.Expression is not MemberAccessExpressionSyntax access
                        || scope.Resolve(access.Expression) is not { } found
                        || found.Wrapper != wrapper
                        || found.Mock.Library != row.Library)
                    {
                        return false;
                    }

                    receiver = found.Mock;
                    break;
                }

            case MockForm.Static:
                if (call.Expression is not MemberAccessExpressionSyntax staticAccess || _file.TypeName(staticAccess.Expression) != row.StaticType)
                    return false;
                break;
            case MockForm.ReceiverCall:
                if (call.Expression is not MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } receiverAccess)
                    return false;
                target = PathFrom(receiverAccess.Expression, e => HandleOf(scope, e, row.Library));
                if (target is null)
                    return false;
                break;
            default:
                return false;
        }

        if (row.TargetLambda is { } index)
        {
            if (call.ArgumentList.Arguments.ElementAtOrDefault(index)?.Expression is not { } argument
                || SyntaxText.Strip(argument) is not LambdaExpressionSyntax lambda
                || Body(lambda) is not { } body)
            {
                return false;
            }

            string? parameter = Parameter(lambda);
            target = parameter is not null
                ? receiver is null ? null : PathFrom(body, e => e is IdentifierNameSyntax id && id.Identifier.ValueText == parameter ? receiver : null)
                : PathFrom(body, e => HandleOf(scope, e, row.Library));
            if (target is null || (receiver is not null && target.Value.Mock != receiver))
                return false;
        }

        if (target is not { } found2)
            return false;

        // §6.1: NSubstitute's `h.Configure().M(…)` configures `M`.
        string path = found2.Path;
        if (found2.Mock.Library == "nsubstitute" && path.StartsWith("Configure.", StringComparison.Ordinal))
            path = path["Configure.".Length..];

        Returned returned = new(scope);
        returned.Apply(row, call);
        bool linked = false;
        bool callsBase = false;
        InvocationExpressionSyntax last = call;
        SyntaxNode current = call;
        while (current.Parent is MemberAccessExpressionSyntax access && access.Expression == current
            && access.Parent is InvocationExpressionSyntax next && next.Expression == access)
        {
            if (_file.Patterns.Link(row.Library, access.Name.Identifier.ValueText) is { } link)
            {
                scope.UsedRows.Add(link.Id);
                linked = true;
                callsBase |= link.CallsBase;
                returned.Apply(link, next);
                last = next;
            }

            current = next;
        }

        // §6.4: the member runs the real code; the mock is partial, and this is no setup.
        if (callsBase)
        {
            found2.Mock.Partial = true;
            scope.UsedRows.Add(row.Id);
            return true;
        }

        // FakeItEasy's A.CallTo(…) alone, or with MustHaveHappened(), configures nothing.
        if (row.NeedsLink && !linked)
            return true;

        scope.UsedRows.Add(row.Id);
        found2.Mock.Setups.Add((new MockSetup
        {
            Member = path,
            Returns = returned.Value,
            Span = SyntaxText.SpanOf(call.SyntaxTree, TextSpan.FromBounds(call.SpanStart, last.Span.End)),
        }, returned.Configures));
        return true;
    }

    private static MockDraft? HandleOf(MockScope scope, ExpressionSyntax expression, string library) =>
        scope.Resolve(expression) is { Wrapper: false } handle && handle.Mock.Library == library ? handle.Mock : null;

    /// <summary>
    /// §6.2's member path: the names after the shortest prefix of a member and call chain that is
    /// a mock's root, arguments and generic arguments dropped. Null when no prefix is one, or
    /// nothing follows it.
    /// </summary>
    private static (MockDraft Mock, string Path)? PathFrom(ExpressionSyntax expression, Func<ExpressionSyntax, MockDraft?> root)
    {
        List<ExpressionSyntax> chain = [];
        ExpressionSyntax current = expression;
        while (true)
        {
            current = SyntaxText.Strip(current);
            chain.Add(current);
            if (current is InvocationExpressionSyntax call)
                current = call.Expression;
            else if (current is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access)
                current = access.Expression;
            else
                break;
        }

        chain.Reverse();
        for (int k = 0; k < chain.Count - 1; k++)
        {
            if (root(chain[k]) is { } mock)
            {
                string[] names = [.. chain.Skip(k + 1).OfType<MemberAccessExpressionSyntax>().Select(a => a.Name.Identifier.ValueText)];
                return names.Length == 0 ? null : (mock, string.Join('.', names));
            }
        }

        return null;
    }

    private static string? Parameter(LambdaExpressionSyntax lambda) => lambda switch
    {
        SimpleLambdaExpressionSyntax simple => simple.Parameter.Identifier.ValueText,
        ParenthesizedLambdaExpressionSyntax { ParameterList.Parameters: [{ } only] } => only.Identifier.ValueText,
        _ => null,
    };

    private static ExpressionSyntax? Body(LambdaExpressionSyntax lambda) => lambda switch
    {
        { ExpressionBody: { } expression } => expression,
        { Block.Statements: [ReturnStatementSyntax { Expression: { } returned }] } => returned,
        { Block.Statements: [ExpressionStatementSyntax { Expression: { } statement }] } => statement,
        _ => null,
    };

    // §5.1: the initializer's `CallBase = true`, or an option row's call in a lambda argument.
    private bool PartialFrom(MockScope scope, ExpressionSyntax creation, MockRow row)
    {
        bool partial = false;
        if (row.PartialInitializer is { } member && creation is BaseObjectCreationExpressionSyntax { Initializer: { } initializer })
        {
            partial = initializer.Expressions.OfType<AssignmentExpressionSyntax>().Any(a =>
                a.Left is IdentifierNameSyntax { Identifier.ValueText: var name } && name == member
                && SyntaxText.Strip(a.Right).IsKind(SyntaxKind.TrueLiteralExpression));
        }

        ArgumentListSyntax? arguments = creation switch
        {
            BaseObjectCreationExpressionSyntax objectCreation => objectCreation.ArgumentList,
            InvocationExpressionSyntax invocation => invocation.ArgumentList,
            _ => null,
        };

        foreach (MockRow option in _file.Patterns.Rows.Where(r => r.Kind == MockKind.Partial && r.Form == MockForm.Option && r.Library == row.Library))
        {
            bool called = arguments?.Arguments
                .Select(a => SyntaxText.Strip(a.Expression))
                .OfType<AnonymousFunctionExpressionSyntax>()
                .SelectMany(l => l.DescendantNodes().OfType<InvocationExpressionSyntax>())
                .Any(c => SyntaxText.InvokedName(c)?.Identifier.ValueText == option.Member) == true;
            if (called)
            {
                scope.UsedRows.Add(option.Id);
                partial = true;
            }
        }

        return partial;
    }

    // §5.3: a type that is `Mock<T>` or `Fake<T>`, with its library in play.
    private Creation? MockTyped(TypeSyntax? type)
    {
        if (type is null || TypeText.Arguments(type) is not [{ } mocked, ..])
            return null;

        string? name = TypeText.LastName(type)?.Identifier.ValueText;
        MockRow? row = _file.Patterns.Rows.FirstOrDefault(r =>
            r.Kind == MockKind.Creation && r.Form == MockForm.New && r.Type == name && _file.InPlay(r.Library));
        return row is null ? null : new Creation(row, mocked);
    }

    // §4.2's returns of a setup and its links: the last index read, unless any says "many".
    private sealed class Returned(MockScope scope)
    {
        private bool _many;
        private ExpectedValue? _value;

        public bool Configures { get; private set; }

        public ExpectedValue? Value
        {
            get => _many ? null : _value;
            private set => _value = value;
        }

        public void Apply(MockRow row, InvocationExpressionSyntax call)
        {
            switch (row.Returns)
            {
                case ReturnsKind.Index when row.ReturnsIndex is { } index && call.ArgumentList.Arguments.Count > index:
                    {
                        Configures = true;
                        if (row.RestMany && call.ArgumentList.Arguments.Count > index + 1)
                        {
                            _many = true;
                            break;
                        }

                        ExpressionSyntax argument = SyntaxText.Strip(call.ArgumentList.Arguments[index].Expression);
                        Value = argument is AnonymousFunctionExpressionSyntax || IsMethodGroup(argument) ? null : ExpectedValueReader.Of(argument);
                        break;
                    }

                case ReturnsKind.Many:
                    Configures = true;
                    _many = true;
                    break;
                case ReturnsKind.Null:
                    Configures = true;
                    Value = ExpectedValueReader.OfSource("null");
                    break;
            }
        }

        // §6.3: `Returns(ComputeFee)` passes a method, not a value. A name that isn't a local or
        // parameter, and binds only to methods (or, bound to no member, to a local function) of this file, is one.
        private bool IsMethodGroup(ExpressionSyntax argument)
        {
            if (argument is not IdentifierNameSyntax { Identifier.ValueText: var name } identifier || scope.Locals.Declares(name))
                return false;

            IReadOnlyList<SyntaxNode> members = scope.File.Assertions.MembersInScope(identifier, name);
            return members.Count > 0 ? members.All(m => m is MethodDeclarationSyntax) : scope.File.Assertions.Declares(name);
        }
    }
}

/// <summary>A test's mocks and constructions (Spec 016 §5, §7).</summary>
/// <param name="Mocks">The mocks, in span order.</param>
/// <param name="Constructions">The constructions, in span order.</param>
/// <param name="UsedRows">The ids of the table rows matched (§12's coverage hook).</param>
internal sealed record ExtractedMocks(IReadOnlyList<MockFact> Mocks, IReadOnlyList<ConstructionFact> Constructions, IReadOnlySet<string> UsedRows);
