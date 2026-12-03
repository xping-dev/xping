// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Core.Facts;
using Span = Xping.Core.Facts.Span;

namespace Xping.Analyzers.CSharp.Assertions;

/// <summary>
/// Reads a test's assertions and helper calls from syntax (Spec 013): which calls are assertions
/// (§4), their facts by the tables (§5) and the level rules (§7), their site (§11), and same-file
/// helpers, one level deep (§12).
/// </summary>
internal sealed class AssertionExtractor
{
    private static readonly string[] HelperWords = ["Assert", "Verify", "Expect", "Check", "Ensure", "Should"];

    private readonly AssertionFile _file;
    private readonly IReadOnlyList<AssertionTable> _tables;
    private readonly Dictionary<BaseMethodDeclarationSyntax, LocalScope> _scopes = [];
    private readonly Dictionary<(SyntaxNode Body, string Framework), bool> _holds = [];

    // §12.1's probe, outermost first, and the lowest index in it the current probe met again.
    private readonly List<(SyntaxNode Body, string Framework)> _probing = [];
    private int _lowestProbing = int.MaxValue;

    // Nos that leaned on a method still being probed. They become final when the probe they leaned
    // on ends with no, and are dropped when it ends with yes.
    // Each with the outermost probe depth it leans on; reused while that probe is still running.
    private readonly List<(SyntaxNode Body, string Framework)> _pendingNo = [];
    private readonly Dictionary<(SyntaxNode Body, string Framework), int> _pendingLowest = [];

    /// <summary>Prepares extraction for one tree of one file.</summary>
    /// <param name="file">The tree's declarations and directives.</param>
    /// <param name="tables">The assertion tables.</param>
    public AssertionExtractor(AssertionFile file, IReadOnlyList<AssertionTable> tables)
    {
        _file = file;
        _tables = tables;
    }

    /// <summary>Extracts one test's assertions and helper calls.</summary>
    /// <param name="test">The test method, from <see cref="AssertionFile.Tree"/>.</param>
    /// <param name="framework">The test's framework (Spec 012 §4.3), which decides the libraries in play.</param>
    /// <returns>The facts, in source order, and the matcher IDs of every row used.</returns>
    public ExtractedAssertions Extract(MethodDeclarationSyntax test, string framework)
    {
        ArgumentNullException.ThrowIfNull(test);
        ArgumentNullException.ThrowIfNull(framework);

        Run run = new(this, framework);
        LocalScope scope = Scope(test);
        if (scope.Body is not null)
            run.Walk(new Frame(test, scope, new AssertionScopes(scope), Depth: 0, CallSite: null, Caller: null, ViaHelper: null));
        return new ExtractedAssertions(run.Assertions, run.HelperCalls, run.Used);
    }

    private LocalScope Scope(BaseMethodDeclarationSyntax method)
    {
        if (!_scopes.TryGetValue(method, out LocalScope? scope))
            _scopes[method] = scope = new LocalScope(method);
        return scope;
    }

