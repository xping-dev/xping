// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Xping.Analyzers.CSharp.Assertions;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Timeouts;

/// <summary>
/// Reads a test's time limits from syntax (Spec 014): its attributes and its NUnit class's (§6),
/// and the pattern rows and delay races in its body (§4.3, §7), each value folded (§5) and judged
/// (§5.4), with its span (§11).
/// </summary>
/// <remarks>
/// Elapsed-time upper bounds (§8.2) and NUnit polling (§9) come through Spec 013's hook, and
/// same-file helpers (§10) are the ones Spec 013 followed.
/// TODO(spec): Spec 014 §8.5 — fill <c>expected.resolved</c> once Spec 085 phase 1 adds
/// <c>ExpectedValue.Resolved</c>; the hook would also hand over each expected argument and its scope.
/// </remarks>
internal sealed class TimeoutExtractor
{
    private const string DelayRace = "delayRace";
    private const string ElapsedAssertion = "elapsedAssertion";
    private const string PollingSource = "polling";

    // §7.4: `Task.Delay(limit)` and `Task.Delay(limit, cancellationToken|timeProvider)`.
    private static readonly PatternParameter[] DelayParameters =
    [
        new(["millisecondsDelay", "delay"], IsLimit: true, Optional: false, IfUnknown.Unresolved),
        new(["cancellationToken", "timeProvider"], IsLimit: false, Optional: true, IfUnknown.Unresolved),
    ];

    // §7.3: a declared type that makes the argument a limit, whatever its name.
    private static readonly HashSet<string> LimitTypes = new(StringComparer.Ordinal) { "TimeSpan", "int", "long", "double", "Int32", "Int64", "Double" };

    private readonly TimeoutPatterns _patterns;
    private readonly TimeValues _values;

