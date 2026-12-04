// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Xping.Analyzers.CSharp.Assertions;
using Xping.Analyzers.CSharp.Mocks;
using Xping.Analyzers.CSharp.Skips;
using Xping.Analyzers.CSharp.Timeouts;
using Xping.Core.Facts;
using Xping.Session.Identity;
using Diagnostic = Xping.Core.Diagnostics.Diagnostic;
using Span = Xping.Core.Facts.Span;

namespace Xping.Analyzers.CSharp;

/// <summary>Reads static facts about C# tests from source (Spec 012 §8).</summary>
/// <remarks>
/// TODO(spec): Spec 014 §8.5 — <c>expected.resolved</c>, once Spec 085 adds it.
/// This fills identity, span, body, suppressions, assertions and helper calls (Spec 013), timeouts
/// (Spec 014), skips and disabled tests (Spec 015), mocks, constructions, value origins and the
/// class-under-test guess (Spec 016).
/// </remarks>
public sealed class CSharpTestAnalyzer : IStaticAnalyzer
{
    /// <inheritdoc/>
    public IReadOnlyList<string> Languages { get; } = ["csharp"];

    /// <inheritdoc/>
    public FileFacts Analyze(SourceFilePair file, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        cancellationToken.ThrowIfCancellationRequested();

        List<Diagnostic> diagnostics = [];
        OldSide? previous = null;
        FactsSide? old = file.Status == FileChangeStatus.Added
            ? null
            : Side(file, file.OldPath ?? file.Path, file.OldText, "old", null, out previous, diagnostics, cancellationToken);
        FactsSide? @new = file.Status == FileChangeStatus.Deleted
            ? null
            : Side(file, file.Path, file.NewText, "new", previous, out _, diagnostics, cancellationToken);

        return new FileFacts
        {
            Path = file.Path,
            OldPath = file.OldPath,
            Status = file.Status,
            Language = file.Language,
            Old = old,
            New = @new,
            Diagnostics = diagnostics,
        };
    }

    private static FactsSide Side(
        SourceFilePair file,
        string path,
        string? text,
        string side,
        OldSide? old,
        out OldSide? summary,
        List<Diagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        // StaticAnalysis.Run hands over only sides with text; a null text here is a caller's bug.
        ArgumentNullException.ThrowIfNull(text, side == "old" ? nameof(file.OldText) : nameof(file.NewText));

        FileDiscovery discovery = CSharpTestDiscovery.Discover(path, text, everyCommentRun: true, cancellationToken);
        if (!discovery.Parsed)
        {
            summary = null;
            diagnostics.Add(StaticAnalysis.FileNotAnalyzed(file.Path, side, NotAnalyzedReason.ParseError));
            return new FactsSide { Analysis = SideAnalysis.NotAnalyzed, NotAnalyzedReason = NotAnalyzedReason.ParseError };
        }

        ClassResolver resolver = new(discovery.Classes, nearOnly: true);

        // Spec 015 §10.4: MSTest runs no test in a class that lost its marker.
        List<DiscoveredTest> unmarked = old is null ? [] : [.. discovery.Tests.Where(t => LostItsClassMarker(t, discovery, old, resolver))];
        HashSet<int> notLive = [.. unmarked.Select(t => t.Position)];
        List<DiscoveredTest> live = [.. discovery.Tests.Where(t => !notLive.Contains(t.Position))];

        // §6.4: the old side's problems are not this change's. Spec 015 §10.1: XPD007 and XPD026
        // are for live tests, so a test written as disabled gets neither.
        if (side == "new")
        {
            diagnostics.AddRange(live.SelectMany(t => CSharpTestDiscovery.DiagnosticsOf(file.Path, t)));
        }

        // Spec 013 §3, Spec 014 §3, Spec 015 §3: a test's assertions, helpers, timeouts and skip
        // come from the tree the test is read from.
        Dictionary<SyntaxTree, Extractors> extractors = [];
        Extractors ExtractorsFor(SyntaxTree tree)
        {
            if (!extractors.TryGetValue(tree, out Extractors? set))
            {
                AssertionFile assertionFile = new(tree, discovery.Classes, resolver);
                set = new Extractors(
                    new AssertionExtractor(assertionFile, AssertionTables.All),
                    new TimeoutExtractor(assertionFile, TimeoutPatterns.Default),
                    new SkipExtractor(assertionFile, SkipPatterns.Default),
                    new MockExtractor(assertionFile, MockPatterns.Default));
                extractors[tree] = set;
            }

            return set;
        }

        List<TestFacts> tests = [.. live.Select(t => Test(t, resolver, ExtractorsFor(t.Declaration.SyntaxTree)))];

        // Spec 015 §10.1: a disabled copy next to a live test of the same name is not a second test.
        HashSet<string> liveNames = new(tests.Select(t => t.Name), StringComparer.Ordinal);
        IEnumerable<DisabledDeclaration> disabled = unmarked
            .Select(t => DisabledTests.Live(DisabledHow.AttributeRemoved, t.DeclaringName, t.Declaration, discovery))
            .Concat(DisabledTests.Find(discovery, old, notLive, cancellationToken));
        tests.AddRange(disabled.Where(d => !liveNames.Contains(d.Name)).Select(Disabled));

        summary = new OldSide(
            new HashSet<string>(live.Select(t => t.DeclaringName), StringComparer.Ordinal),
            new HashSet<string>(discovery.Classes.Where(HasMSTestMarker).Select(c => c.FullName), StringComparer.Ordinal));

        return new FactsSide
        {
            Analysis = SideAnalysis.Analyzed,
            Tests = [.. tests
                .OrderBy(t => t.Span.Line)
                .ThenBy(t => t.Name, StringComparer.Ordinal)
                .ThenBy(t => t.Span.EndLine)
                .ThenBy(t => t.Span.EndColumn)],
        };
    }