    // §12.1: a candidate counts when it holds an assertion (a call §4.1 steps 3–5 take) or a helper
    // call (step 6, or a nested same-file call that itself counts); one with neither gives nothing.
    private bool HoldsAssertion(SyntaxNode? body, LocalScope scope, string framework)
    {
        if (body is null)
            return false;
        (SyntaxNode, string) key = (body, framework);
        if (_holds.TryGetValue(key, out bool holds))
            return holds;

        // A no still waiting on a probe that is running: the same assumption holds, so reuse it
        // and lean on that probe too.
        if (_pendingLowest.TryGetValue(key, out int lowest))
        {
            _lowestProbing = Math.Min(_lowestProbing, lowest);
            return false;
        }

        // A recursive method is looked at once: assume no while its own body is read.
        int depth = _probing.IndexOf(key);
        if (depth >= 0)
        {
            _lowestProbing = Math.Min(_lowestProbing, depth);
            return false;
        }

        depth = _probing.Count;
        int outerLowest = _lowestProbing;
        int pendingStart = _pendingNo.Count;
        _lowestProbing = int.MaxValue;
        _probing.Add(key);
        Frame probe = new(null, scope, new AssertionScopes(scope), Depth: 1, CallSite: null, Caller: null, ViaHelper: null);
        holds = body.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Any(call => Recognize(call, probe, framework, Mode.Probe) is { Kind: RecognitionKind.HelperCall } or { IsAssertion: true });
        _probing.RemoveAt(depth);

        // A yes is final. A no that leaned on an outer method's "assume no" may change once that
        // method is done, so it waits: the answer must not depend on which method was asked first.
        // Once this probe is done without leaning further out, every no that waited under it is
        // final too: a yes anywhere below would have made this one yes. Caching them keeps a
        // cluster of methods calling one another to one probe each, not one per path.
        bool leansOnOuter = !holds && _lowestProbing < depth;
        if (leansOnOuter)
        {
            // This probe is over, so what waited on it now waits on what it leaned on.
            _pendingNo.Add(key);
            for (int i = pendingStart; i < _pendingNo.Count; i++)
                _pendingLowest[_pendingNo[i]] = Math.Min(_pendingLowest.GetValueOrDefault(_pendingNo[i], int.MaxValue), _lowestProbing);
        }
        else
        {
            _holds[key] = holds;
            for (int i = pendingStart; i < _pendingNo.Count; i++)
            {
                // After a yes they may be wrong: they assumed this method was no.
                if (!holds)
                    _holds[_pendingNo[i]] = false;
                _pendingLowest.Remove(_pendingNo[i]);
            }

            _pendingNo.RemoveRange(pendingStart, _pendingNo.Count - pendingStart);
        }

        _lowestProbing = leansOnOuter ? Math.Min(outerLowest, _lowestProbing) : outerLowest;
        return holds;
    }

    private bool HoldsAssertion(MethodDeclarationSyntax method, string framework) =>
        HoldsAssertion((SyntaxNode?)method.Body ?? method.ExpressionBody, Scope(method), framework);

    private Recognition Recognize(InvocationExpressionSyntax call, Frame frame, string framework, Mode mode)
    {
        if (SyntaxText.InvokedName(call) is not { } name)
            return Recognition.None;
        string identifier = name.Identifier.ValueText;

        // 1. A local function: its body is already part of the method (§3).
        if (call.Expression is SimpleNameSyntax && frame.Scope.HasLocalFunction(identifier))
            return new Recognition(RecognitionKind.LocalFunction) { LocalFunction = frame.Scope.LocalFunction(identifier) };

        // 2. A same-file helper: before using static, as C# binds it (§4.1).
        (IReadOnlyList<MethodDeclarationSyntax> declared, bool extension) = _file.Candidates(call, identifier);
        if (extension && IsEntryPointReceiver(call))
            declared = [];
        List<MethodDeclarationSyntax> candidates = [.. declared.Where(m => Fits(m, call.ArgumentList.Arguments.Count, extension))];
        if (candidates.Count > 0)
        {
            if (mode == Mode.Walk && candidates.Count == 1 && frame.Depth == 0)
                return new Recognition(RecognitionKind.Follow) { Helper = candidates[0], Extension = extension };
            return candidates.Any(c => HoldsAssertion(c, framework))
                ? new Recognition(RecognitionKind.HelperCall) { Name = identifier }
                : Recognition.None;
        }

        // 3–4. A row of a library in play, or one of its entry points with no row.
        if (Library(call, name, framework) is { } library)
            return library;

        // 5. A library without rows (§6.10).
        if (Unrowed(call, identifier) is { } unrowed)
            return unrowed;

        // 6. A helper name (§12.3), or an instance call to a same-file method that asserts.
        if (IsHelperName(identifier) && !_file.Declares(identifier))
            return new Recognition(RecognitionKind.HelperCall) { Name = identifier };
        if (call.Expression is MemberAccessExpressionSyntax { Expression: not (ThisExpressionSyntax or BaseExpressionSyntax) }
            && _file.MethodsNamed(identifier).Any(m => HoldsAssertion(m, framework)))
        {
            return new Recognition(RecognitionKind.HelperCall) { Name = identifier };
        }

        return Recognition.None;
    }

