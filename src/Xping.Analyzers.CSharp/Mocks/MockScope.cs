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
/// One test's names for Spec 016 (§3, §5.3, §8.2's name rows): its locals and how often each is
/// written, the members it uses, the mocks it holds, and the trace from an expression to a mock's
/// wrapper or handle. Syntax only, the test's own tree.
/// </summary>
internal sealed class MockScope
{
    // Spec 014 §5.2's limit: a name may lead through at most this many names.
    private const int MaxNames = 8;

    // A write that isn't one plain assignment (`+=`, `++`, `ref`, `out`): never "written once".
    private const int Many = 2;

    private static readonly string[] SutNames = ["sut", "subject", "systemundertest"];

    private readonly MockFile _file;
    private readonly Dictionary<string, int> _declarations = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _writes = new(StringComparer.Ordinal);
    private readonly Dictionary<HolderKey, List<MockDraft>> _holders = [];
    private readonly List<SyntaxNode> _usedMembers = [];

    /// <summary>Reads the test's names.</summary>
    /// <param name="file">The tree's mock data.</param>
    /// <param name="test">The test method.</param>
    public MockScope(MockFile file, MethodDeclarationSyntax test)
    {
        _file = file;
        Test = test;
        Locals = new LocalScope(test);
        Body = Locals.Body;

        // The runner writes a parameter once.
        foreach (ParameterSyntax parameter in test.ParameterList.Parameters)
        {
            Add(_declarations, parameter.Identifier.ValueText, 1);
            Add(_writes, parameter.Identifier.ValueText, 1);
        }

        if (Body is not null)
            CountWrites(Body);

        CollectUsedMembers();
    }

    /// <summary>The test method.</summary>
    public MethodDeclarationSyntax Test { get; }

    /// <summary>The test's locals.</summary>
    public LocalScope Locals { get; }

    /// <summary>The test's body; null without one.</summary>
    public SyntaxNode? Body { get; }

    /// <summary>The tree's mock data.</summary>
    public MockFile File => _file;

    /// <summary>The mocks found so far, in the order found.</summary>
    public List<MockDraft> Mocks { get; } = [];