    // Spec 015 §10.4: an MSTest test whose non-abstract class had a marker on the old side, has
    // none on any part now, and runs on no marked class derived from it in this file.
    private static bool LostItsClassMarker(DiscoveredTest test, FileDiscovery discovery, OldSide old, ClassResolver resolver)
    {
        if (!string.Equals(test.Framework, MSTest.Name, StringComparison.Ordinal)
            || !old.LiveNames.Contains(test.DeclaringName)
            || !old.MarkedClasses.Contains(test.DeclaringClass.FullName))
        {
            return false;
        }

        List<ClassModel> parts = [.. discovery.Classes.Where(c => !c.IsNonClass
            && string.Equals(c.FullName, test.DeclaringClass.FullName, StringComparison.Ordinal))];
        return !parts.Exists(HasMSTestMarker)
            && !parts.Exists(c => c.IsAbstract)
            && resolver.RunsOn(test).Count == 0;
    }

    private static Framework MSTest => TestAttributes.Frameworks.First(f => string.Equals(f.Name, "mstest", StringComparison.Ordinal));

    private static bool HasMSTestMarker(ClassModel model) =>
        !model.IsNonClass && model.Attributes.Overlaps(MSTest.ClassMarkers);

    private static TestFacts Test(DiscoveredTest test, ClassResolver resolver, Extractors extractors)
    {
        ExtractedAssertions extracted = extractors.Assertions.Extract(test.Declaration, test.Framework);
        ExtractedTimeouts timeouts = extractors.Timeouts.Extract(test.Declaration, test.Framework, extracted);
        ExtractedSkip skip = extractors.Skips.Extract(test.Declaration, test.Framework, extracted);
        ExtractedMocks mocks = extractors.Mocks.Extract(test.Declaration, extracted);

        // §8.1: generic classes are printed closed by runners, with type arguments not read here.
        List<string> concrete = [.. resolver.RunsOn(test)
            .Where(c => !string.Equals(c, test.DeclaringClass.FullName, StringComparison.Ordinal))
            .Where(c => !c.Contains('`', StringComparison.Ordinal))];

        Shape shape = ShapeOf(test.Declaration, test.AttachedComments, DeclarationMap.Of(test.Declaration.SyntaxTree));
        return new TestFacts
        {
            Name = test.DeclaringName,
            ConcreteClasses = concrete,
            Fingerprint = test.Fingerprint,
            Parameterized = test.Parameterized,
            Framework = test.Framework,
            Span = shape.Span,
            Skip = skip.Skip,
            Assertions = [.. extracted.Assertions.Select((a, i) => a with { ValueOrigin = mocks.Origins[i] })],
            HelperCalls = extracted.HelperCalls,
            Timeouts = timeouts.Timeouts,
            Mocks = mocks.Mocks,
            Constructions = mocks.Constructions,
            ClassUnderTest = mocks.ClassUnderTest,
            Suppressions = shape.Suppressions,
            Body = shape.Body,
        };
    }