    // §12.1: the argument count filter, optional parameters and params arrays allowed.
    private static bool Fits(MethodDeclarationSyntax method, int arguments, bool extension)
    {
        IEnumerable<ParameterSyntax> parameters = method.ParameterList.Parameters;
        if (extension)
        {
            if (!parameters.Any())
                return false;
            parameters = parameters.Skip(1);
        }

        int required = 0;
        int optional = 0;
        bool isParams = false;
        foreach (ParameterSyntax parameter in parameters)
        {
            if (parameter.Modifiers.Any(SyntaxKind.ParamsKeyword))
                isParams = true;
            else if (parameter.Default is not null)
                optional++;
            else
                required++;
        }

        return arguments >= required && (isParams || arguments <= required + optional);
    }

    private Recognition? Library(InvocationExpressionSyntax call, SimpleNameSyntax name, string framework)
    {
        List<AssertionTable> inPlay = [.. _tables.Where(t => InPlay(t, framework))];
        string method = name.Identifier.ValueText;

        string? entry = null;
        switch (call.Expression)
        {
            case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access:
                {
                    string? typeName = ReceiverType(access);
                    if (typeName is null || !inPlay.Any(t => t.StaticEntryPoints.Contains(typeName)))
                        return null;
                    entry = typeName;
                    break;
                }

            case SimpleNameSyntax:
                {
                    // §4.4: routed through a `using static` only when an imported table has a row for the name.
                    List<StaticImport> imports = [.. _file.StaticImports.Where(i => inPlay.Any(t =>
                        t.StaticEntryPoints.Contains(i.TypeName) && t.ByMember.ContainsKey(i.TypeName + "." + method)))];
                    if (imports.Count == 0)
                        return null;
                    if (imports.Select(i => i.Key).Distinct(StringComparer.Ordinal).Count() > 1)
                        return new Recognition(RecognitionKind.Unrecognized);
                    entry = imports[0].TypeName;
                    break;
                }

            default:
                return null;
        }

        string member = entry + "." + method;
        List<(AssertionTable Table, RowMatch Match)> matches = [];
        foreach (AssertionTable table in inPlay.Where(t => t.StaticEntryPoints.Contains(entry)))
        {
            if (table.ByMember.TryGetValue(member, out IReadOnlyList<AssertionRow>? rows))
                matches.AddRange(RowMatcher.Match(rows, call, name).Select(m => (table, m)));
        }

        return matches.Count == 1
            ? new Recognition(RecognitionKind.Row) { Table = matches[0].Table, Match = matches[0].Match }
            : new Recognition(RecognitionKind.Unrecognized);
    }

    // The type name a `T.M(…)` receiver names, through a `using` alias (§4.4).
    private string? ReceiverType(MemberAccessExpressionSyntax access)
    {
        if (access.Expression is not (IdentifierNameSyntax or MemberAccessExpressionSyntax or AliasQualifiedNameSyntax))
            return null;
        if (access.Expression is IdentifierNameSyntax alias && _file.Aliases.TryGetValue(alias.Identifier.ValueText, out string? target))
            return target;
        return SyntaxText.TypeNameOf(access.Expression);
    }

    // C# binds `Assert.M(…)` to the static class, never to an extension method with `Assert` as `this`.
    private bool IsEntryPointReceiver(InvocationExpressionSyntax call) =>
        call.Expression is MemberAccessExpressionSyntax access
        && ReceiverType(access) is { } typeName
        && _tables.Any(t => t.StaticEntryPoints.Contains(typeName));

    private bool InPlay(AssertionTable table, string framework) =>
        table.When.Always
        || string.Equals(table.When.Framework, framework, StringComparison.Ordinal)
        || (table.When.Using is { } ns && _file.Uses(ns));