    /// <summary>The ids of the rows matched so far (§12's coverage hook).</summary>
    public HashSet<string> UsedRows { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The same-file members the test uses by a simple or <c>this.</c> name (§5.3), in the order
    /// first used: field declarators and properties.
    /// </summary>
    public IReadOnlyList<SyntaxNode> UsedMembers => _usedMembers;

    /// <summary>Records a mock and the holder it is in.</summary>
    /// <param name="mock">The mock.</param>
    public void Add(MockDraft mock)
    {
        Mocks.Add(mock);
        if (mock.Key is { } key)
        {
            if (!_holders.TryGetValue(key, out List<MockDraft>? list))
                _holders[key] = list = [];
            list.Add(mock);
        }
    }

    /// <summary>Whether some mock is held by this holder.</summary>
    /// <param name="key">The holder.</param>
    /// <returns>True when one is.</returns>
    public bool HoldsMock(HolderKey key) => _holders.ContainsKey(key);

    /// <summary>
    /// Whether a holder is written only once (§8.2): a local by its declaration or one assignment;
    /// a member with no initializer assigned once in the file; a parameter never assigned.
    /// </summary>
    /// <param name="key">The holder.</param>
    /// <returns>True when it is.</returns>
    public bool WrittenOnce(HolderKey key)
    {
        if (key.Local is { } local)
            return _declarations.GetValueOrDefault(local) == 1 && _writes.GetValueOrDefault(local) == 1;

        return key.Member is { } member
            && MemberInitializer(member) is null
            && _file.WritesOf(MemberName(member)) == 1;
    }

    /// <summary>
    /// What the expression is (§8.2's name rows): the wrapper or handle of a mock the test holds,
    /// or null. Parentheses, casts, <c>!</c>, <c>await</c> and <c>.ConfigureAwait(…)</c> are looked through.
    /// </summary>
    /// <param name="expression">The expression.</param>
    /// <param name="helper">
    /// The followed helper the expression is written in (§3): its parameters are the call's
    /// arguments, in the test; null for the test's own syntax.
    /// </param>
    /// <returns>The mock and whether it is its wrapper, or null.</returns>
    public MockRef? Resolve(ExpressionSyntax expression, FollowedHelper? helper = null) => Resolve(expression, 0, helper);

    /// <summary>The setup chains read so far (§9.3 step 2 skips them), from their receiver to their last link.</summary>
    public HashSet<TextSpan> SetupSpans { get; } = [];

    /// <summary>The mock a holder holds, when it holds exactly one and is written only once (§8.2).</summary>
    /// <param name="key">The holder.</param>
    /// <returns>The mock and whether the holder is its wrapper, or null.</returns>
    public MockRef? HeldMock(HolderKey key) => Held(key);

    /// <summary>The same-file field declarator or property a simple name written at <paramref name="at"/> binds to (Spec 014 §5.2), or null.</summary>
    /// <param name="at">Where the name is written, or the nearest node of the tree for a name that isn't in it.</param>
    /// <param name="name">The name.</param>
    /// <returns>The member.</returns>
    public SyntaxNode? MemberAt(SyntaxNode at, string name) => Single(_file.Assertions.MembersInScope(at, name));

    /// <summary>
    /// The holder an expression's value goes into (§5.1, §7.4): the local it initializes, the
    /// simple or <c>this.</c> name it is assigned to, or the member it is declared as. Null when
    /// it is nested in an argument, an initializer or another expression.
    /// </summary>
    /// <param name="expression">The creation or factory call.</param>
    /// <returns>The variable and its holder (null when the name isn't found here), or null.</returns>
    public (string Name, HolderKey? Key)? VariableOf(ExpressionSyntax expression)
    {
        SyntaxNode node = expression;
        while (node.Parent is ParenthesizedExpressionSyntax or CastExpressionSyntax or AwaitExpressionSyntax
            || node.Parent is PostfixUnaryExpressionSyntax { RawKind: (int)SyntaxKind.SuppressNullableWarningExpression })
        {
            node = node.Parent;
        }

        switch (node.Parent)
        {
            case EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax declarator }:
                {
                    string name = declarator.Identifier.ValueText;
                    return declarator.Parent?.Parent is BaseFieldDeclarationSyntax
                        ? (name, new HolderKey(null, declarator))
                        : (name, new HolderKey(name, null));
                }

            case EqualsValueClauseSyntax { Parent: PropertyDeclarationSyntax property }:
                return (property.Identifier.ValueText, new HolderKey(null, property));
            case AssignmentExpressionSyntax { RawKind: (int)SyntaxKind.SimpleAssignmentExpression } assignment
                when assignment.Right == node && assignment.Parent is not InitializerExpressionSyntax:
                switch (assignment.Left)
                {
                    case IdentifierNameSyntax name:
                        {
                            string identifier = name.Identifier.ValueText;
                            if (Locals.Declares(identifier))
                                return (identifier, new HolderKey(identifier, null));
                            return (identifier, Member(name) is { } member ? new HolderKey(null, member) : null);
                        }

                    case MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } access:
                        {
                            string identifier = access.Name.Identifier.ValueText;
                            return (identifier, Single(_file.Assertions.MembersInScope(access, identifier)) is { } member ? new HolderKey(null, member) : null);
                        }

                    default:
                        return null;
                }

            default:
                return null;
        }
    }

    /// <summary>The same-file field declarator or property a simple name binds to (Spec 014 §5.2), or null.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The member.</returns>
    public SyntaxNode? Member(IdentifierNameSyntax name) =>
        Single(_file.Assertions.MembersInScope(name, name.Identifier.ValueText));

    /// <summary>The declared type of a field declarator or property.</summary>
    /// <param name="member">The member.</param>
    /// <returns>The type, or null.</returns>
    public static TypeSyntax? MemberType(SyntaxNode member) => member switch
    {
        VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax declaration } => declaration.Type,
        PropertyDeclarationSyntax property => property.Type,
        _ => null,
    };

    /// <summary>The initializer of a field declarator or property, or null.</summary>
    /// <param name="member">The member.</param>
    /// <returns>The initializer's value.</returns>
    public static ExpressionSyntax? MemberInitializer(SyntaxNode member) => member switch
    {
        VariableDeclaratorSyntax declarator => declarator.Initializer?.Value,
        PropertyDeclarationSyntax property => property.Initializer?.Value,
        _ => null,
    };

    /// <summary>The name of a field declarator or property.</summary>
    /// <param name="member">The member.</param>
    /// <returns>The name.</returns>
    public static string MemberName(SyntaxNode member) => member switch
    {
        VariableDeclaratorSyntax declarator => declarator.Identifier.ValueText,
        PropertyDeclarationSyntax property => property.Identifier.ValueText,
        _ => throw new ArgumentException("Not a field declarator or property.", nameof(member)),
    };

    /// <summary>
    /// A member's span for a fact without a creation (§10): the declarator of a field; the name of
    /// a property, with its initializer if it has one.
    /// </summary>
    /// <param name="member">The member.</param>
    /// <returns>The span.</returns>
    public static TextSpan MemberSpan(SyntaxNode member) => member switch
    {
        PropertyDeclarationSyntax property => TextSpan.FromBounds(
            property.Identifier.SpanStart,
            property.Initializer?.Span.End ?? property.Identifier.Span.End),
        _ => member.Span,
    };

    /// <summary>A parameter without its attributes (§10).</summary>
    /// <param name="parameter">The parameter.</param>
    /// <returns>The span.</returns>
    public static TextSpan ParameterSpan(ParameterSyntax parameter)
    {
        int start = parameter.Modifiers.Count > 0 ? parameter.Modifiers[0].SpanStart
            : parameter.Type?.SpanStart ?? parameter.Identifier.SpanStart;
        return TextSpan.FromBounds(start, parameter.Span.End);
    }

    /// <summary>Whether a name is the system under test's (§7.3): <c>sut</c>, <c>subject</c> or <c>systemUnderTest</c>, any case, one leading <c>_</c> ignored.</summary>
    /// <param name="name">The name.</param>
    /// <returns>True when it is.</returns>
    public static bool IsSutName(string name)
    {
        string bare = name.StartsWith('_') ? name[1..] : name;
        return SutNames.Any(s => string.Equals(s, bare, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The expression without parentheses, casts, <c>!</c>, <c>await</c> and <c>.ConfigureAwait(…)</c>.</summary>
    /// <param name="expression">The expression.</param>
    /// <returns>The inner expression.</returns>
    public static ExpressionSyntax Unwrap(ExpressionSyntax expression)
    {
        while (true)
        {
            expression = SyntaxText.Strip(expression);
            switch (expression)
            {
                case CastExpressionSyntax cast:
                    expression = cast.Expression;
                    break;
                case AwaitExpressionSyntax awaited:
                    expression = awaited.Expression;
                    break;
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ConfigureAwait" } access }:
                    expression = access.Expression;
                    break;
                default:
                    return expression;
            }
        }
    }

    private MockRef? Resolve(ExpressionSyntax expression, int depth, FollowedHelper? helper)
    {
        if (depth > MaxNames)
            return null;

        switch (Unwrap(expression))
        {
            case IdentifierNameSyntax name:
                return ResolveName(name, depth + 1, helper);
            case MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } access:
                {
                    string identifier = access.Name.Identifier.ValueText;
                    return Single(_file.Assertions.MembersInScope(access, identifier)) is { } member
                        ? Held(new HolderKey(null, member))
                        : null;
                }

            // §8.2: `w.Object` / `w.FakedObject` of a wrapper is its handle.
            case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression, Name.Identifier.ValueText: "Object" or "FakedObject" } access:
                return Resolve(access.Expression, depth, helper) is { Wrapper: true } wrapper ? wrapper with { Wrapper = false } : null;

            // §8.2: `Mock.Get(h)` of a Moq handle is its wrapper.
            case InvocationExpressionSyntax { ArgumentList.Arguments: [{ } argument], Expression: MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Get" } access }
                when _file.InPlay("moq") && _file.TypeName(access.Expression) == "Mock":
                return Resolve(argument.Expression, depth, helper) is { Wrapper: false, Mock.Library: "moq" } handle ? handle with { Wrapper = true } : null;
            default:
                return null;
        }
    }

    // §2's lookup: a name the test declares is its local, whatever its kind; then the members. In a
    // followed helper, its own names first: a parameter is the call's argument (Spec 013 §12.2), in
    // the test, unless the helper writes it again.
    private MockRef? ResolveName(IdentifierNameSyntax name, int depth, FollowedHelper? helper)
    {
        string identifier = name.Identifier.ValueText;
        if (helper is not null)
        {
            if (!helper.Scope.Declares(identifier))
                return Member(name) is { } helperMember ? Held(new HolderKey(null, helperMember)) : null;

            if (IsParameter(helper.Method, identifier))
            {
                return !helper.Scope.IsWritten(identifier) && helper.Arguments.GetValueOrDefault(identifier) is { } argument
                    ? Resolve(argument, depth, InHelper(helper, argument) ? helper : null)
                    : null;
            }

            return helper.Scope.Unchanged(identifier) is { Initializer.Value: { } local } ? Resolve(local, depth, helper) : null;
        }

        if (Locals.Declares(identifier))
        {
            HolderKey key = new(identifier, null);
            if (_holders.ContainsKey(key))
                return Held(key);

            return Locals.Unchanged(identifier) is { Initializer.Value: { } initializer } ? Resolve(initializer, depth, null) : null;
        }

        return Member(name) is { } member ? Held(new HolderKey(null, member)) : null;
    }

    /// <summary>Whether a method declares a parameter of this name.</summary>
    /// <param name="method">The method.</param>
    /// <param name="name">The name.</param>
    /// <returns>True when it does.</returns>
    public static bool IsParameter(BaseMethodDeclarationSyntax method, string name) =>
        method.ParameterList.Parameters.Any(p => p.Identifier.ValueText == name);

    /// <summary>Whether a helper's argument is its parameter's default value, written in the helper, rather than the caller's syntax.</summary>
    /// <param name="helper">The helper.</param>
    /// <param name="argument">The argument.</param>
    /// <returns>True when it is written in the helper.</returns>
    public static bool InHelper(FollowedHelper helper, SyntaxNode argument) =>
        argument.Ancestors().Contains(helper.Method);

    // A holder written more than once holds more than one value: §8.2 reads it as unknown.
    private MockRef? Held(HolderKey key) =>
        _holders.TryGetValue(key, out List<MockDraft>? mocks) && mocks is [{ Traceable: true } mock]
            ? new MockRef(mock, mock.Row.Handle == HandleKind.Wrapper)
            : null;

    private static SyntaxNode? Single(IReadOnlyList<SyntaxNode> members) => members switch
    {
        [VariableDeclaratorSyntax { Parent.Parent: FieldDeclarationSyntax } field] => field,
        [PropertyDeclarationSyntax property] => property,
        _ => null,
    };

    private void CountWrites(SyntaxNode body)
    {
        foreach (SyntaxNode node in body.DescendantNodes())
        {
            switch (node)
            {
                case VariableDeclaratorSyntax v:
                    Add(_declarations, v.Identifier.ValueText, 1);
                    if (v.Initializer is not null)
                        Add(_writes, v.Identifier.ValueText, 1);
                    break;
                case SingleVariableDesignationSyntax d:
                    Add(_declarations, d.Identifier.ValueText, 1);
                    Add(_writes, d.Identifier.ValueText, Many);
                    break;
                case ForEachStatementSyntax f:
                    Add(_declarations, f.Identifier.ValueText, 1);
                    Add(_writes, f.Identifier.ValueText, Many);
                    break;
                case CatchDeclarationSyntax { Identifier.RawKind: (int)SyntaxKind.IdentifierToken } c:
                    Add(_declarations, c.Identifier.ValueText, 1);
                    Add(_writes, c.Identifier.ValueText, Many);
                    break;
                case ParameterSyntax p:
                    Add(_declarations, p.Identifier.ValueText, 1);
                    Add(_writes, p.Identifier.ValueText, Many);
                    break;
                case AssignmentExpressionSyntax a:
                    Written(a.Left, a.IsKind(SyntaxKind.SimpleAssignmentExpression) ? 1 : Many);
                    break;
                case PrefixUnaryExpressionSyntax u when u.Kind() is SyntaxKind.PreIncrementExpression or SyntaxKind.PreDecrementExpression:
                    Written(u.Operand, Many);
                    break;
                case PostfixUnaryExpressionSyntax u when u.Kind() is SyntaxKind.PostIncrementExpression or SyntaxKind.PostDecrementExpression:
                    Written(u.Operand, Many);
                    break;
                case ArgumentSyntax a when a.RefKindKeyword.Kind() is SyntaxKind.RefKeyword or SyntaxKind.OutKeyword:
                    Written(a.Expression, Many);
                    break;
            }
        }
    }

    private void Written(ExpressionSyntax target, int count)
    {
        switch (target)
        {
            case IdentifierNameSyntax name:
                Add(_writes, name.Identifier.ValueText, count);
                break;
            case TupleExpressionSyntax tuple:
                foreach (ArgumentSyntax element in tuple.Arguments)
                    Written(element.Expression, count);
                break;
            case ParenthesizedExpressionSyntax parenthesized:
                Written(parenthesized.Expression, count);
                break;
        }
    }

    // §5.3: the members the test names in an expression, not in a type, an object initializer's
    // left side or after a dot.
    private void CollectUsedMembers()
    {
        if (Body is null)
            return;

        foreach (SyntaxNode node in Body.DescendantNodes())
        {
            SyntaxNode? member = node switch
            {
                IdentifierNameSyntax name when IsValueName(name) && !Locals.Declares(name.Identifier.ValueText) => Member(name),
                MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax } access =>
                    Single(_file.Assertions.MembersInScope(access, access.Name.Identifier.ValueText)),
                _ => null,
            };

            if (member is not null && !_usedMembers.Contains(member))
                _usedMembers.Add(member);
        }
    }

    private static bool IsValueName(IdentifierNameSyntax name) => name.Parent switch
    {
        MemberAccessExpressionSyntax access when access.Name == name => false,
        MemberBindingExpressionSyntax => false,
        QualifiedNameSyntax or AliasQualifiedNameSyntax or TypeArgumentListSyntax => false,
        NameColonSyntax or NameEqualsSyntax => false,
        AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax } assignment when assignment.Left == name => false,
        _ => !SyntaxFacts.IsInTypeOnlyContext(name),
    };

    private static void Add(Dictionary<string, int> counts, string name, int count) =>
        counts[name] = counts.GetValueOrDefault(name) + count;
}

