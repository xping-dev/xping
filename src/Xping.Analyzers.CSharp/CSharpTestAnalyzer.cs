// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Analyzers.CSharp.Assertions;
using Xping.Analyzers.CSharp.Timeouts;
using Xping.Core.Facts;
using Xping.Session.Identity;
using Diagnostic = Xping.Core.Diagnostics.Diagnostic;
using Span = Xping.Core.Facts.Span;

namespace Xping.Analyzers.CSharp;

/// <summary>Reads static facts about C# tests from source (Spec 012 §8).</summary>
/// <remarks>
/// TODO(spec): Specs 015–016 — mocks, constructions, the class under test, skips and disabled
/// tests; Spec 014 phase 2 — elapsed, completion and polling timeouts and helpers' timeouts. This
/// fills identity, span, body, suppressions, assertions and helper calls (Spec 013), and timeouts
/// (Spec 014).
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
        FactsSide? old = file.Status == FileChangeStatus.Added
            ? null
            : Side(file, file.OldPath ?? file.Path, file.OldText, "old", diagnostics, cancellationToken);
        FactsSide? @new = file.Status == FileChangeStatus.Deleted
            ? null
            : Side(file, file.Path, file.NewText, "new", diagnostics, cancellationToken);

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
        List<Diagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        // StaticAnalysis.Run hands over only sides with text; a null text here is a caller's bug.
        ArgumentNullException.ThrowIfNull(text, side == "old" ? nameof(file.OldText) : nameof(file.NewText));

        FileDiscovery discovery = CSharpTestDiscovery.Discover(path, text, cancellationToken);
        if (!discovery.Parsed)
        {
            diagnostics.Add(StaticAnalysis.FileNotAnalyzed(file.Path, side, NotAnalyzedReason.ParseError));
            return new FactsSide { Analysis = SideAnalysis.NotAnalyzed, NotAnalyzedReason = NotAnalyzedReason.ParseError };
        }

        // §6.4: the old side's problems are not this change's.
        if (side == "new")
            diagnostics.AddRange(discovery.Diagnostics.Select(d => d with { File = file.Path }));

        ClassResolver resolver = new(discovery.Classes, nearOnly: true);

        // Spec 013 §3, Spec 014 §3: a test's assertions, helpers and timeouts come from the tree the
        // test is read from.
        Dictionary<SyntaxTree, (AssertionExtractor, TimeoutExtractor)> extractors = [];
        (AssertionExtractor, TimeoutExtractor) ExtractorsFor(SyntaxTree tree)
        {
            if (!extractors.TryGetValue(tree, out (AssertionExtractor, TimeoutExtractor) pair))
            {
                AssertionFile assertionFile = new(tree, discovery.Classes, resolver);
                pair = (new AssertionExtractor(assertionFile, AssertionTables.All), new TimeoutExtractor(assertionFile, TimeoutPatterns.Default));
                extractors[tree] = pair;
            }

            return pair;
        }

        List<TestFacts> tests = [.. discovery.Tests
            .Select(t => Test(t, resolver, ExtractorsFor(t.Declaration.SyntaxTree)))
            .OrderBy(t => t.Span.Line)
            .ThenBy(t => t.Name, StringComparer.Ordinal)
            .ThenBy(t => t.Span.EndLine)
            .ThenBy(t => t.Span.EndColumn)];

        return new FactsSide { Analysis = SideAnalysis.Analyzed, Tests = tests };
    }

    private static TestFacts Test(DiscoveredTest test, ClassResolver resolver, (AssertionExtractor Assertions, TimeoutExtractor Timeouts) extractors)
    {
        ExtractedAssertions extracted = extractors.Assertions.Extract(test.Declaration, test.Framework);
        ExtractedTimeouts timeouts = extractors.Timeouts.Extract(test.Declaration, test.Framework);

        MethodDeclarationSyntax method = test.Declaration;
        SyntaxTree tree = method.SyntaxTree;

        // §8.1: generic classes are printed closed by runners, with type arguments not read here.
        List<string> concrete = [.. resolver.RunsOn(test)
            .Where(c => !string.Equals(c, test.DeclaringClass.FullName, StringComparison.Ordinal))
            .Where(c => !c.Contains('`', StringComparison.Ordinal))];

        List<SuppressionFact> suppressions = [];
        int start = method.SpanStart;
        foreach (SyntaxTrivia comment in test.AttachedComments)
        {
            bool marker = FingerprintMarkers.ParseComment(comment.ToString()) is not null;
            if (Suppression(comment) is { } suppression)
            {
                suppressions.Add(suppression);
                marker = true;
            }

            if (marker)
                start = Math.Min(start, comment.SpanStart);
        }

        if (BodyNode(method) is { } body)
        {
            foreach (SyntaxTrivia trivia in body.DescendantTrivia())
            {
                if (trivia.SpanStart >= body.SpanStart && trivia.Span.End <= body.Span.End && Suppression(trivia) is { } suppression)
                    suppressions.Add(suppression);
            }
        }

        return new TestFacts
        {
            Name = test.DeclaringName,
            ConcreteClasses = concrete,
            Fingerprint = test.Fingerprint,
            Parameterized = test.Parameterized,
            Framework = test.Framework,
            Span = SpanOf(tree, TextSpanFrom(start, method.Span.End)),
            Assertions = extracted.Assertions,
            HelperCalls = extracted.HelperCalls,
            Timeouts = timeouts.Timeouts,
            Suppressions = suppressions,
            Body = BodyTokens.Of(method) is { } tokens ? new BodyFacts { Hash = BodyHash.Of(tokens), Tokens = tokens } : null,
        };
    }

    private static SyntaxNode? BodyNode(MethodDeclarationSyntax method) =>
        (SyntaxNode?)method.Body ?? method.ExpressionBody;

    private static SuppressionFact? Suppression(SyntaxTrivia trivia)
    {
        if (!trivia.IsKind(SyntaxKind.SingleLineCommentTrivia) && !trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia))
            return null;
        if (InlineSuppressions.Parse(trivia.ToString()) is not { } parsed)
            return null;

        return new SuppressionFact
        {
            Rules = parsed.Rules,
            Reason = parsed.Reason,
            Span = SpanOf(trivia.SyntaxTree!, trivia.Span),
        };
    }

    private static Microsoft.CodeAnalysis.Text.TextSpan TextSpanFrom(int start, int end) =>
        Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(start, end);

    // Spec 003 §2: 1-based lines and columns, the end exclusive.
    private static Span SpanOf(SyntaxTree tree, Microsoft.CodeAnalysis.Text.TextSpan span)
    {
        FileLinePositionSpan lines = tree.GetLineSpan(span);
        return new Span
        {
            Line = lines.StartLinePosition.Line + 1,
            Column = lines.StartLinePosition.Character + 1,
            EndLine = lines.EndLinePosition.Line + 1,
            EndColumn = lines.EndLinePosition.Character + 1,
        };
    }
}