    // §6.10: recognized so that removing them counts, never compared.
    private Recognition? Unrowed(InvocationExpressionSyntax call, string name)
    {
        switch (call.Expression)
        {
            case SimpleNameSyntax when IsVerifyName(name) && UsesVerify():
                return new Recognition(RecognitionKind.Unrecognized);
            case MemberAccessExpressionSyntax access:
                {
                    string? receiver = access.Expression is IdentifierNameSyntax id ? id.Identifier.ValueText : null;
                    if ((receiver == "Verifier" && name.StartsWith("Verify", StringComparison.Ordinal) && UsesVerify())
                        || (receiver == "Snapshot" && name.StartsWith("Match", StringComparison.Ordinal))
                        || (receiver == "Approvals" && name.StartsWith("Verify", StringComparison.Ordinal))
                        || name is "MatchSnapshot" or "ShouldMatchApproved")
                    {
                        return new Recognition(RecognitionKind.Unrecognized);
                    }

                    // NFluent: one fact per Check.That(…) chain, at its outermost call.
                    List<InvocationExpressionSyntax> spine = Spine(call);
                    if (spine[^1].Expression is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "Check" }, Name.Identifier.ValueText: "That" })
                        return new Recognition(RecognitionKind.Unrecognized) { Owned = spine };
                    return null;
                }

