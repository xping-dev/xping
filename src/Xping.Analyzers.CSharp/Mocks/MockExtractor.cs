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
/// Reads a test's mocks, constructions, value origins and class-under-test guess from syntax
/// (Spec 016 §3–§10): the creations in its body and in the declarations of its parameters and the
/// members it uses, their partial marks and setups (in the test and the same-file helpers it
/// follows), every construction, each assertion's value origin, and the guess.
/// </summary>
internal sealed class MockExtractor
{
    private static readonly string[] AnyMatchers = ["It.IsAny", "Arg.Any"];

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
    /// <param name="assertions">Spec 013's extraction of the same test: its assertions, their sources and the helpers it followed.</param>
    /// <returns>Its mocks and constructions in span order, each assertion's value origin, the guess, and the rows matched.</returns>
    public ExtractedMocks Extract(MethodDeclarationSyntax test, ExtractedAssertions assertions)
    {
        ArgumentNullException.ThrowIfNull(test);
        ArgumentNullException.ThrowIfNull(assertions);
        MockScope scope = new(_file, test);

        BodyCreations(scope);
        MemberMocks(scope);
        ParameterMocks(scope);

        // §3: a followed helper's partial marks and setups are the test's, on the test's mocks.
        PartialAssignments(scope, scope.Body, null);
        foreach (FollowedHelper helper in assertions.FollowedHelpers)
            PartialAssignments(scope, helper.Scope.Body, helper);
        Setups(scope, assertions.FollowedHelpers);

        IReadOnlyList<ConstructionDraft> constructions = ConstructionExtractor.Read(scope);
        ValueOriginTracer tracer = new(scope, constructions);

        // §8: one origin per assertion with a value or count subject; §9.3 step 1's acting calls.
        List<ValueOrigin?> origins = [];
        List<(InvocationExpressionSyntax Call, TraceWhere Where)> acting = [];
        foreach (AssertionSource source in assertions.Sources)
        {
            if (source.Root is null)
            {
                origins.Add(null);
                continue;
            }

            switch (source.Aspect)
            {
                case SubjectAspect.Value or SubjectAspect.Count:
                    {
                        TraceResult traced = tracer.Trace(source);
                        origins.Add(traced.Origin);
                        if (traced.FirstCall is { } first)
                            acting.Add(first);
                        break;
                    }

                case SubjectAspect.Throws:
                    origins.Add(null);
                    if (MockScope.Unwrap(source.Root) is InvocationExpressionSyntax throwing)
                        acting.Add((throwing, ValueOriginTracer.RootWhere(source)));
                    break;
                default:
                    origins.Add(null);
                    break;
            }
        }

        if (acting.Count == 0 && FallbackActingCall(scope, assertions, tracer) is { } fallback)
            acting.Add((fallback, ValueOriginTracer.TestWhere(fallback)));

        // §9.3: every construction an acting call runs on is acted on; a partial mock is a candidate.
        List<MockDraft> actedPartials = [];
        foreach ((InvocationExpressionSyntax call, TraceWhere where) in acting)
        {
            switch (tracer.RunsOn(call, where))
            {
                case { Construction: { } construction }:
                    construction.ActedOn = true;
                    break;
                case { Mock: { Partial: true } mock } when !actedPartials.Contains(mock):
                    actedPartials.Add(mock);
                    break;
            }
        }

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

        return new ExtractedMocks(mocks, [.. constructions.Select(c => c.ToFact(tree))], scope.UsedRows)
        {
            Origins = origins,
            ClassUnderTest = ClassUnderTestGuesser.Guess(scope, constructions, actedPartials),
        };
    }

