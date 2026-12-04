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
/// Spec 016 §8.2's trace: one state per expression, the first row that applies deciding, from an
/// assertion's traced expression back through the test's names to a literal, a mock's configured
/// return, a real call or construction, or <c>unknown</c>. Also follows an acting call's receiver
/// leftwards to the construction or mock it runs on (§9.3). Syntax only, the test's own tree.
/// </summary>
internal sealed class ValueOriginTracer
{
    // Spec 014 §5.2's limit: a name may lead through at most this many names.
    private const int MaxNames = 8;

    private readonly MockScope _scope;
    private readonly Dictionary<HolderKey, List<ConstructionDraft>> _held = [];
    private readonly Dictionary<TextSpan, ConstructionDraft> _bySpan = [];
    private Run _run = new();

    /// <summary>Prepares the trace for one test.</summary>
    /// <param name="scope">The test's names, its mocks and setups read.</param>
    /// <param name="constructions">The test's constructions.</param>
    public ValueOriginTracer(MockScope scope, IReadOnlyList<ConstructionDraft> constructions)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(constructions);
        _scope = scope;
        foreach (ConstructionDraft construction in constructions)
        {
            if (construction.Key is { } key)
            {
                if (!_held.TryGetValue(key, out List<ConstructionDraft>? list))
                    _held[key] = list = [];
                list.Add(construction);
            }

            if (construction.Via != ConstructionVia.Declared)
                _bySpan.TryAdd(construction.Span, construction);
        }
    }

    private enum StateKind
    {
        Literal,
        Static,
        Wrapper,
        Handle,

        // A member chain from a handle that no setup's member path matches yet.
        Path,
        MockReturn,
        Real,
        Unknown,
    }

    /// <summary>Where an assertion's traced expression is read from (its names, its place in the test's order).</summary>
    /// <param name="source">The assertion.</param>
    /// <returns>The place.</returns>
    public static TraceWhere RootWhere(AssertionSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.Helper is { } helper
            ? new TraceWhere(helper, source.Scopes, source.Node, new SourceOrder(helper.CallSite.SpanStart, source.Node.SpanStart))
            : new TraceWhere(null, source.Scopes, source.Node, new SourceOrder(source.Node.SpanStart, 0));
    }

    /// <summary>Where syntax of the test's own body is read from.</summary>
    /// <param name="node">The syntax, in the test.</param>
    /// <returns>The place.</returns>
    public static TraceWhere TestWhere(SyntaxNode node) => new(null, null, node, null);

    /// <summary>
    /// The construction (§7.1, §7.2) a creation or factory call of the test's body is, or null. A
    /// substituted argument's copy (Spec 013 §12.2) is matched by its span in the caller.
    /// </summary>
    /// <param name="node">The creation or call.</param>
    /// <returns>The construction.</returns>
    public ConstructionDraft? ConstructionAt(SyntaxNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        TextSpan? span = Attached(node) ? node.Span : AssertionScopes.OriginalSpan(node);
        return span is { } at && _bySpan.TryGetValue(at, out ConstructionDraft? construction) ? construction : null;
    }

    /// <summary>Traces one assertion's subject (§8.1–§8.3).</summary>
    /// <param name="source">An assertion with a <c>value</c> or <c>count</c> subject.</param>
    /// <returns>Its value origin, and the first invocation the trace reached (§9.3 step 1).</returns>
    public TraceResult Trace(AssertionSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        _run = new Run();
        State state = Trace(source.Root!, RootWhere(source));
        ValueOrigin origin = state.Kind switch
        {
            StateKind.Literal => new ValueOrigin { Kind = ValueOriginKind.Literal },
            StateKind.MockReturn => new ValueOrigin { Kind = ValueOriginKind.MockReturn, Mock = state.Mock!.Variable },
            StateKind.Real => new ValueOrigin { Kind = ValueOriginKind.RealCall },
            _ => new ValueOrigin { Kind = ValueOriginKind.Unknown },
        };

        return new TraceResult(origin, _run.First);
    }

    /// <summary>
    /// What an acting call runs on (§9.3): its receiver followed leftwards, through task wrappers and
    /// names, to the first construction (a creation, a factory call, or a name that holds one), mock
    /// holder, other invocation, or name that leads nowhere further.
    /// </summary>
    /// <param name="call">The acting call.</param>
    /// <param name="where">Where it is read from.</param>
    /// <returns>The construction or mock it runs on; null for none.</returns>
    public ActingTarget? RunsOn(InvocationExpressionSyntax call, TraceWhere where)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(where);

        // `importer.ImportAsync(…).WaitAsync(…)` acts through ImportAsync.
        while (call.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "WaitAsync" or "ConfigureAwait" } wrapper
            && MockScope.Unwrap(wrapper.Expression) is InvocationExpressionSyntax inner)
        {
            call = inner;
        }

        ExpressionSyntax? receiver = call.Expression switch
        {
            MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access => access.Expression,
            MemberBindingExpressionSyntax => call.Ancestors().OfType<ConditionalAccessExpressionSyntax>().FirstOrDefault()?.Expression,
            _ => null,
        };

        _run = new Run();
        while (receiver is not null)
        {
            Found found;
            ExpressionSyntax value = MockScope.Unwrap(receiver);
            switch (value)
            {
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "WaitAsync" or "ConfigureAwait" } wrapped }:
                    receiver = wrapped.Expression;
                    continue;
                case BaseObjectCreationExpressionSyntax or InvocationExpressionSyntax:
                    return ConstructionAt(value) is { } construction ? new ActingTarget(construction, null) : null;
                case IdentifierNameSyntax name:
                    found = Lookup(name, where);
                    break;
                case MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax or BaseExpressionSyntax } own:
                    found = ++_run.Names > MaxNames ? Found.Unknown : Member(own.Name.Identifier.ValueText, Anchor(own, where));
                    break;
                case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access:
                    {
                        // `calc.Object.Calculate(…)` runs on the mock's handle.
                        Run outer = _run;
                        _run = new Run();
                        State state = Trace(value, where);
                        _run = outer;
                        if (state.Kind is StateKind.Wrapper or StateKind.Handle)
                            return new ActingTarget(null, state.Mock);

                        receiver = access.Expression;
                        continue;
                    }

                case ElementAccessExpressionSyntax element:
                    receiver = element.Expression;
                    continue;
                default:
                    return null;
            }

            switch (found.Kind)
            {
                case FoundKind.Mock:
                    return new ActingTarget(null, found.Mock!.Mock);
                case FoundKind.Construction:
                    return new ActingTarget(found.Construction, null);
                case FoundKind.Value:
                    receiver = found.Expression;
                    where = found.Where!;
                    continue;
                default:
                    return null;
            }
        }

        return null;
    }

    private State Trace(ExpressionSyntax expression, TraceWhere where)
    {
        if (AssertionScopes.IsUnmapped(expression))
            return State.Unknown;

        // §8.2's first row is Spec 013's constant, so `literal` and the trivial level agree.
        if (ConstantValues.IsConstant(expression, ScopeOf(where)))
            return State.Literal;

        ExpressionSyntax value = MockScope.Unwrap(expression);
        switch (value)
        {
            case IdentifierNameSyntax name:
                return FromName(Lookup(name, where));
            case SimpleNameSyntax or QualifiedNameSyntax or AliasQualifiedNameSyntax or PredefinedTypeSyntax:
                return State.Static;
            case MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax or BaseExpressionSyntax } own:
                return FromName(++_run.Names > MaxNames ? Found.Unknown : Member(own.Name.Identifier.ValueText, Anchor(own, where)));
            case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access:
                return Access(Trace(access.Expression, where), access.Name.Identifier.ValueText, access, where);
            case InvocationExpressionSyntax call:
                {
                    // §9.3: the first invocation reached is the innermost, the call that runs
                    // first; its receiver is traced before it. A factory call (§7) is a construction,
                    // not an acting call on its receiver: `fixture.Create<T>().M()` acts through `M`.
                    State state = Invoke(call, where);
                    if (ConstructionAt(call) is null)
                        _run.First ??= (call, where);
                    return state;
                }

            case ElementAccessExpressionSyntax element:
                return Index(Trace(element.Expression, where));
            case ConditionalAccessExpressionSyntax conditional:
                return Bound(conditional.WhenNotNull, Trace(conditional.Expression, where), where);

            case BaseObjectCreationExpressionSyntax creation:
                return _scope.File.CreationOf(creation, inPlayOnly: false) is null ? State.Real : State.Unknown;
            default:
                return State.Unknown;
        }
    }

    private State Invoke(InvocationExpressionSyntax call, TraceWhere where)
    {
        // A mock created inline has no name to set it up through.
        if (_scope.File.CreationOf(call) is not null)
            return State.Unknown;

        // `Mock.Get(h)` of a Moq handle is its wrapper.
        if (call is { ArgumentList.Arguments: [{ } argument], Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Get" } get }
            && _scope.File.InPlay("moq")
            && _scope.File.TypeName(get.Expression) == "Mock"
            && Trace(argument.Expression, where) is { Kind: StateKind.Handle, Mock.Library: "moq" } handle)
        {
            return new State(StateKind.Wrapper, handle.Mock);
        }

        // `M(…)`, `this.M(…)`: a method of the test class, a local function or a static import.
        return call.Expression is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression, Expression: not (ThisExpressionSyntax or BaseExpressionSyntax) } access
            ? Call(Trace(access.Expression, where), access.Name.Identifier.ValueText, call, where)
            : State.Unknown;
    }

    // `r.P`.
    private State Access(State receiver, string name, SyntaxNode node, TraceWhere where)
    {
        if (name is "Object" or "FakedObject")
            return receiver.Kind == StateKind.Wrapper ? new State(StateKind.Handle, receiver.Mock) : State.Unknown;

        return receiver.Kind switch
        {
            StateKind.Handle or StateKind.Path => FromHandle(receiver, name, node, 0, where),
            StateKind.MockReturn => receiver,
            StateKind.Real => State.Real,
            StateKind.Static => State.Static,
            _ => State.Unknown,
        };
    }

    // `r.M(…)`.
    private State Call(State receiver, string name, InvocationExpressionSyntax call, TraceWhere where) => receiver.Kind switch
    {
        StateKind.Handle or StateKind.Path => FromHandle(receiver, name, call, call.ArgumentList.Arguments.Count, where),

        // A method on the configured return may be real code.
        StateKind.MockReturn => State.Unknown,
        StateKind.Real or StateKind.Literal or StateKind.Static => State.Real,
        _ => State.Unknown,
    };

    // `r[i]`.
    private static State Index(State receiver) => receiver.Kind switch
    {
        StateKind.Real => State.Real,
        StateKind.Static => State.Static,
        _ => State.Unknown,
    };

    // `?.` reads as `.`: the bound part, with the receiver's state for its leftmost binding.
    private State Bound(ExpressionSyntax part, State receiver, TraceWhere where)
    {
        switch (part)
        {
            case MemberBindingExpressionSyntax binding:
                return Access(receiver, binding.Name.Identifier.ValueText, binding, where);
            case InvocationExpressionSyntax { Expression: MemberBindingExpressionSyntax binding } call:
                _run.First ??= (call, where);
                return Call(receiver, binding.Name.Identifier.ValueText, call, where);
            case ElementBindingExpressionSyntax:
                return Index(receiver);
            case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access:
                return Access(Bound(access.Expression, receiver, where), access.Name.Identifier.ValueText, access, where);
            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access } call:
                {
                    State inner = Bound(access.Expression, receiver, where);
                    _run.First ??= (call, where);
                    return Call(inner, access.Name.Identifier.ValueText, call, where);
                }

            case ElementAccessExpressionSyntax element:
                return Index(Bound(element.Expression, receiver, where));
            case ConditionalAccessExpressionSyntax conditional:
                return Bound(conditional.WhenNotNull, Bound(conditional.Expression, receiver, where), where);
            default:
                return State.Unknown;
        }
    }

    // A member chain from a handle: a configured return once its path is a setup's member path.
    private State FromHandle(State receiver, string name, SyntaxNode node, int arguments, TraceWhere where)
    {
        MockDraft mock = receiver.Mock!;
        string path = receiver.Kind == StateKind.Path ? receiver.Path + "." + name : name;
        return Configured(mock, path, node, arguments, where) ? new State(StateKind.MockReturn, mock) : new State(StateKind.Path, mock, path);
    }

    // §8.2: only a setup that configures a return counts. On a full mock, anywhere; on a partial one
    // (or a member or parameter whose creation isn't seen), only a setup that starts before the
    // access and whose arguments are all "any" matchers, as many as the call's.
    private bool Configured(MockDraft mock, string path, SyntaxNode node, int arguments, TraceWhere where)
    {
        SourceOrder at = OrderOf(node, where);
        foreach (SetupDraft setup in mock.Setups)
        {
            if (!setup.ConfiguresReturn || !string.Equals(setup.Setup.Member, path, StringComparison.Ordinal))
                continue;
            if (!mock.PartialForSetups)
                return true;
            if (setup.Order < at && setup.AnyArguments && setup.Arguments == arguments)
                return true;
        }

        return false;
    }

    // Syntax in a followed helper is at the helper's call site in the test. A substituted or
    // normalized root isn't in the tree: it is where its assertion is.
    private SourceOrder OrderOf(SyntaxNode node, TraceWhere where)
    {
        if (!Attached(node))
            return where.Order ?? new SourceOrder(where.Anchor.SpanStart, 0);
        if (where.Helper is { } helper && node.Ancestors().Contains(helper.Method))
            return new SourceOrder(helper.CallSite.SpanStart, node.SpanStart);
        return new SourceOrder(node.SpanStart, 0);
    }

    private State FromName(Found found)
    {
        switch (found.Kind)
        {
            case FoundKind.Static:
                return State.Static;
            case FoundKind.Mock:
                return new State(found.Mock!.Wrapper ? StateKind.Wrapper : StateKind.Handle, found.Mock.Mock);
            case FoundKind.Construction:
                return State.Real;
            case FoundKind.Value:
                return Trace(found.Expression!, found.Where!);
            case FoundKind.Spread:
                {
                    // A foreach, pattern or deconstructed variable: Spec 013 doesn't call it constant.
                    State state = Trace(found.Expression!, found.Where!);
                    return state.Kind == StateKind.Literal ? State.Unknown : state;
                }

            default:
                return State.Unknown;
        }
    }

    // §8.2's name rows, by Spec 014 §5.2's lookup: the helper's own names, then the test's locals,
    // then the members of its class.
    private Found Lookup(IdentifierNameSyntax name, TraceWhere where)
    {
        if (++_run.Names > MaxNames)
            return Found.Unknown;

        // A substituted argument's names are the caller's (Spec 013 §12.2).
        if (where is { Helper: { } caller, Scopes: { } scopes } && !ReferenceEquals(scopes.ScopeOf(name), caller.Scope))
            where = new TraceWhere(null, null, caller.CallSite, where.Order);

        string identifier = name.Identifier.ValueText;
        SyntaxNode anchor = Anchor(name, where);
        if (where.Helper is { } helper)
        {
            if (!helper.Scope.Declares(identifier))
                return Member(identifier, anchor);

            if (MockScope.IsParameter(helper.Method, identifier))
            {
                if (helper.Scope.IsWritten(identifier) || helper.Arguments.GetValueOrDefault(identifier) is not { } argument)
                    return Found.Unknown;
                return Found.Value(argument, MockScope.InHelper(helper, argument) ? new TraceWhere(helper, null, argument, null) : TestWhere(argument));
            }

            return Local(identifier, helper.Scope, helper.Method, new TraceWhere(helper, null, anchor, null));
        }

        if (_scope.Locals.Declares(identifier))
        {
            HolderKey key = new(identifier, null);
            if (_scope.HeldMock(key) is { } mock)
                return Found.OfMock(mock);
            if (HeldConstruction(key) is { } construction)
                return Found.OfConstruction(construction);
            return Local(identifier, _scope.Locals, _scope.Test, TestWhere(anchor));
        }

        return Member(identifier, anchor);
    }

    private static Found Local(string name, LocalScope locals, BaseMethodDeclarationSyntax method, TraceWhere where)
    {
        if (locals.Unchanged(name) is { Initializer.Value: { } initializer })
            return Found.Value(initializer, where with { Anchor = initializer });

        return SingleDeclaration(method, locals.Body, name) switch
        {
            ForEachStatementSyntax loop => Found.OfSpread(loop.Expression, where with { Anchor = loop.Expression }),
            SingleVariableDesignationSyntax designation => Designated(designation, where),
            _ => Found.Unknown,
        };
    }

    // A pattern variable is the tested expression; a deconstructed local is its part of the value.
    private static Found Designated(SingleVariableDesignationSyntax designation, TraceWhere where)
    {
        switch (designation.Parent)
        {
            case DeclarationPatternSyntax { Parent: IsPatternExpressionSyntax declared }:
                return Found.OfSpread(declared.Expression, where with { Anchor = declared.Expression });
            case VarPatternSyntax { Parent: IsPatternExpressionSyntax var }:
                return Found.OfSpread(var.Expression, where with { Anchor = var.Expression });
            case RecursivePatternSyntax { Parent: IsPatternExpressionSyntax recursive } pattern when pattern.Designation == designation:
                return Found.OfSpread(recursive.Expression, where with { Anchor = recursive.Expression });
            case ParenthesizedVariableDesignationSyntax { Parent: DeclarationExpressionSyntax declaration } parts
                when declaration.Parent is AssignmentExpressionSyntax assignment && assignment.Left == declaration:
                return Part(assignment.Right, parts.Variables.IndexOf(designation), parts.Variables.Count, where);
            case DeclarationExpressionSyntax { Parent: ArgumentSyntax { Parent: TupleExpressionSyntax { Parent: AssignmentExpressionSyntax assignment } tuple } argument }
                when assignment.Left == tuple:
                return Part(assignment.Right, tuple.Arguments.IndexOf(argument), tuple.Arguments.Count, where);
            default:
                return Found.Unknown;
        }

        static Found Part(ExpressionSyntax value, int index, int count, TraceWhere where)
        {
            ExpressionSyntax part = MockScope.Unwrap(value) is TupleExpressionSyntax tuple && tuple.Arguments.Count == count
                ? tuple.Arguments[index].Expression
                : value;
            return Found.OfSpread(part, where with { Anchor = part });
        }
    }

    // The one declaration of a name in a method, or null when there are none or several.
    private static SyntaxNode? SingleDeclaration(BaseMethodDeclarationSyntax method, SyntaxNode? body, string name)
    {
        List<SyntaxNode> found = [.. method.ParameterList.Parameters.Where(p => p.Identifier.ValueText == name)];
        foreach (SyntaxNode node in body?.DescendantNodes() ?? [])
        {
            SyntaxToken identifier = node switch
            {
                VariableDeclaratorSyntax v => v.Identifier,
                SingleVariableDesignationSyntax d => d.Identifier,
                ForEachStatementSyntax f => f.Identifier,
                CatchDeclarationSyntax c => c.Identifier,
                ParameterSyntax p => p.Identifier,
                FromClauseSyntax q => q.Identifier,
                LetClauseSyntax q => q.Identifier,
                JoinClauseSyntax q => q.Identifier,
                JoinIntoClauseSyntax q => q.Identifier,
                QueryContinuationSyntax q => q.Identifier,
                _ => default,
            };

            if (identifier.IsKind(SyntaxKind.IdentifierToken) && identifier.ValueText == name)
                found.Add(node);
        }

        return found is [{ } only] ? only : null;
    }

    // A member of the test's class: a type or nothing found is static; a holder of a mock or a
    // construction is that; any other member is unknown.
    private Found Member(string name, SyntaxNode anchor)
    {
        IReadOnlyList<SyntaxNode> members = _scope.File.Assertions.MembersInScope(anchor, name);
        if (members.All(m => m is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax))
            return Found.Static;

        if (_scope.MemberAt(anchor, name) is { } member)
        {
            HolderKey key = new(null, member);
            if (_scope.HeldMock(key) is { } mock)
                return Found.OfMock(mock);
            if (HeldConstruction(key) is { } construction)
                return Found.OfConstruction(construction);
        }

        return Found.Unknown;
    }

    // §8.2: a holder of one construction written only once, or a `declared` holder however it is assigned.
    private ConstructionDraft? HeldConstruction(HolderKey key)
    {
        if (!_held.TryGetValue(key, out List<ConstructionDraft>? constructions))
            return null;
        if (constructions.Find(c => c.Via == ConstructionVia.Declared) is { } declared)
            return declared;
        return constructions is [{ } only] && WrittenOnce(key) ? only : null;
    }

    private bool WrittenOnce(HolderKey key)
    {
        if (key.Member is not { } member)
            return _scope.WrittenOnce(key);

        int writes = _scope.File.WritesOf(MockScope.MemberName(member));
        return MockScope.MemberInitializer(member) is null ? writes == 1 : writes == 0;
    }

    private SyntaxNode Anchor(SyntaxNode node, TraceWhere where) => Attached(node) ? node : where.Anchor;

    private bool Attached(SyntaxNode node) => node.SyntaxTree == _scope.Test.SyntaxTree;

    private ScopeOf ScopeOf(TraceWhere where)
    {
        if (where.Scopes is { } scopes)
            return scopes.ScopeOf;
        LocalScope locals = where.Helper?.Scope ?? _scope.Locals;
        return _ => locals;
    }

    private readonly record struct State(StateKind Kind, MockDraft? Mock = null, string? Path = null)
    {
        public static State Literal { get; } = new(StateKind.Literal);

        public static State Static { get; } = new(StateKind.Static);

        public static State Real { get; } = new(StateKind.Real);

        public static State Unknown { get; } = new(StateKind.Unknown);
    }

    private enum FoundKind
    {
        Static,
        Unknown,
        Mock,
        Construction,

        // A value to trace on: a local's initializer, a helper parameter's argument.
        Value,

        // A foreach, pattern or deconstructed variable: as its value, but never a literal.
        Spread,
    }

    // What a name lookup found.
    private sealed record Found(FoundKind Kind)
    {
        public static Found Static { get; } = new(FoundKind.Static);

        public static Found Unknown { get; } = new(FoundKind.Unknown);

        public MockRef? Mock { get; init; }

        public ConstructionDraft? Construction { get; init; }

        public ExpressionSyntax? Expression { get; init; }

        public TraceWhere? Where { get; init; }

        public static Found OfMock(MockRef mock) => new(FoundKind.Mock) { Mock = mock };

        public static Found OfConstruction(ConstructionDraft construction) => new(FoundKind.Construction) { Construction = construction };

        public static Found Value(ExpressionSyntax expression, TraceWhere where) => new(FoundKind.Value) { Expression = expression, Where = where };

        public static Found OfSpread(ExpressionSyntax expression, TraceWhere where) => new(FoundKind.Spread) { Expression = expression, Where = where };
    }

    // One trace's names and the first invocation it reached.
    private sealed class Run
    {
        public int Names { get; set; }

        public (InvocationExpressionSyntax Call, TraceWhere Where)? First { get; set; }
    }
}

