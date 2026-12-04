// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Xping.Analyzers.CSharp.Assertions;
using Xping.Analyzers.CSharp.Timeouts;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Skips;

/// <summary>
/// Reads a test's skip from syntax (Spec 015 §3–§8): the table's attributes and named arguments on
/// the test and its declaring class, and its skip calls and <c>throw</c>s in the body, each with its
/// reason (§6), whether it is conditional (§7) and its span (§11), and those of the same-file
/// helpers Spec 013 followed (§9); then picks one (§8).
/// </summary>
internal sealed class SkipExtractor
{
    // §4.2: a namedArgument row's "test" stands for every test attribute of its framework.
    private const string TestAttributesName = "test";

    private const string TestFixture = "TestFixture";

    private readonly AssertionFile _file;
    private readonly SkipPatterns _patterns;
    private readonly ArgumentValues _values;

    /// <summary>Prepares extraction for one tree of one file.</summary>
    /// <param name="file">The tree's declarations.</param>
    /// <param name="patterns">The skip table.</param>
    public SkipExtractor(AssertionFile file, SkipPatterns patterns)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(patterns);
        _file = file;
        _patterns = patterns;
        _values = new ArgumentValues(file);
    }

    /// <summary>Extracts one test's skip.</summary>
    /// <param name="test">The test method, from the extractor's tree.</param>
    /// <param name="framework">The test's framework (Spec 012 §4.3).</param>
    /// <param name="assertions">The test's assertions as Spec 013 read them from the same tree: the helpers it followed (§9).</param>
    /// <returns>The skip, if any, and the IDs of the rows matched.</returns>
    public ExtractedSkip Extract(MethodDeclarationSyntax test, string framework, ExtractedAssertions assertions)
    {
        ArgumentNullException.ThrowIfNull(test);
        ArgumentNullException.ThrowIfNull(framework);
        ArgumentNullException.ThrowIfNull(assertions);

        List<Candidate> candidates = [];
        SortedSet<string> used = new(StringComparer.Ordinal);

        // §3: the class that declares the test, then the test's own attributes.
        if (test.Parent is TypeDeclarationSyntax owner)
        {
            List<AttributeSyntax> classAttributes = [.. owner.AttributeLists.SelectMany(l => l.Attributes)];

            // §5.2: with several fixtures, a fixture's skip skips only its instance.
            bool fixtureCases = classAttributes.Count(a => TestAttributes.NameOf(a.Name) == TestFixture) > 1;
            foreach (AttributeSyntax attribute in classAttributes)
                Attribute(attribute, SkipTarget.Class, framework, fixtureCases && TestAttributes.NameOf(attribute.Name) == TestFixture, candidates, used);
        }

        foreach (AttributeSyntax attribute in test.AttributeLists.SelectMany(l => l.Attributes))
            Attribute(attribute, SkipTarget.Method, framework, false, candidates, used);

        if (((SyntaxNode?)test.Body ?? test.ExpressionBody) is { } body)
        {
            FoldScope scope = new(new LocalScope(test));
            Body(new Site(body, scope, null), framework, candidates, used);

            // §9: a followed helper's skips once per call site, its arguments folded in the test.
            foreach (FollowedHelper helper in assertions.FollowedHelpers)
            {
                if (helper.Scope.Body is { } helperBody)
                    Body(new Site(helperBody, new FoldScope(helper, scope), new CallSite(helper.CallSite, body, Unobserved(helper))), framework, candidates, used);
            }
        }

        // §8.1: whole-test before cases, unconditional before conditional, then source order.
        Candidate? picked = candidates
            .OrderBy(c => c.Cases)
            .ThenBy(c => c.Conditional)
            .ThenBy(c => c.Position)
            .ThenBy(c => c.Order)
            .FirstOrDefault();

        SkipFact? skip = picked is null ? null : new SkipFact
        {
            How = picked.How,
            Conditional = picked.Conditional,
            Cases = picked.Cases,
            Reason = picked.Reason,
            Span = SyntaxText.SpanOf(picked.Tree, picked.Span),
        };
        return new ExtractedSkip(skip, used);
    }

    // §4.4: on one attribute, every row with how that gives a skip is a candidate; modifier rows
    // change the candidates of the rows they modify.
    private void Attribute(AttributeSyntax attribute, SkipTarget target, string framework, bool forceCases, List<Candidate> candidates, SortedSet<string> used)
    {
        string name = TestAttributes.NameOf(attribute.Name);
        SeparatedSyntaxList<AttributeArgumentSyntax> arguments = attribute.ArgumentList?.Arguments ?? default;

        foreach (SkipRow row in _patterns.Of(SkipKind.Attribute, name).Where(r => r.Framework == framework && r.On.Contains(target)))
        {
            List<(string? Name, ExpressionSyntax Expression)> positional = [.. arguments
                .Where(a => a.NameEquals is null)
                .Select(a => (a.NameColon?.Name.Identifier.ValueText, a.Expression))];
            if (Bind(row.ParameterList, positional) is not { } bound)
                continue;
            used.Add(row.Id);

            Draft draft = new(row.Conditional);
            for (int i = 0; i < bound.Count; i++)
            {
                foreach (ExpressionSyntax value in bound[i])
                    Apply(draft, row.ParameterList[i].Value, value, row.None, null);
            }

            foreach (AttributeArgumentSyntax argument in arguments)
            {
                if (argument.NameEquals is { } named && row.Properties.FirstOrDefault(p => p.Name == named.Name.Identifier.ValueText) is { } property)
                    Apply(draft, property.Value, argument.Expression, row.None, null);
            }

            Add(candidates, draft, row, row.Cases || forceCases, attribute.SyntaxTree, attribute.Span, attribute.SpanStart, attribute.SpanStart);
            break;
        }

        List<(SkipRow Row, Draft Draft, AttributeArgumentSyntax Argument)> own = [];
        List<(SkipRow Row, AttributeArgumentSyntax Argument)> modifiers = [];
        foreach (AttributeArgumentSyntax argument in arguments)
        {
            if (argument.NameEquals is not { } named)
                continue;

            foreach (SkipRow row in _patterns.Of(SkipKind.NamedArgument, named.Name.Identifier.ValueText))
            {
                if (row.Framework != framework || !row.On.Contains(target) || !Names(row, name, framework))
                    continue;
                used.Add(row.Id);

                if (row.IsModifier)
                {
                    modifiers.Add((row, argument));
                    continue;
                }

                Draft draft = new(row.Conditional);
                Apply(draft, row.Value!.Value, argument.Expression, row.None, null);
                own.Add((row, draft, argument));
            }
        }

        foreach ((SkipRow row, Draft draft, AttributeArgumentSyntax argument) in own)
        {
            foreach ((SkipRow modifier, AttributeArgumentSyntax modifierArgument) in modifiers.Where(m => m.Row.Modifies!.Contains(row.Member)))
                Apply(draft, modifier.Value!.Value, modifierArgument.Expression, modifier.None, null);

            // §11: a named argument's skip spans its whole attribute.
            Add(candidates, draft, row, row.Cases || forceCases, attribute.SyntaxTree, attribute.Span, attribute.SpanStart, argument.SpanStart);
        }
    }

    // §4.2: whether the named argument row reads this attribute.
    private static bool Names(SkipRow row, string attribute, string framework) =>
        row.Attributes!.Contains(attribute)
        || (row.Attributes.Contains(TestAttributesName) && TestAttributes.FrameworksOf(attribute).Any(f => f.Name == framework));

    // §3: skip calls and throws anywhere in the body, lambdas and local functions included.
    private void Body(Site site, string framework, List<Candidate> candidates, SortedSet<string> used)
    {
        foreach (SyntaxNode node in site.Body.DescendantNodesAndSelf())
        {
            switch (node)
            {
                case ThrowStatementSyntax { Expression: { } thrown } statement:
                    Throw(statement, thrown, TextSpan.FromBounds(statement.ThrowKeyword.SpanStart, thrown.Span.End), site, framework, candidates, used);
                    break;
                case ThrowExpressionSyntax expression:
                    Throw(expression, expression.Expression, expression.Span, site, framework, candidates, used);
                    break;
                case InvocationExpressionSyntax call when !IsThrown(call) && StaticMember(call.Expression) is { } member:
                    Match(_patterns.Of(SkipKind.StaticCall, member), call, Arguments(call.ArgumentList.Arguments), call.Span, site, framework, candidates, used);
                    break;
            }
        }
    }

    private void Throw(
        SyntaxNode node,
        ExpressionSyntax thrown,
        TextSpan span,
        Site site,
        string framework,
        List<Candidate> candidates,
        SortedSet<string> used)
    {
        // §4.2: `throw new T(…)` with member T, or `throw T.M(…)` with member T.M.
        (string? member, SeparatedSyntaxList<ArgumentSyntax> arguments) = SyntaxText.Strip(thrown) switch
        {
            ObjectCreationExpressionSyntax creation when SyntaxText.TypeNameOf(creation.Type) is { } type =>
                (type, creation.ArgumentList?.Arguments ?? default),
            InvocationExpressionSyntax call when StaticMember(call.Expression) is { } staticMember => (staticMember, call.ArgumentList.Arguments),
            _ => ((string?)null, default(SeparatedSyntaxList<ArgumentSyntax>)),
        };
        if (member is null)
            return;

        Match(_patterns.Of(SkipKind.Throw, member), node, Arguments(arguments), span, site, framework, candidates, used);
    }

    // §4.4: a call or throw matches at most one row; §7 decides where it sits.
    private void Match(
        IReadOnlyList<SkipRow> rows,
        SyntaxNode node,
        List<(string? Name, ExpressionSyntax Expression)> arguments,
        TextSpan span,
        Site site,
        string framework,
        List<Candidate> candidates,
        SortedSet<string> used)
    {
        foreach (SkipRow row in rows)
        {
            if (row.Framework != framework || Bind(row.ParameterList, arguments) is not { } bound)
                continue;
            used.Add(row.Id);

            Draft draft = new(row.Conditional);
            for (int i = 0; i < bound.Count; i++)
            {
                foreach (ExpressionSyntax value in bound[i])
                    Apply(draft, row.ParameterList[i].Value, value, row.None, site.Scope);
            }

            // §7 rule 4: a helper's skip is read where it is written and where the helper is called.
            Reached reached = Reach(node, site.Body, row.Throws!);
            if (site.Call is { } call)
                reached = call.Unobserved ? Reached.Swallowed : Combine(reached, Reach(call.Node, call.Body, row.Throws!));
            switch (reached)
            {
                case Reached.Swallowed:
                    return;
                case Reached.Conditionally:
                    draft.Conditional = true;
                    break;
            }

            // §8.1: a helper's skip sorts at its call site's position.
            Add(candidates, draft, row, row.Cases, node.SyntaxTree, span, site.Call?.Node.SpanStart ?? node.SpanStart, node.SpanStart);
            return;
        }
    }

    // §4.3, §6: what one argument does to the skip.
    private void Apply(Draft draft, SkipValue value, ExpressionSyntax argument, NoneValues none, FoldScope? scope)
    {
        switch (value)
        {
            case SkipValue.Reason:
                {
                    Folded folded = _values.Fold(argument, scope);
                    switch (folded.Kind)
                    {
                        case FoldedKind.Null when none.HasFlag(NoneValues.Null):
                        case FoldedKind.String when folded.Text!.Length == 0 && none.HasFlag(NoneValues.Empty):
                            draft.Skips = false;
                            break;
                        case FoldedKind.String when folded.Text!.Length > 0:
                            draft.Reason ??= folded.Text;
                            break;

                        // §4.3: a name that doesn't fold may be the null that means "run".
                        case FoldedKind.Unresolved when none != NoneValues.None && SyntaxText.Strip(argument) is IdentifierNameSyntax or MemberAccessExpressionSyntax:
                            draft.Skips = false;
                            break;
                    }

                    break;
                }

            case SkipValue.ReasonOnly:
                if (_values.Fold(argument, scope) is { Kind: FoldedKind.String, Text.Length: > 0 } reason)
                    draft.FallbackReason ??= reason.Text;
                break;
            case SkipValue.Flag:
                if (_values.Fold(argument, scope) is not { Kind: FoldedKind.Bool, Flag: true })
                    draft.Skips = false;
                break;
            case SkipValue.SkipWhenTrue:
            case SkipValue.SkipWhenFalse:
                {
                    bool skipsOn = value == SkipValue.SkipWhenTrue;
                    switch (Substituted(argument, scope))
                    {
                        case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.TrueLiteralExpression) || literal.IsKind(SyntaxKind.FalseLiteralExpression):
                            if (literal.IsKind(SyntaxKind.TrueLiteralExpression) != skipsOn)
                                draft.Skips = false;
                            break;
                        default:
                            draft.Conditional = true;
                            break;
                    }

                    break;
                }

            case SkipValue.MakesConditional:
                if (!Substituted(argument, scope).IsKind(SyntaxKind.NullLiteralExpression))
                    draft.Conditional = true;
                break;
        }
    }

    // §7: a literal is read after helper substitution, so `SkipOn(true)` around `Skip.If(flag, …)`
    // reads as `Skip.If(true, …)`. A parameter that can't be mapped stays as written.
    private static ExpressionSyntax Substituted(ExpressionSyntax argument, FoldScope? scope)
    {
        ExpressionSyntax stripped = SyntaxText.Strip(argument);
        return stripped is IdentifierNameSyntax name
            && scope is not null
            && scope.IsParameter(name.Identifier.ValueText, out ExpressionSyntax? substituted, out _)
            && substituted is not null
                ? SyntaxText.Strip(substituted)
                : stripped;
    }

    private static Reached Combine(Reached first, Reached second) =>
        first == Reached.Swallowed || second == Reached.Swallowed ? Reached.Swallowed
        : first == Reached.Conditionally || second == Reached.Conditionally ? Reached.Conditionally
        : Reached.Always;

    private static void Add(List<Candidate> candidates, Draft draft, SkipRow row, bool cases, SyntaxTree tree, TextSpan span, int position, int order)
    {
        if (!draft.Skips)
            return;
        candidates.Add(new Candidate(row.How!.Value, draft.Conditional, draft.Reason ?? draft.FallbackReason, cases, tree, span, position, order));
    }

    // §7 rule 3: whether a call or throw is reached on every run of the body.
    private static Reached Reach(SyntaxNode node, SyntaxNode body, IReadOnlySet<string> throws)
    {
        bool conditional = false;
        SyntaxNode child = node;
        while (child != body && child.Parent is { } parent)
        {
            switch (parent)
            {
                // `.ConfigureAwait(…)` on the call: the configured call stands for it.
                case MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ConfigureAwait" } access
                    when access.Expression == child && access.Parent is InvocationExpressionSyntax configured && configured.Expression == access:
                    child = configured;
                    continue;
                case AwaitExpressionSyntax:
                case BlockSyntax:
                case ExpressionStatementSyntax:
                case ThrowStatementSyntax:
                case UsingStatementSyntax:
                case LockStatementSyntax:
                case FixedStatementSyntax:
                case CheckedStatementSyntax:
                case UnsafeStatementSyntax:
                case LabeledStatementSyntax:
                case FinallyClauseSyntax:
                    break;
                case ArrowExpressionClauseSyntax when parent == body:
                    break;
                case TryStatementSyntax @try when @try.Block == child:
                    // C# hands the exception to the first matching clause only: a filterless clause
                    // that can catch the skip hides every clause after it.
                    foreach (CatchClauseSyntax clause in @try.Catches)
                    {
                        if (!CanCatch(clause, throws))
                            continue;
                        if (clause.Filter is null && !clause.Block.DescendantNodes().Any(n => n is ThrowStatementSyntax or ThrowExpressionSyntax))
                            return Reached.Swallowed;
                        conditional = true;
                        if (clause.Filter is null)
                            break;
                    }

                    break;
                case TryStatementSyntax:
                    break;
                default:
                    conditional = true;
                    break;
            }

            child = parent;
        }

        return conditional ? Reached.Conditionally : Reached.Always;
    }

    // §7: a typeless clause, `Exception` in any spelling, or a type the row throws.
    private static bool CanCatch(CatchClauseSyntax clause, IReadOnlySet<string> throws) =>
        clause.Declaration is null
        || TimeValues.TypeNameOf(clause.Declaration.Type) is { } type && (type == "Exception" || throws.Contains(type));

    // §7 rule 4: an async helper's exception goes into the Task it returns, never to its call
    // site. So an `async void` helper, or an async call whose Task is dropped, can't skip the test.
    private static bool Unobserved(FollowedHelper helper)
    {
        if (!helper.Method.Modifiers.Any(SyntaxKind.AsyncKeyword))
            return false;
        if (helper.Method.ReturnType is PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword })
            return true;

        SyntaxNode call = helper.CallSite;
        while (true)
        {
            if (call.Parent is ParenthesizedExpressionSyntax parenthesized)
            {
                call = parenthesized;
            }
            else if (call.Parent is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "ConfigureAwait" } access
                && access.Expression == call
                && access.Parent is InvocationExpressionSyntax configured
                && configured.Expression == access)
            {
                call = configured;
            }
            else
            {
                break;
            }
        }

        // A `=>` body drops its value when the method returns `void` or is `async` (an `async`
        // method's `=>` body isn't awaited; only a plain Task-returning one hands the Task back).
        return call.Parent is ExpressionStatementSyntax
            || (call.Parent is ArrowExpressionClauseSyntax { Parent: MethodDeclarationSyntax test }
                && (test.Modifiers.Any(SyntaxKind.AsyncKeyword)
                    || test.ReturnType is PredefinedTypeSyntax { Keyword.RawKind: (int)SyntaxKind.VoidKeyword }))
            || (call.Parent is AssignmentExpressionSyntax { Left: IdentifierNameSyntax { Identifier.ValueText: "_" } } discard
                && discard.Right == call
                && discard.Parent is ExpressionStatementSyntax);
    }

    // `throw T.M(…)` is a throw row's syntax, not a call row's.
    private static bool IsThrown(InvocationExpressionSyntax call)
    {
        SyntaxNode? parent = call.Parent;
        while (parent is ParenthesizedExpressionSyntax)
            parent = parent.Parent;
        return parent is ThrowStatementSyntax or ThrowExpressionSyntax;
    }

    // `T.M(…)` as `T.M`, `T` by type name, a `using` alias read as its target.
    private string? StaticMember(ExpressionSyntax expression)
    {
        if (expression is not MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access
            || access.Expression is not (IdentifierNameSyntax or MemberAccessExpressionSyntax or AliasQualifiedNameSyntax)
            || SyntaxText.TypeNameOf(access.Expression) is not { } type)
        {
            return null;
        }

        if (access.Expression is IdentifierNameSyntax && _file.Aliases.TryGetValue(type, out string? target))
            type = target;
        return type + "." + access.Name.Identifier.ValueText;
    }

    // §4.4: positional in order, then named by any of a parameter's names; a `params` parameter
    // takes every remaining positional argument; every parameter that isn't optional or `params`
    // bound, no argument left over, each argument's class accepted. Null when it doesn't bind.
    private static List<List<ExpressionSyntax>>? Bind(IReadOnlyList<SkipParameter> parameters, List<(string? Name, ExpressionSyntax Expression)> arguments)
    {
        List<List<ExpressionSyntax>> bound = [.. parameters.Select(_ => new List<ExpressionSyntax>())];
        int position = 0;
        bool positionalAllowed = true;
        foreach ((string? name, ExpressionSyntax expression) in arguments)
        {
            int index;
            if (name is not null)
            {
                index = -1;
                for (int i = 0; i < parameters.Count; i++)
                {
                    if (bound[i].Count == 0 && parameters[i].Names.Contains(name, StringComparer.Ordinal))
                    {
                        index = i;
                        break;
                    }
                }

                if (index < 0)
                    return null;

                // C# 7.2: a named argument in its own position lets positional ones follow.
                if (index == position)
                    position++;
                else
                    positionalAllowed = false;
            }
            else
            {
                if (!positionalAllowed || position >= parameters.Count)
                    return null;
                index = position;
                if (!parameters[position].IsParams)
                    position++;
            }

            if (!parameters[index].Accepts.Contains(RowMatcher.ClassOf(expression)))
                return null;
            bound[index].Add(expression);
        }

        for (int i = 0; i < parameters.Count; i++)
        {
            if (bound[i].Count == 0 && !parameters[i].Optional && !parameters[i].IsParams)
                return null;
        }

        return bound;
    }

    private static List<(string? Name, ExpressionSyntax Expression)> Arguments(SeparatedSyntaxList<ArgumentSyntax> arguments) =>
        [.. arguments.Select(a => (a.NameColon?.Name.Identifier.ValueText, a.Expression))];

    // Where a skip call or throw is read: a method body, the scope its names fold in, and, for a
    // followed helper, the call site in the test.
    private sealed record Site(SyntaxNode Body, FoldScope Scope, CallSite? Call);

    private sealed record CallSite(SyntaxNode Node, SyntaxNode Body, bool Unobserved);

    private enum Reached
    {
        Always,
        Conditionally,
        Swallowed,
    }

    // One row's skip being read: whether it still skips, and what it has found so far.
    private sealed class Draft(bool conditional)
    {
        public bool Skips { get; set; } = true;

        public bool Conditional { get; set; } = conditional;

        public string? Reason { get; set; }

        public string? FallbackReason { get; set; }
    }

    private sealed record Candidate(SkipHow How, bool Conditional, string? Reason, bool Cases, SyntaxTree Tree, TextSpan Span, int Position, int Order);
}

/// <summary>A test's skip (Spec 003 §3.7) and the table rows that matched.</summary>
/// <param name="Skip">The skip §8 picked, or null.</param>
/// <param name="UsedRows">The IDs of every row a node matched, a match that gave no skip included.</param>
internal sealed record ExtractedSkip(SkipFact? Skip, IReadOnlySet<string> UsedRows);