            default:
                return null;
        }
    }

    private bool UsesVerify() => _file.UsingNamespaces.Any(n => n.StartsWith("Verify", StringComparison.Ordinal));

    // Verify(…), VerifyJson(…), VerifyFile(…): the Verify word, then the end or a new word.
    private static bool IsVerifyName(string name) =>
        name.StartsWith("Verify", StringComparison.Ordinal) && (name.Length == 6 || char.IsUpper(name[6]));

    // The calls of a fluent chain, outermost first: a(…).b.c(…) gives c(…), a(…).
    private static List<InvocationExpressionSyntax> Spine(InvocationExpressionSyntax outer)
    {
        List<InvocationExpressionSyntax> spine = [outer];
        ExpressionSyntax current = outer.Expression;
        while (true)
        {
            switch (current)
            {
                case MemberAccessExpressionSyntax access:
                    current = access.Expression;
                    continue;
                case InvocationExpressionSyntax inner:
                    spine.Add(inner);
                    current = inner.Expression;
                    continue;
            }

            return spine;
        }
    }

    // §12.3: a helper word, then an uppercase letter, a digit, `_` or (except for Should) the end.
    private static bool IsHelperName(string name)
    {
        foreach (string word in HelperWords)
        {
            if (!name.StartsWith(word, StringComparison.Ordinal))
                continue;
            if (name.Length == word.Length)
                return word != "Should";
            char next = name[word.Length];
            if (char.IsUpper(next) || char.IsDigit(next) || next == '_')
                return true;
        }

        return false;
    }

    private enum Mode
    {
        // Reads the test: follows a same-file helper at depth 0.
        Walk,

        // Asks what a call is without following anything (a catch block, a loop's container).
        Check,

        // Asks whether the call is an assertion or a helper call, following nothing (§12.1's probe).
        Probe,
    }

    private enum RecognitionKind
    {
        None,
        LocalFunction,
        Follow,
        HelperCall,
        Row,
        Unrecognized,
    }

    private sealed record Recognition(RecognitionKind Kind)
    {
        public static Recognition None { get; } = new(RecognitionKind.None);

        public string? Name { get; init; }

        public MethodDeclarationSyntax? Helper { get; init; }

        public bool Extension { get; init; }

        public LocalFunctionStatementSyntax? LocalFunction { get; init; }

        public AssertionTable? Table { get; init; }

        public RowMatch? Match { get; init; }

        public IReadOnlyList<InvocationExpressionSyntax> Owned { get; init; } = [];

        // Steps 3–5: a row that is an assertion or holds them, or an unrecognized call.
        public bool IsAssertion => Kind == RecognitionKind.Unrecognized
            || (Kind == RecognitionKind.Row && Match!.Row.Kind != RowKind.NotAnAssertion);
    }

    /// <summary>One method being read: the test, or a helper followed from one call site.</summary>
    private sealed record Frame(
        BaseMethodDeclarationSyntax? Method,
        LocalScope Scope,
        AssertionScopes Scopes,
        int Depth,
        InvocationExpressionSyntax? CallSite,
        Frame? Caller,
        string? ViaHelper);

    private sealed class Run(AssertionExtractor extractor, string framework)
    {
        // §11.3: an unrecognized assertion is caught only by a typeless or Exception clause.
        private static readonly HashSet<string> NoCatchers = [];

        public List<AssertionFact> Assertions { get; } = [];

        public List<HelperCall> HelperCalls { get; } = [];

        public SortedSet<string> Used { get; } = new(StringComparer.Ordinal);

        public void Walk(Frame frame)
        {
            HashSet<SyntaxNode> owned = [];
            foreach (InvocationExpressionSyntax call in frame.Scope.Body!.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                if (owned.Contains(call))
                    continue;

                Recognition recognition = extractor.Recognize(call, frame, framework, Mode.Walk);
                switch (recognition.Kind)
                {
                    case RecognitionKind.Follow:
                        Follow(call, recognition.Helper!, recognition.Extension, frame);
                        break;
                    case RecognitionKind.HelperCall:
                        HelperCalls.Add(new HelperCall { Name = recognition.Name!, Span = SyntaxText.SpanOf(call.SyntaxTree, call.Span) });
                        break;
                    case RecognitionKind.Row:
                        Used.Add(recognition.Match!.Row.MatcherId);
                        Assertions.AddRange(Facts(call, recognition.Table!, recognition.Match, frame));
                        break;
                    case RecognitionKind.Unrecognized:
                        owned.UnionWith(recognition.Owned);
                        Assertions.Add(new AssertionFact
                        {
                            Site = Site(call, frame, NoCatchers),
                            Span = SyntaxText.SpanOf(call.SyntaxTree, call.Span),
                            Text = SyntaxText.FactText(call.SyntaxTree, call.Span),
                        });
                        break;
                }
            }
        }

        // §12.1–§12.2: the helper's facts, once for this call site, in the caller's terms.
        private void Follow(InvocationExpressionSyntax call, MethodDeclarationSyntax helper, bool extension, Frame caller)
        {
            LocalScope scope = extractor.Scope(helper);
            if (scope.Body is null)
                return;

            List<ParameterSyntax> parameters = [.. helper.ParameterList.Parameters];
            Dictionary<string, ExpressionSyntax?> arguments = new(StringComparer.Ordinal);
            if (extension && parameters.Count > 0)
            {
                arguments[parameters[0].Identifier.ValueText] = ((MemberAccessExpressionSyntax)call.Expression).Expression;
                parameters.RemoveAt(0);
            }

            List<ArgumentBinder.Slot> slots = [.. parameters.Select(p => new ArgumentBinder.Slot(
                p.Identifier.ValueText,
                p.Default is not null,
                p.Modifiers.Any(SyntaxKind.ParamsKeyword)))];
            IReadOnlyList<IReadOnlyList<ExpressionSyntax>>? bound = ArgumentBinder.Bind(slots, call.ArgumentList.Arguments);
            for (int i = 0; i < parameters.Count; i++)
            {
                // A params array, or an argument the binding can't place, can't be mapped.
                ExpressionSyntax? value = null;
                if (bound is not null && !slots[i].IsParams)
                    value = bound[i] is [{ } only] ? only : parameters[i].Default?.Value;
                arguments[parameters[i].Identifier.ValueText] = value;
            }

            Walk(new Frame(
                helper,
                scope,
                new AssertionScopes(scope, caller.Scope, arguments),
                Depth: caller.Depth + 1,
                CallSite: call,
                Caller: caller,
                ViaHelper: helper.Identifier.ValueText));
        }

        private List<AssertionFact> Facts(InvocationExpressionSyntax call, AssertionTable table, RowMatch match, Frame frame)
        {
            AssertionRow row = match.Row;
            if (row.Kind == RowKind.NotAnAssertion || (row.Kind == RowKind.Container && row.Level is null))
                return [];

            AssertionScopes scopes = frame.Scopes;
            List<DraftFact> drafts;
            if (match.Argument(ParameterRoleKind.Condition) is { } condition)
            {
                // A false-form row (Assert.False, IsFalse, BeFalse) reads its condition negated (§9).
                bool negated = row.Member.EndsWith("False", StringComparison.Ordinal);
                drafts = new ConditionReader(scopes).Read(scopes.Substitute(condition), negated);
            }
            else
            {
                drafts = [RowDraft(match, scopes)];
            }

            AssertionSite? site = Site(call, frame, Catchers(table));
            Span span = SyntaxText.SpanOf(call.SyntaxTree, call.Span);
            string text = SyntaxText.FactText(call.SyntaxTree, call.Span);
            return [.. drafts.Select(d => LevelRules.Apply(d, row.MatcherId, scopes, site, span, text))];
        }

        private static DraftFact RowDraft(RowMatch match, AssertionScopes scopes)
        {
            AssertionRow row = match.Row;
            DraftFact draft = new() { Level = row.Level!.Value, Aspect = row.Aspect };

            ExpressionSyntax? subject = match.Argument(ParameterRoleKind.Subject) is { } s ? scopes.Substitute(s) : null;
            ExpressionSyntax? expected = match.Argument(ParameterRoleKind.Expected) is { } x ? scopes.Substitute(x) : null;

            // §7.3: a constant subject with a non-constant expected value is the usual swap.
            if (subject is not null && expected is not null
                && ConstantValues.IsConstant(subject, scopes.ScopeOf)
                && !ConstantValues.IsConstant(expected, scopes.ScopeOf))
            {
                (subject, expected) = (expected, subject);
            }

            if (match.Argument(ParameterRoleKind.Throws) is { } throws)
            {
                ExpressionSyntax code = scopes.Substitute(throws);
                draft.SetRoot(AssertionScopes.IsUnmapped(code) ? null : SubjectNormalizer.ThrowingCode(code, scopes));
            }
            else
            {
                draft.SetSubject(subject, fold: row.Aspect == SubjectAspect.Value);
            }

            if (expected is not null)
                draft.SetExpected(expected);
            else if (match.TypeArgument is { } type)
                draft.Expected = ExpectedValueReader.OfType(type);
            else if (row.Expected is { } implied)
                draft.Expected = ExpectedValueReader.OfSource(implied);
            else if (row.Kind == RowKind.Container && row.Aspect == SubjectAspect.Count && row.WithRole(ParameterRoleKind.Body) is { } body)
            {
                // Assert.Collection: the count is the number of inspectors (§6.1).
                int inspectors = match.Arguments.TryGetValue(body, out IReadOnlyList<ExpressionSyntax>? lambdas) ? lambdas.Count : 0;
                draft.Expected = new ExpectedValue { Fingerprint = inspectors.ToString(CultureInfo.InvariantCulture), Literal = true };
            }

            draft.ExpectsExceptionType = row.Aspect == SubjectAspect.Throws
                && (row.TypeArgs == RowTypeArgs.Expected || row.WithRole(ParameterRoleKind.Expected) is not null);

            foreach (RowParameter parameter in row.Parameters)
            {
                if (LevelRules.NumericRole(parameter.Role) is not { } role
                    || !match.Arguments.TryGetValue(parameter, out IReadOnlyList<ExpressionSyntax>? values)
                    || values is not [{ } value])
                {
                    continue;
                }

                ExpressionSyntax substituted = scopes.Substitute(value);
                if (!AssertionScopes.IsUnmapped(substituted) && ConstantValues.Number(substituted, scopes.ScopeOf) is { } number)
                    draft.Parameters.Add(new DraftParameter(role, number, parameter.Strict));
            }

            return draft;
        }

        // §11.3: the exceptions a catch must name to catch the table's assertions. FluentAssertions
        // throws through the test framework, so the framework's count for it too.
        private IReadOnlySet<string> Catchers(AssertionTable table)
        {
            if (!string.Equals(table.Library, "fluentassertions", StringComparison.Ordinal))
                return table.Exceptions;

            HashSet<string> catchers = new(table.Exceptions, StringComparer.Ordinal);
            foreach (AssertionTable owner in extractor._tables.Where(t => string.Equals(t.When.Framework, framework, StringComparison.Ordinal)))
                catchers.UnionWith(owner.Exceptions);
            return catchers;
        }

        // §11: in a loop or swallowed where it is written, or where a helper holding it is called.
        private AssertionSite? Site(InvocationExpressionSyntax call, Frame frame, IReadOnlySet<string> catchers)
        {
            bool inLoop = false;
            bool swallowed = false;
            SyntaxNode node = call;
            for (Frame? f = frame; f is not null; node = f.CallSite!, f = f.Caller)
            {
                inLoop |= InLoop(node, f);
                swallowed |= Swallowed(node, f, catchers);
                if (f.CallSite is null)
                    break;
            }

            AssertionSite site = new() { InLoop = inLoop, Swallowed = swallowed, ViaHelper = frame.ViaHelper };
            return inLoop || swallowed || frame.ViaHelper is not null ? site : null;
        }

        private bool InLoop(SyntaxNode node, Frame frame)
        {
            foreach (SyntaxNode ancestor in node.Ancestors())
            {
                if (ancestor == frame.Scope.Body)
                    return false;

                switch (ancestor)
                {
                    case ForStatementSyntax or CommonForEachStatementSyntax or WhileStatementSyntax or DoStatementSyntax:
                        return true;
                    case AnonymousFunctionExpressionSyntax { Parent: ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax outer } } }:
                        {
                            if (SyntaxText.InvokedName(outer)?.Identifier.ValueText == "ForEach")
                                return true;
                            Recognition container = extractor.Recognize(outer, frame, framework, Mode.Check);
                            if (container.Kind == RecognitionKind.Row && container.Match!.Row is { Kind: RowKind.Container, PerElement: true })
                                return true;
                            break;
                        }
                }
            }

            return false;
        }

        private bool Swallowed(SyntaxNode node, Frame frame, IReadOnlySet<string> catchers)
        {
            SyntaxNode child = node;
            foreach (SyntaxNode ancestor in node.Ancestors())
            {
                if (ancestor == frame.Scope.Body)
                    return false;

                if (ancestor is TryStatementSyntax @try && child == @try.Block
                    && @try.Catches.Any(c => c.Filter is null && Catches(c, catchers) && !FailsAgain(c.Block, frame)))
                {
                    return true;
                }

                child = ancestor;
            }

            return false;
        }

        // A typeless clause, Exception (any spelling), or one of the library's own exceptions.
        private static bool Catches(CatchClauseSyntax clause, IReadOnlySet<string> catchers)
        {
            if (clause.Declaration is null)
                return true;
            string? type = SyntaxText.TypeNameOf(clause.Declaration.Type);
            return type is not null && (type == "Exception" || catchers.Contains(type));
        }

        // §11.3: a throw, an assertion, a helper call, a call to a same-file helper that asserts, or
        // a call to a local function that asserts or throws, fails the test again.
        private bool FailsAgain(BlockSyntax block, Frame frame)
        {
            if (block.DescendantNodes().Any(n => n is ThrowStatementSyntax or ThrowExpressionSyntax))
                return true;

            foreach (InvocationExpressionSyntax call in block.DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                Recognition recognition = extractor.Recognize(call, frame, framework, Mode.Check);
                switch (recognition.Kind)
                {
                    case RecognitionKind.HelperCall:
                    case RecognitionKind.Unrecognized:
                    case RecognitionKind.Row when recognition.IsAssertion:
                        return true;
                    case RecognitionKind.LocalFunction when recognition.LocalFunction is { } function:
                        {
                            SyntaxNode? body = (SyntaxNode?)function.Body ?? function.ExpressionBody;
                            if (body is not null
                                && (body.DescendantNodes().Any(n => n is ThrowStatementSyntax or ThrowExpressionSyntax)
                                    || extractor.HoldsAssertion(body, frame.Scope, framework)))
                            {
                                return true;
                            }

                            break;
                        }
                }
            }

            return false;
        }
    }
}

/// <summary>A test's assertions and helper calls (Spec 003 §3.3), and the rows that recognized them.</summary>
/// <param name="Assertions">The assertions, in source order.</param>
/// <param name="HelperCalls">The helper calls, in source order.</param>
/// <param name="UsedMatchers">The matcher IDs of every row a call matched, containers and non-assertions included.</param>
internal sealed record ExtractedAssertions(
    IReadOnlyList<AssertionFact> Assertions,
    IReadOnlyList<HelperCall> HelperCalls,
    IReadOnlySet<string> UsedMatchers);