/// <summary>Where syntax the trace reads is written (Spec 016 §8.2).</summary>
/// <param name="Helper">The followed helper it is written in; null for the test.</param>
/// <param name="Scopes">For an assertion's traced expression, where its names are looked up (a substituted name is the caller's); null for syntax in the tree.</param>
/// <param name="Anchor">A node of the tree near it, for member lookup when the syntax itself isn't in the tree.</param>
/// <param name="Order">Its place in the test's order when it isn't in the tree; null to read it from the syntax.</param>
internal sealed record TraceWhere(FollowedHelper? Helper, AssertionScopes? Scopes, SyntaxNode Anchor, SourceOrder? Order);

/// <summary>One assertion's trace.</summary>
/// <param name="Origin">Its value origin (§8.3).</param>
/// <param name="FirstCall">The first invocation the trace reached (§9.3 step 1), with where it is read from; null for none.</param>
internal sealed record TraceResult(ValueOrigin Origin, (InvocationExpressionSyntax Call, TraceWhere Where)? FirstCall);

/// <summary>What an acting call runs on (§9.3): a construction, or a mock's holder.</summary>
/// <param name="Construction">The construction; null for a mock.</param>
/// <param name="Mock">The mock; null for a construction.</param>
internal sealed record ActingTarget(ConstructionDraft? Construction, MockDraft? Mock);
