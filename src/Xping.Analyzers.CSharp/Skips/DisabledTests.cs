// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Xping.Core.Facts;
using Xping.Session.Identity;

namespace Xping.Analyzers.CSharp.Skips;

/// <summary>
/// Finds the disabled tests of one side (Spec 015 §10): commented out, compiled out, and test
/// attribute removed. The facts analyzer turns each into a <see cref="TestFacts"/> with
/// <c>disabled</c> set.
/// </summary>
internal static class DisabledTests
{
    // §10.3: a region is read as the members of a class written around it.
    private const string RegionPrefix = "class R {\n";
    private const string RegionSuffix = "}\n";

    /// <summary>The disabled declarations of a side, in no particular order.</summary>
    /// <param name="discovery">The side's discovery, with every comment run read.</param>
    /// <param name="old">The old side's live tests, for <c>attributeRemoved</c>; null when there is none to compare with.</param>
    /// <param name="notLive">Positions of discovered tests the analyzer writes as disabled (§10.4, MSTest).</param>
    /// <param name="cancellationToken">Cancels the parse.</param>
    /// <returns>The declarations.</returns>
    public static IReadOnlyList<DisabledDeclaration> Find(
        FileDiscovery discovery, OldSide? old, IReadOnlySet<int> notLive, CancellationToken cancellationToken)
    {
        List<DisabledDeclaration> found = [];
        if (!discovery.Parsed)
            return found;

        foreach (CommentedTest test in discovery.Commented.Tests)
            found.Add(Declaration(DisabledHow.CommentedOut, test.Name, test.Declaration, test.Map, stop: null));

        found.AddRange(CompiledOut(discovery.Source, cancellationToken));

        if (old is not null)
            found.AddRange(AttributeRemoved(discovery, old, notLive, cancellationToken));

        return found;
    }

    /// <summary>A disabled declaration of a method of the side's own trees.</summary>
    /// <param name="how">How it is disabled.</param>
    /// <param name="name">Its declaring name.</param>
    /// <param name="method">The method.</param>
    /// <param name="discovery">The side's discovery, for the comment lines that end an attached block.</param>
    /// <returns>The declaration.</returns>
    public static DisabledDeclaration Live(DisabledHow how, string name, MethodDeclarationSyntax method, FileDiscovery discovery)
    {
        SourceText text = method.SyntaxTree.GetText();
        return Declaration(
            how,
            name,
            method,
            DeclarationMap.Of(method.SyntaxTree),
            t => discovery.Commented.OwnedLines.Contains(text.Lines.GetLineFromPosition(t.SpanStart).LineNumber));
    }

    private static DisabledDeclaration Declaration(
        DisabledHow how, string name, MethodDeclarationSyntax method, DeclarationMap map, Func<SyntaxTrivia, bool>? stop)
    {
        DeclarationMarkers markers = CSharpTestDiscovery.MarkersOf(method, stop);
        return new DisabledDeclaration(how, name, method, markers.AttachedComments, markers.Resolution.Fingerprint, map);
    }

    // §10.3: every test method of each outermost constant-false region that parses as members.
    private static IEnumerable<DisabledDeclaration> CompiledOut(ParsedSource source, CancellationToken cancellationToken)
    {
        SourceText text = source.First.GetText(cancellationToken);
        foreach (TextSpan region in PreprocessorRegions.Find(source.First, cancellationToken))
        {
            string content = text.ToString(region);
            ParsedSource parsed = CSharpParser.Parse(RegionPrefix + content + RegionSuffix, cancellationToken);
            if (parsed.HasErrors)
                continue;

            DeclarationScope scope = DeclarationScope.At(LiveAt(source, region, cancellationToken), region.Start, cancellationToken);
            DeclarationMap map = new(p => text.Lines.GetLinePosition(region.Start + p - RegionPrefix.Length));

            // P4 inside the region: the second tree first, one entry per method (Spec 012 §3.2).
            Dictionary<int, (MethodDeclarationSyntax Method, string Name)> tests = [];
            bool members = true;
            foreach (SyntaxTree tree in parsed.Trees)
            {
                // Text that closes the class early (a region starting inside a method) leaves
                // more than the one class, or the class ending before the suffix.
                CompilationUnitSyntax root = (CompilationUnitSyntax)tree.GetRoot(cancellationToken);
                if (root.Members is not [ClassDeclarationSyntax wrapper]
                    || wrapper.CloseBraceToken.SpanStart != RegionPrefix.Length + content.Length)
                {
                    members = false;
                    break;
                }

                List<(MethodDeclarationSyntax Method, string Name)> found = [];
                foreach (MemberDeclarationSyntax member in wrapper.Members)
                    scope.Tests(member, found);
                foreach ((MethodDeclarationSyntax method, string name) in found)
                    tests.TryAdd(method.Identifier.SpanStart, (method, name));
            }

            if (!members)
                continue;

            foreach ((MethodDeclarationSyntax method, string name) in tests.Values)
                yield return Declaration(DisabledHow.Preprocessor, name, method, map, stop: null);
        }
    }

