// SPDX-License-Identifier: MIT
// Copyright (c) Xping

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

    // FakeItEasy's argument filters between `A.CallTo(…)` and its `Must…` link (§6.9): they narrow
    // which calls count, as an argument matcher does, and are not part of the root.
    private static readonly HashSet<string> CallToFilters = new(StringComparer.Ordinal)
    {
        "WithAnyArguments", "WhenArgumentsMatch", "Where", "WithReturnType", "WithNonVoidReturnType", "WithVoidReturnType", "To",
    };

    private readonly AssertionFile _file;
    private readonly ResolvedExpectations _expectations;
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
        _expectations = new ResolvedExpectations(file);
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
        Frame frame = new(test, scope, new AssertionScopes(scope), Depth: 0, CallSite: null, Caller: null, ViaHelper: null);
        run.Attributes(test, frame);
        if (scope.Body is not null)
            run.Walk(frame);
        return new ExtractedAssertions(run.Assertions, run.HelperCalls, run.Used)
        {
            FollowedHelpers = run.FollowedHelpers,
            Hooks = run.Hooks,
            Sources = run.Sources,
            HelperCallSites = run.HelperCallSites,
        };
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

        // The member verified after NSubstitute's `Received(…)` is that verification's part (§4.3):
        // the verification is read at its `Received(…)` call.
        if (call.Expression is MemberAccessExpressionSyntax { Expression: InvocationExpressionSyntax inner }
            && IsReceivedCall(inner, framework))
        {
            return Recognition.None;
        }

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

        if (Chain(call, inPlay) is { } chain)
            return chain;
        if (Prefix(call, name, inPlay) is { } prefix)
            return prefix;
        if (CallTo(call, inPlay) is { } callTo)
            return callTo;

        // `Mock.Verify(…)` is the static class's; `gateway.Verify(…)` and `sub.Received()` are the mock's.
        if (call.Expression is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } verified
            && !(ReceiverType(verified) is { } receiverType && inPlay.Any(t => t.StaticEntryPoints.Contains(receiverType))))
        {
            if (Verification(call, verified, inPlay) is { } verification)
                return verification;
            if (Received(call, verified, inPlay) is { } received)
                return received;
        }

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
            ? new Recognition(RecognitionKind.Row) { Table = matches[0].Table, Match = matches[0].Match, Owned = VerifiedParts(matches[0].Match, call.ArgumentList.Arguments) }
            : new Recognition(RecognitionKind.Unrecognized);
    }

    // §6.7: `<mock>.Verify(m => m.Send(…), …)`, the mock bound to the row's first parameter. Only
    // with a lambda first argument or none: `hasher.Verify(pw, hash)` is not Moq's, and goes on to
    // the helper step.
    private static Recognition? Verification(InvocationExpressionSyntax call, MemberAccessExpressionSyntax access, List<AssertionTable> inPlay)
    {
        string method = access.Name.Identifier.ValueText;
        List<AssertionTable> tables = [.. inPlay.Where(t => t.VerificationEntryPoints.Contains(method))];
        SeparatedSyntaxList<ArgumentSyntax> arguments = call.ArgumentList.Arguments;
        if (tables.Count == 0
            || (arguments.Count > 0 && RowMatcher.ClassOf(arguments[0].Expression) != ArgumentClass.Lambda))
        {
            return null;
        }

        List<(AssertionTable Table, RowMatch Match)> matches = [];
        foreach (AssertionTable table in tables)
        {
            if (table.ByMember.TryGetValue(method, out IReadOnlyList<AssertionRow>? rows))
                matches.AddRange(RowMatcher.Match(rows, access.Expression, [.. arguments], RowMatcher.TypeArguments(access.Name)).Select(m => (table, m)));
        }

        return matches.Count == 1
            ? new Recognition(RecognitionKind.Row) { Table = matches[0].Table, Match = matches[0].Match, Owned = VerifiedParts(matches[0].Match, arguments) }
            : new Recognition(RecognitionKind.Unrecognized) { Owned = Lambdas(arguments) };
    }

    // §6.8: `<sub>.Received(n).<member>(…)`, read at the `Received(…)` call, which the member after it
    // verifies: a call, a property read or an event. The span covers the member (§13).
    private static Recognition? Received(InvocationExpressionSyntax call, MemberAccessExpressionSyntax access, List<AssertionTable> inPlay)
    {
        string method = access.Name.Identifier.ValueText;
        List<AssertionTable> tables = [.. inPlay.Where(t => t.ReceivedEntryPoints.Contains(method))];
        if (tables.Count == 0)
            return null;

        if (call.Parent is not MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } verified || verified.Expression != call)
            return new Recognition(RecognitionKind.Unrecognized);
        SyntaxNode node = verified.Parent is InvocationExpressionSyntax invoked && invoked.Expression == verified ? invoked : verified;

        List<(AssertionTable Table, RowMatch Match)> matches = [];
        foreach (AssertionTable table in tables)
        {
            if (table.ByMember.TryGetValue(method, out IReadOnlyList<AssertionRow>? rows))
                matches.AddRange(RowMatcher.Match(rows, access.Expression, [.. call.ArgumentList.Arguments], RowMatcher.TypeArguments(access.Name)).Select(m => (table, m)));
        }

        return matches.Count == 1
            ? new Recognition(RecognitionKind.Row) { Table = matches[0].Table, Match = matches[0].Match, Node = node, VerifiedMember = verified.Name.Identifier.ValueText }
            : new Recognition(RecognitionKind.Unrecognized) { Node = node };
    }

    // §6.8: whether the call is a `Received(…)` of a library in play.
    private bool IsReceivedCall(InvocationExpressionSyntax call, string framework) =>
        call.Expression is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access
        && _tables.Any(t => t.ReceivedEntryPoints.Contains(access.Name.Identifier.ValueText) && InPlay(t, framework));

    // §6.9: `A.CallTo(…)` or `A.CallToSet(…)`, argument filters (`WithAnyArguments()`, `To(…)`), then a
    // `MustHave…` or `MustNotHave…` link and the `Then(…)` links after it, read at the outermost call
    // like a fluent chain. The call-to argument binds to each link row's first parameter. Without a
    // `Must…` link next, it is setup (`Returns(…)`), not a verification.
    private Recognition? CallTo(InvocationExpressionSyntax call, List<AssertionTable> inPlay)
    {
        foreach (AssertionTable table in inPlay.Where(t => t.CallToEntryPoints.Count > 0))
        {
            List<(InvocationExpressionSyntax Call, SimpleNameSyntax Name)> links = [];
            InvocationExpressionSyntax current = call;
            InvocationExpressionSyntax? start = null;
            while (current.Expression is MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access)
            {
                if (ReceiverType(access) is { } type && table.CallToEntryPoints.Contains(type + "." + access.Name.Identifier.ValueText))
                {
                    start = current;
                    break;
                }

                links.Add((current, access.Name));
                if (SyntaxText.Strip(access.Expression) is not InvocationExpressionSyntax next)
                    break;
                current = next;
            }

            if (start is not { ArgumentList.Arguments: [{ NameColon: null } argument] } || links.Count == 0)
                continue;
            links.Reverse();

            int first = links.FindIndex(l => !CallToFilters.Contains(l.Name.Identifier.ValueText));
            if (first < 0 || !links[first].Name.Identifier.ValueText.StartsWith("Must", StringComparison.Ordinal))
                continue;

            List<InvocationExpressionSyntax> owned = [start, .. links.Select(l => l.Call), .. Lambdas([argument])];
            List<ChainLink> read = [];
            foreach ((InvocationExpressionSyntax link, SimpleNameSyntax name) in links.Skip(first))
            {
                IReadOnlyList<RowMatch> matches = table.ByMember.TryGetValue(name.Identifier.ValueText, out IReadOnlyList<AssertionRow>? rows)
                    ? RowMatcher.Match(rows, argument.Expression, [.. link.ArgumentList.Arguments], RowMatcher.TypeArguments(name))
                    : [];
                read.Add(new ChainLink(link, matches is [{ } match] ? match : null));
                if (read[^1].Match is null)
                    break;
            }

            return new Recognition(RecognitionKind.Chain) { Table = table, Links = read, Owned = owned };
        }

        return null;
    }

    // A verification's lambdas describe calls; they don't make them (§4.3: a recognized call owns
    // its parts). Only for mock rows: a container's lambdas hold the test's own assertions.
    private static List<InvocationExpressionSyntax> VerifiedParts(RowMatch match, IEnumerable<ArgumentSyntax> arguments) =>
        match.Row.Aspect == SubjectAspect.Calls ? Lambdas(arguments) : [];

    private static List<InvocationExpressionSyntax> Lambdas(IEnumerable<ArgumentSyntax> arguments) =>
    [
        .. arguments
            .Select(a => SyntaxText.Strip(a.Expression))
            .OfType<AnonymousFunctionExpressionSyntax>()
            .SelectMany(l => l.DescendantNodes().OfType<InvocationExpressionSyntax>()),
    ];

    // §6.5: `<receiver>.Should().M(…).And.N(…)`, read at its outermost call: one fact per link that
    // matches a row. Links after `.And` keep the receiver as their subject; links after anything
    // else (`.Which`, another call's result) have none, nor has a receiver that holds a chain of its
    // own. The first link no row (or more than one) matches is unrecognized and ends the chain.
    private static Recognition? Chain(InvocationExpressionSyntax call, List<AssertionTable> inPlay)
    {
        foreach (AssertionTable table in inPlay)
        {
            foreach (string start in table.ChainEntryPoints)
            {
                if (ParseChain(call, start) is not { } parsed)
                    continue;
                (InvocationExpressionSyntax startCall, ExpressionSyntax receiver, List<(InvocationExpressionSyntax? Call, SimpleNameSyntax Name)> links) = parsed;

                // The chain owns its links and its start; its receiver and arguments are read as usual.
                List<InvocationExpressionSyntax> owned = [startCall, .. links.Select(l => l.Call).OfType<InvocationExpressionSyntax>()];
                bool nested = receiver.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Any(i => IsChainStart(i, start));
                ExpressionSyntax? subject = nested ? null : receiver;
                bool afterCall = false;
                List<ChainLink> read = [];
                for (int i = 0; i < links.Count; i++)
                {
                    (InvocationExpressionSyntax? link, SimpleNameSyntax name) = links[i];
                    if (link is null)
                    {
                        if (!afterCall || name.Identifier.ValueText != "And")
                            subject = null;
                        afterCall = false;
                        continue;
                    }

                    // An awaited link's `.ConfigureAwait(…)` is not a link (§5.3).
                    if (i == links.Count - 1 && read.Count > 0 && name.Identifier.ValueText == "ConfigureAwait")
                        break;

                    if (afterCall)
                        subject = null;
                    afterCall = true;

                    IReadOnlyList<RowMatch> matches = table.ByMember.TryGetValue($"{start}().{name.Identifier.ValueText}", out IReadOnlyList<AssertionRow>? rows)
                        ? RowMatcher.Match(rows, subject ?? AssertionScopes.NoSubject(), [.. link.ArgumentList.Arguments], RowMatcher.TypeArguments(name))
                        : [];
                    read.Add(new ChainLink(link, matches is [{ } match] ? match : null));
                    if (read[^1].Match is null)
                        break;
                }

                return new Recognition(RecognitionKind.Chain) { Table = table, Links = read, Owned = owned };
            }
        }

        return null;
    }

    // The chain from its start to the outermost call: `a.Should().Be(1).And.Be(2)` gives the
    // `Should()` call, its receiver `a`, and the links Be(1), And, Be(2). Null when the call isn't
    // a link of a chain from `start`.
    private static (InvocationExpressionSyntax Start, ExpressionSyntax Receiver, List<(InvocationExpressionSyntax? Call, SimpleNameSyntax Name)> Links)? ParseChain(
        InvocationExpressionSyntax outer,
        string start)
    {
        List<(InvocationExpressionSyntax?, SimpleNameSyntax)> links = [];
        ExpressionSyntax current = outer;
        while (true)
        {
            switch (current)
            {
                case InvocationExpressionSyntax call when IsChainStart(call, start):
                    if (links.Count == 0)
                        return null;
                    links.Reverse();

                    // Past `.Which`, `.Subject` or `.WhoseValue` the calls are the asserted object's
                    // (`.Which.Value.As<T>()`), not links: FA's chain goes on only through another
                    // `.Should()`, which is a chain of its own. Such a call is not this chain's.
                    int member = links.FindIndex(l => l.Item1 is null && l.Item2.Identifier.ValueText != "And");
                    if (member >= 0 && links.Skip(member).Any(l => l.Item1 is not null))
                        return null;
                    return (call, ((MemberAccessExpressionSyntax)call.Expression).Expression, links);
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access } call:
                    links.Add((call, access.Name));
                    current = access.Expression;
                    break;
                case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access:
                    links.Add((null, access.Name));
                    current = access.Expression;
                    break;
                default:
                    return null;
            }
        }
    }

    // `<receiver>.Should()`, no arguments.
    private static bool IsChainStart(InvocationExpressionSyntax call, string start) =>
        call is { ArgumentList.Arguments.Count: 0, Expression: MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression, Name: IdentifierNameSyntax name } }
        && name.Identifier.ValueText == start;

    // §6.6: `<receiver>.ShouldM(…)`, the receiver bound like an extension method's `this`. A
    // member no table has is not this library's (§4.3): null, so it goes on to the helper step.
    private static Recognition? Prefix(InvocationExpressionSyntax call, SimpleNameSyntax name, List<AssertionTable> inPlay)
    {
        if (call.Expression is not MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access)
            return null;

        string method = name.Identifier.ValueText;
        bool known = false;
        List<(AssertionTable Table, RowMatch Match)> matches = [];
        foreach (AssertionTable table in inPlay.Where(t => t.PrefixEntryPoints.Any(p => AssertionTables.IsPrefixed(method, p))))
        {
            if (!table.ByMember.TryGetValue(method, out IReadOnlyList<AssertionRow>? rows))
                continue;
            known = true;
            matches.AddRange(RowMatcher.Match(rows, access.Expression, [.. call.ArgumentList.Arguments], RowMatcher.TypeArguments(name)).Select(m => (table, m)));
        }

        if (!known)
            return null;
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
        Chain,
        Unrecognized,
    }

    // One link of a fluent chain: its call, and the row it matched; null for an unrecognized link.
    private sealed record ChainLink(InvocationExpressionSyntax Call, RowMatch? Match);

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

        public IReadOnlyList<ChainLink> Links { get; init; } = [];

        // The syntax the fact's span covers, when it isn't the call: NSubstitute's `Received(…)` is
        // read with the member it verifies.
        public SyntaxNode? Node { get; init; }

        // NSubstitute: the member after `Received(…)`, which completes the calls root (§8.4).
        public string? VerifiedMember { get; init; }

        // Steps 3–5: a row that is an assertion or holds them, a fluent chain, or an unrecognized call.
        public bool IsAssertion => Kind is RecognitionKind.Unrecognized or RecognitionKind.Chain
            || (Kind == RecognitionKind.Row && Match!.Row.Kind != RowKind.NotAnAssertion);

        // The row the call itself matched: the call's own, or its link's in a chain.
        public RowMatch? MatchOf(InvocationExpressionSyntax call) => Kind switch
        {
            RecognitionKind.Row => Match,
            RecognitionKind.Chain => Links.FirstOrDefault(l => l.Call == call)?.Match,
            _ => null,
        };
    }

    /// <summary>One method being read: the test, or a helper followed from one call site.</summary>
    private sealed record Frame(
        BaseMethodDeclarationSyntax? Method,
        LocalScope Scope,
        AssertionScopes Scopes,
        int Depth,
        InvocationExpressionSyntax? CallSite,
        Frame? Caller,
        string? ViaHelper)
    {
        // Spec 014 §10: the helper this frame reads, as handed to the timeout extractor.
        public FollowedHelper? Followed { get; init; }
    }

    private sealed class Run(AssertionExtractor extractor, string framework)
    {
        // §11.3: an unrecognized assertion is caught only by a typeless or Exception clause.
        private static readonly HashSet<string> NoCatchers = [];

        public List<AssertionFact> Assertions { get; } = [];

        public List<HelperCall> HelperCalls { get; } = [];

        public SortedSet<string> Used { get; } = new(StringComparer.Ordinal);

        public List<FollowedHelper> FollowedHelpers { get; } = [];

        public List<AssertionHook> Hooks { get; } = [];

        public List<AssertionSource> Sources { get; } = [];

        public List<InvocationExpressionSyntax> HelperCallSites { get; } = [];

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
                        HelperCallSites.Add(call);
                        break;
                    case RecognitionKind.Row:
                        owned.UnionWith(recognition.Owned);
                        Used.Add(recognition.Match!.Row.MatcherId);
                        Add(Facts(recognition.Node ?? call, recognition.Table!, recognition.Match, frame, recognition.VerifiedMember));
                        break;
                    case RecognitionKind.Chain:
                        owned.UnionWith(recognition.Owned);
                        foreach (ChainLink link in recognition.Links)
                        {
                            if (link.Match is null)
                            {
                                Add(Unrecognized(link.Call, frame));
                                continue;
                            }

                            Used.Add(link.Match.Row.MatcherId);
                            Add(Facts(link.Call, recognition.Table!, link.Match, frame));
                        }

                        break;
                    case RecognitionKind.Unrecognized:
                        owned.UnionWith(recognition.Owned);
                        Add(Unrecognized(recognition.Node ?? call, frame));
                        break;
                }
            }
        }

        private void Add((AssertionFact Fact, AssertionSource Source) assertion)
        {
            Assertions.Add(assertion.Fact);
            Sources.Add(assertion.Source);
        }

        private void Add(IEnumerable<(AssertionFact Fact, AssertionSource Source)> assertions)
        {
            foreach ((AssertionFact Fact, AssertionSource Source) assertion in assertions)
                Add(assertion);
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

            FollowedHelper followed = new(helper, call, scope, arguments);
            FollowedHelpers.Add(followed);
            Walk(new Frame(
                helper,
                scope,
                new AssertionScopes(scope, caller.Scope, arguments),
                Depth: caller.Depth + 1,
                CallSite: call,
                Caller: caller,
                ViaHelper: helper.Identifier.ValueText)
            {
                Followed = followed,
            });
        }

        // §4.1 for the test's attributes: MSTest's [ExpectedException(typeof(T))] (§6.4).
        public void Attributes(MethodDeclarationSyntax test, Frame frame)
        {
            foreach (AttributeSyntax attribute in test.AttributeLists.SelectMany(l => l.Attributes))
            {
                string name = TestAttributes.NameOf(attribute.Name);
                foreach (AssertionTable table in extractor._tables.Where(t => t.AttributeEntryPoints.Contains(name) && extractor.InPlay(t, framework)))
                {
                    // A property (AllowDerivedTypes = true) doesn't change what is expected.
                    List<ArgumentSyntax> arguments = [.. (attribute.ArgumentList?.Arguments ?? default)
                        .Where(a => a.NameEquals is null)
                        .Select(a => SyntaxFactory.Argument(a.NameColon, default, a.Expression))];
                    IReadOnlyList<RowMatch> matches = table.ByMember.TryGetValue(name, out IReadOnlyList<AssertionRow>? rows)
                        ? RowMatcher.Match(rows, arguments, [])
                        : [];

                    if (matches is [{ } match])
                    {
                        Used.Add(match.Row.MatcherId);
                        Add(Facts(attribute, table, match, frame));
                    }
                    else
                    {
                        Add(Unrecognized(attribute, frame));
                    }
                }
            }
        }

        private List<(AssertionFact Fact, AssertionSource Source)> Facts(SyntaxNode node, AssertionTable table, RowMatch match, Frame frame, string? verifiedMember = null)
        {
            AssertionRow row = match.Row;
            if (row.Kind == RowKind.NotAnAssertion || (row.Kind == RowKind.Container && row.Level is null))
                return [];

            AssertionScopes scopes = frame.Scopes;
            List<(DraftFact Draft, string Matcher)> drafts;
            if (match.Argument(ParameterRoleKind.Condition) is { } condition)
            {
                // A false-form row (Assert.False, IsFalse, BeFalse) reads its condition negated (§9).
                // A lambda condition (MSTest's Assert.That(() => c)) is its body (§8.1).
                bool negated = row.Member.EndsWith("False", StringComparison.Ordinal);
                if (SyntaxText.Strip(condition) is LambdaExpressionSyntax { ExpressionBody: { } body })
                    condition = body;
                drafts = [.. new ConditionReader(scopes).Read(scopes.Substitute(condition), negated).Select(d => (d, row.MatcherId))];
                Hook(node, new ElapsedLimits([], ConditionReader.Comparisons(condition, negated)), null, frame);
            }
            else if (match.Argument(ParameterRoleKind.Constraint) is { } constraint)
            {
                // §6.3: the facts come from the constraint, each with its own path in the matcher.
                ConstraintReading? reading = match.Argument(ParameterRoleKind.Subject) is { } actual
                    ? new ConstraintReader(table, scopes).Read(actual, constraint)
                    : null;

                // Spec 014 §9 reads a polling link even where the rest of the constraint isn't read.
                Hook(node, reading?.Limits ?? ElapsedLimits.None, constraint, frame);
                if (reading is null)
                    return [Unrecognized(node, frame)];
                Used.UnionWith(reading.UsedRows);
                drafts = [.. reading.Facts.Select(f => (f.Draft, $"{table.Library}:{row.Member}({f.Id})"))];
            }
            else if (row.Aspect == SubjectAspect.Calls)
            {
                // §6.7–§6.9: a mock verification, its level from the row or the times sub-table.
                if (CallReader.Read(table, match, scopes, verifiedMember) is not { } reading)
                    return [Unrecognized(node, frame)];
                if (reading.TimesRow is { } times)
                    Used.Add(times.MatcherId);
                drafts = [(reading.Draft, reading.Matcher)];
            }
            else
            {
                drafts = [(RowDrafts.Of(match, scopes), row.MatcherId)];
                if (match.Argument(ParameterRoleKind.Subject) is { } subject && match.Argument(ParameterRoleKind.UpperBound) is { } bound)
                    Hook(node, new ElapsedLimits([new ElapsedBound(subject, bound)], []), null, frame);
            }

            AssertionSite? site = Site(node, frame, Catchers(table));
            Span span = SyntaxText.SpanOf(node.SyntaxTree, node.Span);
            string text = SyntaxText.FactText(node.SyntaxTree, node.Span);
            return [.. drafts.Select(d => (
                Resolve(LevelRules.Apply(d.Draft, d.Matcher, scopes, site, span, text), d.Draft, frame),
                new AssertionSource(node, frame.Followed, scopes, d.Draft.Root, d.Draft.Aspect)))];
        }

        // Spec 014 §8.5: an expected value written as a name also gets the literal it holds.
        private AssertionFact Resolve(AssertionFact fact, DraftFact draft, Frame frame) =>
            fact.Expected is { Literal: false } expected
            && draft.ExpectedSyntax is { } syntax
            && extractor._expectations.Find(syntax, frame.Scope, frame.Followed, frame.Caller?.Scope) is { } resolved
                ? fact with { Expected = expected with { Resolved = resolved } }
                : fact;

        // Spec 013 §16: what Spec 014 §8.2 and §9 read from a recognized assertion.
        private void Hook(SyntaxNode node, ElapsedLimits limits, ExpressionSyntax? constraint, Frame frame)
        {
            if (!limits.IsEmpty || constraint is not null)
                Hooks.Add(new AssertionHook(node, limits, constraint, frame.Followed, frame.Scopes));
        }

        private (AssertionFact Fact, AssertionSource Source) Unrecognized(SyntaxNode node, Frame frame) => (
            new AssertionFact
            {
                Site = Site(node, frame, NoCatchers),
                Span = SyntaxText.SpanOf(node.SyntaxTree, node.Span),
                Text = SyntaxText.FactText(node.SyntaxTree, node.Span),
            },
            new AssertionSource(node, frame.Followed, frame.Scopes, null, SubjectAspect.Value));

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
        private AssertionSite? Site(SyntaxNode assertion, Frame frame, IReadOnlySet<string> catchers)
        {
            bool inLoop = false;
            bool swallowed = false;
            SyntaxNode node = assertion;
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
                            if (container.MatchOf(outer)?.Row is { Kind: RowKind.Container, PerElement: true })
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
                    case RecognitionKind.Chain:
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
    IReadOnlySet<string> UsedMatchers)
{
    /// <summary>The same-file helpers followed, one per call site, in call order (Spec 014 §10).</summary>
    public IReadOnlyList<FollowedHelper> FollowedHelpers { get; init; } = [];

    /// <summary>The recognized assertions Spec 014 §8.2 and §9 read, in walk order.</summary>
    public IReadOnlyList<AssertionHook> Hooks { get; init; } = [];

    /// <summary>Where each assertion comes from (Spec 016 §8.1, §9.3): one per assertion, in the same order.</summary>
    public IReadOnlyList<AssertionSource> Sources { get; init; } = [];

    /// <summary>The calls each <see cref="HelperCalls"/> fact is read from, in the same order.</summary>
    public IReadOnlyList<InvocationExpressionSyntax> HelperCallSites { get; init; } = [];
}