/// <summary>Where a mock or construction is held: a local or parameter of the test by name, or a member by its declaration.</summary>
/// <param name="Local">The local's or parameter's name.</param>
/// <param name="Member">The field declarator or property.</param>
internal readonly record struct HolderKey(string? Local, SyntaxNode? Member);

/// <summary>A mock as it is read, before it becomes a <see cref="MockFact"/>.</summary>
internal sealed class MockDraft
{
    /// <summary>The variable that holds it.</summary>
    public required string Variable { get; init; }

    /// <summary>Its holder; null when the name isn't declared in this file.</summary>
    public required HolderKey? Key { get; init; }

    /// <summary>The creation row; for a <c>Mock&lt;T&gt;</c>-typed member, the row of <c>new Mock</c>.</summary>
    public required MockRow Row { get; init; }

    /// <summary>The mock's library.</summary>
    public required string Library { get; init; }

    /// <summary>The mocked type's type text.</summary>
    public required string Type { get; init; }

    /// <summary>Whether some real code runs on it (§5.1, §6.4).</summary>
    public bool Partial { get; set; }

    /// <summary>The creation, or the declarator or parameter (§10).</summary>
    public required TextSpan Span { get; init; }

    /// <summary>The creation; null for a member or parameter without one.</summary>
    public ExpressionSyntax? Creation { get; init; }