    // Spec 015 §10.1: name, fingerprint, span, disabled, suppressions and body; nothing else.
    private static TestFacts Disabled(DisabledDeclaration declaration)
    {
        Shape shape = ShapeOf(declaration.Method, declaration.AttachedComments, declaration.Map);
        return new TestFacts
        {
            Name = declaration.Name,
            Fingerprint = declaration.Fingerprint,
            Span = shape.Span,
            Disabled = new DisabledFact { How = declaration.How },
            Suppressions = shape.Suppressions,
            Body = shape.Body,
        };
    }

    // Spec 012 §8.1–§8.3, and Spec 015 §11 for a declaration read out of a comment.
    private static Shape ShapeOf(MethodDeclarationSyntax method, IReadOnlyList<SyntaxTrivia> attachedComments, DeclarationMap map)
    {
        List<SuppressionFact> suppressions = [];
        foreach (SyntaxTrivia comment in attachedComments)
        {
            if (Suppression(comment, map) is { } suppression)
                suppressions.Add(suppression);
        }

        if (BodyNode(method) is { } body)
        {
            foreach (SyntaxTrivia trivia in body.DescendantTrivia())
            {
                if (trivia.SpanStart >= body.SpanStart && trivia.Span.End <= body.Span.End && Suppression(trivia, map) is { } suppression)
                    suppressions.Add(suppression);
            }
        }

        return new Shape(
            DeclarationSpan(method, attachedComments, map),
            suppressions,
            BodyTokens.Of(method) is { } tokens ? new BodyFacts { Hash = BodyHash.Of(tokens), Tokens = tokens } : null);
    }

    // Spec 012 §8.1: the declaration, from its first attached marker or suppression comment. The
    // fingerprint marker reader uses it too, so a search use and a facts test compare (Spec 033 §4.2).
    internal static Span DeclarationSpan(MethodDeclarationSyntax method, IReadOnlyList<SyntaxTrivia> attachedComments, DeclarationMap map)
    {
        int start = method.SpanStart;
        foreach (SyntaxTrivia comment in attachedComments)
        {
            if (FingerprintMarkers.ParseComment(comment.ToString()) is not null || Suppression(comment, map) is not null)
                start = Math.Min(start, comment.SpanStart);
        }

        // §11: a commented-out declaration starts at the `//` of its first line.
        LinePosition from = map.Position(start);
        if (map.CommentColumn(from.Line) is { } column)
            from = new LinePosition(from.Line, column);

        return SpanOf(from, map.Position(method.Span.End));
    }

    private sealed record Shape(Span Span, List<SuppressionFact> Suppressions, BodyFacts? Body);

    private sealed record Extractors(AssertionExtractor Assertions, TimeoutExtractor Timeouts, SkipExtractor Skips, MockExtractor Mocks);

    private static SyntaxNode? BodyNode(MethodDeclarationSyntax method) =>
        (SyntaxNode?)method.Body ?? method.ExpressionBody;

    private static SuppressionFact? Suppression(SyntaxTrivia trivia, DeclarationMap map)
    {
        if (!trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) && !trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia))
            return null;
        if (InlineSuppressions.Parse(trivia.ToString()) is not { } parsed)
            return null;

        return new SuppressionFact
        {
            Rules = parsed.Rules,
            Reason = parsed.Reason,
            Span = SpanOf(map.Position(trivia.SpanStart), map.Position(trivia.Span.End)),
        };
    }

    // Spec 003 §2: 1-based lines and columns, the end exclusive.
    private static Span SpanOf(LinePosition start, LinePosition end) => new()
    {
        Line = start.Line + 1,
        Column = start.Character + 1,
        EndLine = end.Line + 1,
        EndColumn = end.Character + 1,
    };
}