    /// <summary>Prepares extraction for one tree of one file.</summary>
    /// <param name="file">The tree's declarations.</param>
    /// <param name="patterns">The pattern table.</param>
    public TimeoutExtractor(AssertionFile file, TimeoutPatterns patterns)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(patterns);
        _patterns = patterns;
        _values = new TimeValues(file);
    }

    /// <summary>Extracts one test's timeouts.</summary>
    /// <param name="test">The test method, from the extractor's tree.</param>
    /// <param name="framework">The test's framework (Spec 012 §4.3).</param>
    /// <param name="assertions">
    /// The test's assertions as Spec 013 read them from the same tree: the helpers it followed (§10)
    /// and the recognized assertions §8.2 and §9 read.
    /// </param>
    /// <returns>The facts, ordered by span, and the IDs of the rows matched.</returns>
    public ExtractedTimeouts Extract(MethodDeclarationSyntax test, string framework, ExtractedAssertions assertions)
    {
        ArgumentNullException.ThrowIfNull(test);
        ArgumentNullException.ThrowIfNull(framework);
        ArgumentNullException.ThrowIfNull(assertions);

        FoldScope scope = new(new LocalScope(test));
        List<TimeoutFact> facts = [];
        SortedSet<string> used = new(StringComparer.Ordinal);

        TestAttributeArguments(test, framework, facts, used);
        Attributes(test, framework, facts, used);
        Body(scope, framework, facts, used);

        // §10: a followed helper's limits once per call site, its arguments folded in the test.
        Dictionary<FollowedHelper, FoldScope> helpers = [];
        foreach (FollowedHelper helper in assertions.FollowedHelpers)
        {
            helpers[helper] = new FoldScope(helper, scope);
            Body(helpers[helper], framework, facts, used);
        }

        foreach (AssertionHook hook in assertions.Hooks)
        {
            FoldScope hookScope = hook.Helper is { } helper && helpers.TryGetValue(helper, out FoldScope? helperScope) ? helperScope : scope;
            Elapsed(hook, hookScope, facts);
            if (string.Equals(framework, "nunit", StringComparison.Ordinal) && hook.Constraint is { } constraint)
                Polling(hook, constraint, hookScope, facts);
        }

        List<TimeoutFact> ordered = [.. facts
            .OrderBy(f => f.Span.Line)
            .ThenBy(f => f.Span.Column)
            .ThenBy(f => f.Span.EndLine)
            .ThenBy(f => f.Span.EndColumn)];
        return new ExtractedTimeouts(ordered, used);
    }

    // §4.3, §7: the pattern rows and delay races in one method body.
    private void Body(FoldScope scope, string framework, List<TimeoutFact> facts, SortedSet<string> used)
    {
        // §7.4: one fact per `Task.Delay`, however many `WhenAny` arguments name it.
        HashSet<InvocationExpressionSyntax> delays = [];

        foreach (SyntaxNode node in scope.Locals.Body?.DescendantNodes() ?? [])
        {
            switch (node)
            {
                case ObjectCreationExpressionSyntax creation when SyntaxText.TypeNameOf(creation.Type) is { } type:
                    Creation(creation, type, creation.ArgumentList?.Arguments ?? default, scope, framework, facts, used);
                    break;
                case ImplicitObjectCreationExpressionSyntax creation when TargetType(creation) is { } type:
                    Creation(creation, type, creation.ArgumentList.Arguments, scope, framework, facts, used);
                    break;
                case InvocationExpressionSyntax call:
                    Call(call, scope, framework, facts, used);
                    WhenAny(call, scope, delays, facts);
                    break;
            }
        }
    }

    // §8.2: each upper bound on elapsed time, read in the subject's unit, with the assertion's span
    // and the elapsed operand's root as its subject.
    private void Elapsed(AssertionHook hook, FoldScope scope, List<TimeoutFact> facts)
    {
        List<(ExpressionSyntax Subject, ExpressionSyntax Bound)> bounds = [.. hook.Limits.Bounds.Select(b => (b.Subject, b.Bound))];

        // `b > a` reads as `a < b`, whichever side is constant.
        foreach (ConditionComparison comparison in hook.Limits.Comparisons)
        {
            bounds.Add(comparison.Kind is SyntaxKind.LessThanExpression or SyntaxKind.LessThanOrEqualExpression
                ? (comparison.Left, comparison.Right)
                : (comparison.Right, comparison.Left));
        }

        foreach ((ExpressionSyntax subject, ExpressionSyntax bound) in bounds)
        {
            ExpressionSyntax substituted = hook.Scopes.Substitute(subject);
            if (AssertionScopes.IsUnmapped(substituted))
                continue;
            ExpressionSyntax root = SubjectNormalizer.Root(substituted);
            if (ElapsedReader.UnitOf(root, hook.Scopes.ScopeOf) is not { } unit)
                continue;

            TimeValue value = _values.Fold(bound, scope);
            TimeValue read = (unit.Kind, value.Kind) switch
            {
                (ElapsedUnitKind.Duration, TimeValueKind.Duration) => value,
                (ElapsedUnitKind.Number, TimeValueKind.Number) => TimeValue.Duration(value.Value * unit.MsPerUnit),
                _ => TimeValue.Unresolved,
            };

            Add(facts, ElapsedAssertion, Judge(read, LimitValues.None, LimitValues.None), hook.Node.SyntaxTree, hook.Node.Span, SyntaxText.Normalized(root));
        }
    }

    // §9: NUnit's `.After(n)` in an `Assert.That` constraint, n in its unit link's unit.
    private void Polling(AssertionHook hook, ExpressionSyntax constraint, FoldScope scope, List<TimeoutFact> facts)
    {
        foreach ((ExpressionSyntax delay, double msPerUnit) in ElapsedReader.AfterLinks(constraint))
        {
            TimeValue value = _values.Fold(delay, scope);
            TimeValue read = value.Kind == TimeValueKind.Number ? TimeValue.Duration(value.Value * msPerUnit) : TimeValue.Unresolved;
            Add(facts, PollingSource, Judge(read, LimitValues.None, LimitValues.None), hook.Node.SyntaxTree, hook.Node.Span);
        }
    }

    // §6.1: `Timeout = n` on the attribute that made the method a test.
    private void TestAttributeArguments(MethodDeclarationSyntax test, string framework, List<TimeoutFact> facts, SortedSet<string> used)
    {
        List<TimeoutRow> rows = [.. _patterns.Of(PatternKind.TestAttributeArgument).Where(r => Applies(r, framework))];
        if (rows.Count == 0)
            return;

        foreach (AttributeSyntax attribute in test.AttributeLists.SelectMany(l => l.Attributes))
        {
            if (!TestAttributes.FrameworksOf(TestAttributes.NameOf(attribute.Name)).Any(f => f.Name == framework))
                continue;

            foreach (AttributeArgumentSyntax argument in attribute.ArgumentList?.Arguments ?? default)
            {
                if (argument.NameEquals is not { } named)
                    continue;
                foreach (TimeoutRow row in rows.Where(r => r.Member == named.Name.Identifier.ValueText))
                {
                    used.Add(row.Id);
                    Add(facts, row.Source, Judge(argument.Expression, null, row, IfUnknown.Unresolved), argument.SyntaxTree, argument.Span);
                }
            }
        }
    }

    // §6.1–§6.2: the test's own attributes, and for a row read on classes, the declaring class's
    // when the method has no attribute of the same name.
    private void Attributes(MethodDeclarationSyntax test, string framework, List<TimeoutFact> facts, SortedSet<string> used)
    {
        List<AttributeSyntax> own = [.. test.AttributeLists.SelectMany(l => l.Attributes)];
        foreach (AttributeSyntax attribute in own)
            Attribute(attribute, AttributeTarget.Method, framework, facts, used);

        if (test.Parent is not TypeDeclarationSyntax owner)
            return;
        HashSet<string> ownNames = new(own.Select(a => TestAttributes.NameOf(a.Name)), StringComparer.Ordinal);
        foreach (AttributeSyntax attribute in owner.AttributeLists.SelectMany(l => l.Attributes))
        {
            if (!ownNames.Contains(TestAttributes.NameOf(attribute.Name)))
                Attribute(attribute, AttributeTarget.Class, framework, facts, used);
        }
    }

    private void Attribute(AttributeSyntax attribute, AttributeTarget target, string framework, List<TimeoutFact> facts, SortedSet<string> used)
    {
        IEnumerable<TimeoutRow> rows = _patterns.Of(PatternKind.Attribute, TestAttributes.NameOf(attribute.Name))
            .Where(r => Applies(r, framework) && r.On.Contains(target));

        // §4.3: only constructor arguments bind; a named property (CooperativeCancellation = true) is ignored.
        List<(string? Name, ExpressionSyntax Expression)> arguments = [.. (attribute.ArgumentList?.Arguments ?? default)
            .Where(a => a.NameEquals is null)
            .Select(a => (a.NameColon?.Name.Identifier.ValueText, a.Expression))];
        Match(rows, arguments, null, attribute.SyntaxTree, attribute.Span, facts, used);
    }

    private void Creation(
        ExpressionSyntax creation,
        string type,
        SeparatedSyntaxList<ArgumentSyntax> arguments,
        FoldScope scope,
        string framework,
        List<TimeoutFact> facts,
        SortedSet<string> used)
    {
        IEnumerable<TimeoutRow> rows = _patterns.Of(PatternKind.Creation, type).Where(r => Applies(r, framework));
        Match(rows, Arguments(arguments), scope, creation.SyntaxTree, creation.Span, facts, used);
    }

    // `<x>.M(…)` (instanceCall) and `T.M(…)` (staticCall). An `await` around it and a
    // `.ConfigureAwait(…)` after it are other nodes, so they don't get in the way.
    private void Call(InvocationExpressionSyntax call, FoldScope scope, string framework, List<TimeoutFact> facts, SortedSet<string> used)
    {
        (ExpressionSyntax? receiver, SimpleNameSyntax? name) = call.Expression switch
        {
            MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access => (access.Expression, access.Name),
            MemberBindingExpressionSyntax binding => (null, binding.Name),
            _ => ((ExpressionSyntax?)null, (SimpleNameSyntax?)null),
        };
        if (name is null)
            return;

        string method = name.Identifier.ValueText;
        List<(string?, ExpressionSyntax)> arguments = Arguments(call.ArgumentList.Arguments);
        string? receiverName = receiver is null ? null : SyntaxText.TypeNameOf(receiver);

        // §11: from the member name, since the receiver is code under test.
        IEnumerable<TimeoutRow> instance = _patterns.Of(PatternKind.InstanceCall, method)
            .Where(r => Applies(r, framework) && !(receiverName is not null && r.ExcludeReceivers.Contains(receiverName)));
        Match(instance, arguments, scope, call.SyntaxTree, AssertionSpan(instance, call) ?? TextSpan.FromBounds(name.SpanStart, call.Span.End), facts, used);

        if (receiver is not null && receiverName is not null && TypeNameStart(receiver) is { } start)
        {
            IEnumerable<TimeoutRow> statics = _patterns.Of(PatternKind.StaticCall, receiverName + "." + method).Where(r => Applies(r, framework));
            Match(statics, arguments, scope, call.SyntaxTree, AssertionSpan(statics, call) ?? TextSpan.FromBounds(start, call.Span.End), facts, used);
        }
    }

    // §11: a row that is also an assertion (§8.3's completion checks, §9's FluentAssertions polling)
    // takes the assertion's span, the whole call, as Spec 013 §13 gives it, so §8.4 can match them.
    private static TextSpan? AssertionSpan(IEnumerable<TimeoutRow> rows, InvocationExpressionSyntax call) =>
        rows.Any(r => r.Source is ElapsedAssertion or PollingSource) ? call.Span : null;

    // §7.4: each `Task.Delay(…)` among `Task.WhenAny(…)`'s tasks.
    private void WhenAny(InvocationExpressionSyntax call, FoldScope scope, HashSet<InvocationExpressionSyntax> delays, List<TimeoutFact> facts)
    {
        if (!IsTaskCall(call, "WhenAny"))
            return;

        foreach (ArgumentSyntax argument in call.ArgumentList.Arguments)
        {
            IEnumerable<ExpressionSyntax> tasks = SyntaxText.Strip(argument.Expression) switch
            {
                ArrayCreationExpressionSyntax array => array.Initializer?.Expressions ?? [],
                ImplicitArrayCreationExpressionSyntax array => array.Initializer.Expressions,
                CollectionExpressionSyntax collection => collection.Elements.OfType<ExpressionElementSyntax>().Select(e => e.Expression),
                { } task => [task],
            };

            foreach (ExpressionSyntax task in tasks)
            {
                if (Delay(task, scope) is not { } delay || !delays.Add(delay))
                    continue;
                List<ExpressionSyntax?>? bound = Bind(DelayParameters, Arguments(delay.ArgumentList.Arguments));
                if (bound?[0] is not { } limit)
                    continue;

                TimeoutValue? value = Judge(limit, scope, LimitValues.MinusOne, LimitValues.None, IfUnknown.Unresolved);
                Add(facts, DelayRace, value, delay.SyntaxTree, delay.Span);
            }
        }
    }

    // A `Task.Delay(…)` call, or a local whose initializer is one and that is never written again.
    private static InvocationExpressionSyntax? Delay(ExpressionSyntax task, FoldScope scope)
    {
        ExpressionSyntax expression = SyntaxText.Strip(task);
        if (expression is IdentifierNameSyntax name && scope.Locals.Unchanged(name.Identifier.ValueText) is { Initializer.Value: { } initializer })
            expression = SyntaxText.Strip(initializer);
        return expression is InvocationExpressionSyntax call && IsTaskCall(call, "Delay") ? call : null;
    }

    private static bool IsTaskCall(InvocationExpressionSyntax call, string method) =>
        call.Expression is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access
        && access.Name.Identifier.ValueText == method
        && SyntaxText.TypeNameOf(access.Expression) == "Task";

    // §4.3: the first row whose parameters the arguments bind to gives one fact.
    private void Match(
        IEnumerable<TimeoutRow> rows,
        List<(string? Name, ExpressionSyntax Expression)> arguments,
        FoldScope? scope,
        SyntaxTree tree,
        TextSpan span,
        List<TimeoutFact> facts,
        SortedSet<string> used)
    {
        foreach (TimeoutRow row in rows)
        {
            if (Bind(row.Parameters, arguments) is not { } bound)
                continue;

            used.Add(row.Id);
            int index = row.Parameters.ToList().FindIndex(p => p.IsLimit);
            ExpressionSyntax limit = bound[index]!;
            Add(facts, row.Source, Judge(limit, scope, row, row.Parameters[index].IfUnknown), tree, span);
            return;
        }
    }

    private TimeoutValue? Judge(ExpressionSyntax limit, FoldScope? scope, TimeoutRow row, IfUnknown ifUnknown) =>
        Judge(limit, scope, row.Infinite, row.UnresolvedAt, ifUnknown);

    // §5.4, and §7.3 for an argument that doesn't fold. Null: no fact.
    private TimeoutValue? Judge(ExpressionSyntax limit, FoldScope? scope, LimitValues infinite, LimitValues unresolvedAt, IfUnknown ifUnknown)
    {
        TimeValue value = _values.Fold(limit, scope);
        if (value.Kind == TimeValueKind.Unresolved)
        {
            return ifUnknown switch
            {
                // §7.3: a declared limit type makes the argument a limit even where it could be a task.
                IfUnknown.Skip when !HasLimitType(limit, scope) => null,
                IfUnknown.Token when IsToken(limit, scope) => null,
                _ => new TimeoutValue { Kind = TimeoutValueKind.Unresolved },
            };
        }

        return Judge(value, infinite, unresolvedAt);
    }

    // §5.4 for a folded value.
    private static TimeoutValue Judge(TimeValue value, LimitValues infinite, LimitValues unresolvedAt)
    {
        if (value.Kind == TimeValueKind.Unresolved)
            return new TimeoutValue { Kind = TimeoutValueKind.Unresolved };

        double ms = value.Value;
        if (Names(infinite, ms))
            return new TimeoutValue { Kind = TimeoutValueKind.Infinite };
        if (Names(unresolvedAt, ms) || ms < 0)
            return new TimeoutValue { Kind = TimeoutValueKind.Unresolved };

        // `-0` is written as `0`.
        return new TimeoutValue { Kind = TimeoutValueKind.Declared, Ms = ms == 0 ? 0 : ms };
    }

    private static bool Names(LimitValues values, double ms) =>
        (values.HasFlag(LimitValues.MinusOne) && ms == -1)
        || (values.HasFlag(LimitValues.NonPositive) && ms <= 0)
        || (values.HasFlag(LimitValues.MaxInt) && ms == int.MaxValue);

    // §7.3's `token`: `CancellationToken.None`, `default`, a name declared as a CancellationToken,
    // or one whose last identifier ends with `Token` or is `ct`. A declared limit type wins.
    private bool IsToken(ExpressionSyntax argument, FoldScope? scope)
    {
        ExpressionSyntax expression = SyntaxText.Strip(argument);
        switch (expression)
        {
            case MemberAccessExpressionSyntax { Name.Identifier.ValueText: "None" } none when SyntaxText.TypeNameOf(none.Expression) == "CancellationToken":
            case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.DefaultLiteralExpression):
                return true;
            case DefaultExpressionSyntax @default:
                return TimeValues.TypeNameOf(@default.Type) == "CancellationToken";
        }

        string? declared = TimeValues.TypeNameOf(_values.DeclaredType(expression, scope));
        if (declared == "CancellationToken")
            return true;
        if (declared is not null && LimitTypes.Contains(declared))
            return false;

        string? last = expression switch
        {
            IdentifierNameSyntax name => name.Identifier.ValueText,
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
            _ => null,
        };
        return last is not null && (last.EndsWith("Token", StringComparison.OrdinalIgnoreCase) || last == "ct");
    }

    private bool HasLimitType(ExpressionSyntax argument, FoldScope? scope) =>
        TimeValues.TypeNameOf(_values.DeclaredType(SyntaxText.Strip(argument), scope)) is { } declared && LimitTypes.Contains(declared);

    private static void Add(List<TimeoutFact> facts, string source, TimeoutValue? value, SyntaxTree tree, TextSpan span, string? subject = null)
    {
        if (value is null)
            return;
        facts.Add(new TimeoutFact
        {
            Source = source,
            Value = value,
            Subject = subject,
            Span = SyntaxText.SpanOf(tree, span),
            Text = SyntaxText.FactText(tree, span),
        });
    }

    // §4.3: positional in order, then named by any of a parameter's names; every parameter that
    // isn't optional bound, no argument left over. Null when the call doesn't bind.
    private static List<ExpressionSyntax?>? Bind(IReadOnlyList<PatternParameter> parameters, List<(string? Name, ExpressionSyntax Expression)> arguments)
    {
        List<ExpressionSyntax?> bound = [.. parameters.Select(_ => (ExpressionSyntax?)null)];
        int position = 0;
        bool positionalAllowed = true;
        foreach ((string? name, ExpressionSyntax expression) in arguments)
        {
            if (name is not null)
            {
                int index = -1;
                for (int i = 0; i < parameters.Count; i++)
                {
                    if (bound[i] is null && parameters[i].Names.Contains(name, StringComparer.Ordinal))
                    {
                        index = i;
                        break;
                    }
                }

                if (index < 0)
                    return null;
                bound[index] = expression;

                // C# 7.2: a named argument in its own position lets positional ones follow.
                if (index == position)
                    position++;
                else
                    positionalAllowed = false;
                continue;
            }

            if (!positionalAllowed || position >= parameters.Count)
                return null;
            bound[position++] = expression;
        }

        for (int i = 0; i < parameters.Count; i++)
        {
            if (bound[i] is null && !parameters[i].Optional)
                return null;
        }

        return bound;
    }

    private static List<(string? Name, ExpressionSyntax Expression)> Arguments(SeparatedSyntaxList<ArgumentSyntax> arguments) =>
        [.. arguments.Select(a => (a.NameColon?.Name.Identifier.ValueText, a.Expression))];

    // A row applies to every framework when it names none.
    private static bool Applies(TimeoutRow row, string framework) =>
        row.Framework is null || string.Equals(row.Framework, framework, StringComparison.Ordinal);

    // §4.2: target-typed `new(…)` where the declared type is written as the row's type.
    private static string? TargetType(ImplicitObjectCreationExpressionSyntax creation) =>
        creation.Parent is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax declaration } }
            ? TimeValues.TypeNameOf(declaration.Type)
            : null;

    // §11: a static call's span starts at the type name, after any namespace qualifier.
    private static int? TypeNameStart(ExpressionSyntax receiver) => receiver switch
    {
        SimpleNameSyntax name => name.SpanStart,
        MemberAccessExpressionSyntax access when SyntaxText.TypeNameOf(access) is not null => access.Name.SpanStart,
        AliasQualifiedNameSyntax alias => alias.Name.SpanStart,
        _ => null,
    };
}

/// <summary>A test's timeouts (Spec 003 §3.6) and the pattern rows that matched.</summary>
/// <param name="Timeouts">The facts, ordered by span.</param>
/// <param name="UsedRows">The IDs of every row a node matched, a match that gave no fact included.</param>
internal sealed record ExtractedTimeouts(IReadOnlyList<TimeoutFact> Timeouts, IReadOnlySet<string> UsedRows);