    // The tree whose live members surround the region: the first in which its directive is active.
    // A region inside an outer `#if SYMBOL` branch is disabled text in the first tree, so the
    // class around it is only there in the second (§10.1: the scope at the declaration's position).
    private static SyntaxTree LiveAt(ParsedSource source, TextSpan region, CancellationToken cancellationToken)
    {
        if (source.Second is null)
            return source.First;

        int directiveLine = source.First.GetText(cancellationToken).Lines.GetLineFromPosition(region.Start).LineNumber - 1;
        foreach (SyntaxTree tree in new[] { source.First, source.Second })
        {
            SourceText text = tree.GetText(cancellationToken);
            if (CSharpParser.Directives(tree, cancellationToken)
                .Any(d => d.IsActive && text.Lines.GetLineFromPosition(d.SpanStart).LineNumber == directiveLine))
            {
                return tree;
            }
        }

        return source.First;
    }

    // §10.4: a method of the new side named as an old live test, the only method with that name,
    // and referenced nowhere else.
    private static IEnumerable<DisabledDeclaration> AttributeRemoved(
        FileDiscovery discovery, OldSide old, IReadOnlySet<int> notLive, CancellationToken cancellationToken)
    {
        HashSet<int> tests = [.. discovery.Tests.Select(t => t.Position)];
        HashSet<string> live = new(discovery.Tests.Where(t => !notLive.Contains(t.Position)).Select(t => t.DeclaringName), StringComparer.Ordinal);

        // Every method declared in a class, in either tree, once (§3.2: the same identifier position).
        Dictionary<int, (MethodDeclarationSyntax Method, string Name)> methods = [];
        foreach (SyntaxTree tree in discovery.Source.Trees)
        {
            DeclarationScope scope = new([], [], InClass: false);
            foreach (MemberDeclarationSyntax member in ((CompilationUnitSyntax)tree.GetRoot(cancellationToken)).Members)
                Methods(member, scope, methods);
        }

        IEnumerable<IGrouping<string, (MethodDeclarationSyntax Method, string Name)>> byName = methods.Values
            .GroupBy(m => m.Name, StringComparer.Ordinal)
            .Where(g => old.LiveNames.Contains(g.Key) && !live.Contains(g.Key));
        foreach (IGrouping<string, (MethodDeclarationSyntax Method, string Name)> group in byName)
        {
            if (group.Count() != 1)
                continue;

            (MethodDeclarationSyntax method, string name) = group.Single();
            if (tests.Contains(method.Identifier.SpanStart) || IsReferenced(discovery.Source, method, cancellationToken))
                continue;

            yield return Live(DisabledHow.AttributeRemoved, name, method, discovery);
        }
    }

    private static void Methods(MemberDeclarationSyntax member, DeclarationScope scope, Dictionary<int, (MethodDeclarationSyntax, string)> into)
    {
        switch (member)
        {
            case MethodDeclarationSyntax method when scope.InClass:
                into.TryAdd(method.Identifier.SpanStart, (method, TestNames.Build(scope.Namespaces, scope.Types, method.Identifier.ValueText)));
                break;
            case TypeDeclarationSyntax type:
                {
                    DeclarationScope inner = new(
                        scope.Namespaces,
                        [.. scope.Types, new ContainingType(type.Identifier.ValueText, type.TypeParameterList?.Parameters.Count ?? 0)],
                        DeclarationScope.IsClass(type));
                    foreach (MemberDeclarationSyntax nested in type.Members)
                        Methods(nested, inner, into);
                    break;
                }

            case BaseNamespaceDeclarationSyntax ns when TypeName.From(ns.Name) is { Global: false } name:
                {
                    DeclarationScope inner = scope.WithNamespace(name.Segments);
                    foreach (MemberDeclarationSyntax nested in ns.Members)
                        Methods(nested, inner, into);
                    break;
                }
        }
    }

    // §10.4: an invocation, a method group or nameof: any simple name equal to the method's,
    // outside its own declaration, in either tree.
    private static bool IsReferenced(ParsedSource source, MethodDeclarationSyntax method, CancellationToken cancellationToken)
    {
        string name = method.Identifier.ValueText;
        TextSpan own = method.Span;
        foreach (SyntaxTree tree in source.Trees)
        {
            if (tree.GetRoot(cancellationToken).DescendantNodes()
                .OfType<SimpleNameSyntax>()
                .Any(n => string.Equals(n.Identifier.ValueText, name, StringComparison.Ordinal) && !own.Contains(n.SpanStart)))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>What the new side's <c>attributeRemoved</c> reads from the old side (Spec 015 §10.4).</summary>
/// <param name="LiveNames">The declaring names of the old side's live tests.</param>
/// <param name="MarkedClasses">The full names of the old side's classes with an MSTest class marker on a part.</param>
internal sealed record OldSide(IReadOnlySet<string> LiveNames, IReadOnlySet<string> MarkedClasses);

/// <summary>A disabled test before its facts are read (Spec 015 §10.1).</summary>
/// <param name="How">How it is disabled.</param>
/// <param name="Name">The declaring name.</param>
/// <param name="Method">The declaration.</param>
/// <param name="AttachedComments">Its attached comment block (Spec 012 §6.2).</param>
/// <param name="Fingerprint">The resolved fingerprint, or null.</param>
/// <param name="Map">Maps the declaration's positions to the file.</param>
internal sealed record DisabledDeclaration(
    DisabledHow How,
    string Name,
    MethodDeclarationSyntax Method,
    IReadOnlyList<SyntaxTrivia> AttachedComments,
    string? Fingerprint,
    DeclarationMap Map);