    /// <summary>Whether §8.2 may trace a name to it: its holder is written only once.</summary>
    public required bool Traceable { get; init; }

    /// <summary>Its setups (§6), with what §8.2 reads of each.</summary>
    public List<SetupDraft> Setups { get; } = [];

    /// <summary>
    /// Whether §8.2 reads its setups as a partial mock's: it is partial, or it is a member or
    /// parameter whose creation isn't seen, so its <c>CallBase</c> may be set where the analyzer doesn't look.
    /// </summary>
    public bool PartialForSetups => Partial || Creation is null;
}

/// <summary>A setup as §8.2 reads it.</summary>
/// <param name="Setup">The fact.</param>
/// <param name="ConfiguresReturn">Whether its row or a link has a <c>returns</c> index, <c>many</c> or <c>null</c>.</param>
/// <param name="Order">Where it starts in the test's order (a followed helper's setup is at its call site).</param>
/// <param name="Arguments">How many arguments the configured member is given; 0 for a property.</param>
/// <param name="AnyArguments">Whether every argument is an "any" matcher, or the setup is a <c>…ForAnyArgs</c> or <c>WithAnyArguments</c> one.</param>
internal sealed record SetupDraft(MockSetup Setup, bool ConfiguresReturn, SourceOrder Order, int Arguments, bool AnyArguments);