    // §9.3 step 2: the last top-level statement before the first assertion or helper call that is an
    // invocation, as an expression statement or a local's initializer, and is no setup, creation,
    // factory or helper call.
    private InvocationExpressionSyntax? FallbackActingCall(MockScope scope, ExtractedAssertions assertions, ValueOriginTracer tracer)
    {
        if (scope.Test.Body is not { } body)
            return null;

        IEnumerable<int> stops = assertions.Sources
            .Select(s => s.Helper?.CallSite ?? s.Node)
            .Concat(assertions.HelperCallSites)
            .Concat(assertions.FollowedHelpers.Select(h => h.CallSite))
            .Where(n => body.Span.Contains(n.Span))
            .Select(n => n.SpanStart);
        int stop = stops.DefaultIfEmpty(int.MaxValue).Min();
        HashSet<SyntaxNode> helperCalls = [.. assertions.HelperCallSites, .. assertions.FollowedHelpers.Select(h => h.CallSite)];

        foreach (StatementSyntax statement in body.Statements.Reverse())
        {
            if (statement.Span.End > stop)
                continue;

            ExpressionSyntax? value = statement switch
            {
                ExpressionStatementSyntax expression => expression.Expression,
                LocalDeclarationStatementSyntax { Declaration.Variables: [{ Initializer.Value: { } initializer }] } => initializer,
                _ => null,
            };

            if (value is null || MockScope.Unwrap(value) is not InvocationExpressionSyntax call)
                continue;

            if (scope.SetupSpans.Contains(call.Span)
                || helperCalls.Contains(call)
                || _file.CreationOf(call) is not null
                || tracer.ConstructionAt(call) is not null)
            {
                continue;
            }

            return call;
        }

        return null;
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

    // §5.1: `m.CallBase = true;` on a Moq wrapper, in the test or a followed helper.
    private void PartialAssignments(MockScope scope, SyntaxNode? body, FollowedHelper? helper)
    {
        IReadOnlyList<MockRow> rows = [.. _file.Patterns.Rows.Where(r => r.Kind == MockKind.Partial && r.Form == MockForm.Assignment && _file.InPlay(r.Library))];
        foreach (AssignmentExpressionSyntax assignment in body?.DescendantNodes().OfType<AssignmentExpressionSyntax>() ?? [])
        {
            if (assignment is not { RawKind: (int)SyntaxKind.SimpleAssignmentExpression, Left: MemberAccessExpressionSyntax access }
                || !SyntaxText.Strip(assignment.Right).IsKind(SyntaxKind.TrueLiteralExpression))
            {
                continue;
            }

            foreach (MockRow row in rows)
            {
                if (access.Name.Identifier.ValueText == row.Member
                    && scope.Resolve(access.Expression, helper) is { Wrapper: true } wrapper
                    && wrapper.Mock.Library == row.Library)
                {
                    wrapper.Mock.Partial = true;
                    scope.UsedRows.Add(row.Id);
                    break;
                }
            }
        }
    }

    private void Setups(MockScope scope, IReadOnlyList<FollowedHelper> helpers)
    {
        foreach (MockDraft mock in scope.Mocks.ToList())
            PredicateSetups(scope, mock);

        SetupsIn(scope, scope.Body, null);
        foreach (FollowedHelper helper in helpers)
            SetupsIn(scope, helper.Scope.Body, helper);
    }

    private void SetupsIn(MockScope scope, SyntaxNode? body, FollowedHelper? helper)
    {
        foreach (InvocationExpressionSyntax call in body?.DescendantNodes().OfType<InvocationExpressionSyntax>() ?? [])
        {
            if (SyntaxText.InvokedName(call)?.Identifier.ValueText is not { } name)
                continue;

            foreach (MockRow row in _setups[name])
            {
                if (_file.InPlay(row.Library) && Setup(scope, call, row, helper))
                    break;
            }
        }
    }

    // §6.1: each `==` part of Mock.Of's predicate whose left side is a member path of its parameter.
    private static void PredicateSetups(MockScope scope, MockDraft mock)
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

        // A member's initializer runs before the test does.
        bool inTest = scope.Body is { } testBody && testBody.Span.Contains(creation.Span);
        foreach (BinaryExpressionSyntax part in Parts(SyntaxText.Strip(body)))
        {
            if (!part.IsKind(SyntaxKind.EqualsExpression)
                || PathFrom(part.Left, e => e is IdentifierNameSyntax id && id.Identifier.ValueText == parameter ? mock : null) is not { } path)
            {
                continue;
            }

            (int arguments, bool any) = ArgumentsOf(part.Left);
            mock.Setups.Add(new SetupDraft(
                new MockSetup
                {
                    Member = path.Path,
                    Returns = ExpectedValueReader.Of(part.Right),
                    Span = SyntaxText.SpanOf(part.SyntaxTree, part.Span),
                },
                ConfiguresReturn: true,
                inTest ? new SourceOrder(part.SpanStart, 0) : SourceOrder.First,
                arguments,
                any));
        }

        static IEnumerable<BinaryExpressionSyntax> Parts(ExpressionSyntax expression) =>
            expression is BinaryExpressionSyntax { RawKind: (int)SyntaxKind.LogicalAndExpression } and
                ? Parts(SyntaxText.Strip(and.Left)).Concat(Parts(SyntaxText.Strip(and.Right)))
                : expression is BinaryExpressionSyntax binary ? [binary] : [];
    }