/// <summary>
/// A place in the test's source order (§8.2): its position in the test, and for syntax in a
/// followed helper, the helper's call site and its position in the helper.
/// </summary>
/// <param name="Test">The position in the test (a helper's call site for syntax in the helper).</param>
/// <param name="Helper">The position in the helper; 0 in the test.</param>
internal readonly record struct SourceOrder(int Test, int Helper) : IComparable<SourceOrder>
{
    /// <summary>Before everything in the test: a member's initializer runs before the test does.</summary>
    public static SourceOrder First { get; } = new(int.MinValue, 0);

    /// <inheritdoc/>
    public int CompareTo(SourceOrder other) =>
        Test != other.Test ? Test.CompareTo(other.Test) : Helper.CompareTo(other.Helper);

    /// <summary>Whether <paramref name="left"/> comes before <paramref name="right"/>.</summary>
    /// <param name="left">A place.</param>
    /// <param name="right">Another place.</param>
    /// <returns>True when it does.</returns>
    public static bool operator <(SourceOrder left, SourceOrder right) => left.CompareTo(right) < 0;

    /// <summary>Whether <paramref name="left"/> comes after <paramref name="right"/>.</summary>
    /// <param name="left">A place.</param>
    /// <param name="right">Another place.</param>
    /// <returns>True when it does.</returns>
    public static bool operator >(SourceOrder left, SourceOrder right) => left.CompareTo(right) > 0;

    /// <summary>Whether <paramref name="left"/> comes before or at <paramref name="right"/>.</summary>
    /// <param name="left">A place.</param>
    /// <param name="right">Another place.</param>
    /// <returns>True when it does.</returns>
    public static bool operator <=(SourceOrder left, SourceOrder right) => left.CompareTo(right) <= 0;

    /// <summary>Whether <paramref name="left"/> comes after or at <paramref name="right"/>.</summary>
    /// <param name="left">A place.</param>
    /// <param name="right">Another place.</param>
    /// <returns>True when it does.</returns>
    public static bool operator >=(SourceOrder left, SourceOrder right) => left.CompareTo(right) >= 0;
}

/// <summary>A mock reached by the trace (§8.2): its wrapper or its handle.</summary>
/// <param name="Mock">The mock.</param>
/// <param name="Wrapper">True for the wrapper, false for the handle.</param>
internal sealed record MockRef(MockDraft Mock, bool Wrapper);