    // §6.1–§6.4: one setup row on one call, in the test or a followed helper. True when the row
    // matched, whatever it gave.
    private bool Setup(MockScope scope, InvocationExpressionSyntax call, MockRow row, FollowedHelper? helper)
    {
        MockDraft? receiver = null;
        (MockDraft Mock, string Path)? target = null;
        ExpressionSyntax? configured = null;
        switch (row.Form)
        {
            case MockForm.WrapperCall or MockForm.HandleCall:
                {
                    bool wrapper = row.Form == MockForm.WrapperCall;
                    if (call.Expression is not MemberAccessExpressionSyntax access
                        || scope.Resolve(access.Expression, helper) is not { } found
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
                configured = SyntaxText.Strip(receiverAccess.Expression);
                target = PathFrom(receiverAccess.Expression, e => HandleOf(scope, e, row.Library, helper));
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
            configured = SyntaxText.Strip(body);
            target = parameter is not null
                ? receiver is null ? null : PathFrom(body, e => e is IdentifierNameSyntax id && id.Identifier.ValueText == parameter ? receiver : null)
                : PathFrom(body, e => HandleOf(scope, e, row.Library, helper));
            if (target is null || (receiver is not null && target.Value.Mock != receiver))
                return false;
        }

        if (target is not { } found2)
            return false;

        // §6.1: NSubstitute's `h.Configure().M(…)` configures `M`.
        string path = found2.Path;
        if (found2.Mock.Library == "nsubstitute" && path.StartsWith("Configure.", StringComparison.Ordinal))
            path = path["Configure.".Length..];

        Returned returned = new(scope, helper);
        returned.Apply(row, call);
        bool linked = false;
        bool callsBase = false;
        bool anyArguments = row.Member!.EndsWith("ForAnyArgs", StringComparison.Ordinal);
        InvocationExpressionSyntax last = call;
        SyntaxNode current = call;
        while (current.Parent is MemberAccessExpressionSyntax access && access.Expression == current
            && access.Parent is InvocationExpressionSyntax next && next.Expression == access)
        {
            string linkName = access.Name.Identifier.ValueText;
            if (_file.Patterns.Link(row.Library, linkName) is { } link)
            {
                scope.UsedRows.Add(link.Id);
                linked = true;
                callsBase |= link.CallsBase;
                returned.Apply(link, next);
                last = next;
            }
            else if (linkName == "WithAnyArguments")
            {
                anyArguments = true;
            }

            current = next;
        }

        TextSpan span = TextSpan.FromBounds(call.SpanStart, last.Span.End);
        if (helper is null)
            scope.SetupSpans.Add(span);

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

        (int arguments, bool any) = configured is null ? (0, true) : ArgumentsOf(configured);
        scope.UsedRows.Add(row.Id);
        found2.Mock.Setups.Add(new SetupDraft(
            new MockSetup
            {
                Member = path,
                Returns = returned.Value,
                Span = SyntaxText.SpanOf(call.SyntaxTree, span),
            },
            returned.Configures,
            helper is null ? new SourceOrder(call.SpanStart, 0) : new SourceOrder(helper.CallSite.SpanStart, call.SpanStart),
            arguments,
            any || anyArguments));
        return true;
    }

    // §8.2: how many arguments the configured member takes, and whether each is an "any" matcher
    // (`It.IsAny<T>()`, `Arg.Any<T>()`, `A<T>.Ignored`, `A<T>._`). A property takes none.
    private static (int Arguments, bool Any) ArgumentsOf(ExpressionSyntax configured)
    {
        if (SyntaxText.Strip(configured) is not InvocationExpressionSyntax invocation)
            return (0, true);

        SeparatedSyntaxList<ArgumentSyntax> arguments = invocation.ArgumentList.Arguments;
        return (arguments.Count, arguments.All(a => IsAnyMatcher(a.Expression)));
    }

    private static bool IsAnyMatcher(ExpressionSyntax argument) => SyntaxText.Strip(argument) switch
    {
        InvocationExpressionSyntax { ArgumentList.Arguments.Count: 0, Expression: MemberAccessExpressionSyntax { Name: GenericNameSyntax name } access } =>
            SyntaxText.TypeNameOf(access.Expression) is { } type && AnyMatchers.Contains(type + "." + name.Identifier.ValueText, StringComparer.Ordinal),
        MemberAccessExpressionSyntax { Expression: GenericNameSyntax { Identifier.ValueText: "A" }, Name.Identifier.ValueText: "Ignored" or "_" } => true,
        _ => false,
    };

    private static MockDraft? HandleOf(MockScope scope, ExpressionSyntax expression, string library, FollowedHelper? helper) =>
        scope.Resolve(expression, helper) is { Wrapper: false } handle && handle.Mock.Library == library ? handle.Mock : null;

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

    // §4.2's returns of a setup and its links: the last index read, unless any says "many". In a
    // followed helper, the value is written in the test's terms (Spec 013 §12.2).
    private sealed class Returned(MockScope scope, FollowedHelper? helper)
    {
        private readonly AssertionScopes? _substitution = helper is null ? null : new AssertionScopes(helper.Scope, scope.Locals, helper.Arguments);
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
                        Value = argument is AnonymousFunctionExpressionSyntax || IsMethodGroup(argument) ? null : Read(argument);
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

        private ExpectedValue? Read(ExpressionSyntax argument)
        {
            if (_substitution is null)
                return ExpectedValueReader.Of(argument);

            ExpressionSyntax substituted = _substitution.Substitute(argument);
            return AssertionScopes.IsUnmapped(substituted) ? null : ExpectedValueReader.Of(substituted);
        }

        // §6.3: `Returns(ComputeFee)` passes a method, not a value. A name that isn't a local or
        // parameter, and binds only to methods (or, bound to no member, to a local function) of this file, is one.
        private bool IsMethodGroup(ExpressionSyntax argument)
        {
            LocalScope locals = helper?.Scope ?? scope.Locals;
            if (argument is not IdentifierNameSyntax { Identifier.ValueText: var name } identifier || locals.Declares(name))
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
internal sealed record ExtractedMocks(IReadOnlyList<MockFact> Mocks, IReadOnlyList<ConstructionFact> Constructions, IReadOnlySet<string> UsedRows)
{
    /// <summary>Each assertion's value origin (§8), in the order of Spec 013's assertions; null where none is written.</summary>
    public IReadOnlyList<ValueOrigin?> Origins { get; init; } = [];

    /// <summary>The class-under-test guess (§9); null for none.</summary>
    public ClassUnderTest? ClassUnderTest { get; init; }
}
