// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Testing;

namespace Xping.Analyzers.CSharp.Tests;

// Spec 033 §4.2.
public sealed class CSharpFingerprintMarkerReaderTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly CSharpFingerprintMarkerReader Reader = new();

    [Fact]
    public void TheReaderListsEveryRawMarkerValue()
    {
        string path = RepositoryPaths.Combine("samples", "discovery", "marker-conflicts", "ConflictTests.cs");
        IReadOnlyList<MarkedTest> tests = Reader.Read(new SourceFile("ConflictTests.cs", File.ReadAllText(path).ReplaceLineEndings("\n")), Token);

        Dictionary<string, MarkedTest> byMethod = tests.ToDictionary(t => t.Name[(t.Name.LastIndexOf('.') + 1)..], StringComparer.Ordinal);
        Assert.Equal(["fp-comment", "fp-native"], byMethod["NativeAndCommentDisagree"].Values);
        Assert.Equal("fp-native", byMethod["NativeAndCommentDisagree"].Fingerprint);
        Assert.Equal(["fp-one", "fp-two"], byMethod["TwoCommentsDisagree"].Values);
        Assert.Null(byMethod["TwoCommentsDisagree"].Fingerprint);
        Assert.Equal(["fp-a", "fp-b"], byMethod["TwoNativesDisagree"].Values);
        Assert.Equal(["fp-comment"], byMethod["NonLiteralNextToAComment"].Values);
        Assert.Null(byMethod["NonLiteralNextToAComment"].Fingerprint);
        Assert.Equal(["fp-literal"], byMethod["NonLiteralNextToALiteral"].Values);
        Assert.Equal(["fp-same"], byMethod["SameValueInBoth"].Values);
        Assert.Equal(["fp-same-comment"], byMethod["SameCommentTwice"].Values);
    }

    [Fact]
    public void AFileThatDoesNotParseHasNoTests()
    {
        Assert.Empty(Reader.Read(new SourceFile("tests/BrokenTests.cs", "public class BrokenTests { [Fact] public void A( }"), Token));
    }

    // Every live test of every discovery fixture: the reader's name, span and fingerprint are the facts'.
    [Fact]
    public void TheReaderMatchesTheFactsNameAndSpan()
    {
        CSharpTestAnalyzer analyzer = new();
        int compared = 0;
        foreach (string file in Directory.EnumerateFiles(RepositoryPaths.Combine("samples", "discovery"), "*.cs", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            string text = File.ReadAllText(file).ReplaceLineEndings("\n");
            FileFacts facts = analyzer.Analyze(new SourceFilePair(file, null, FileChangeStatus.Added, "csharp", null, text), Token);
            string[] expected = [.. (facts.New?.Tests ?? []).Where(t => t.Disabled is null).Select(t => $"{t.Name} {t.Span} {t.Fingerprint}")];

            string[] actual = [.. Reader.Read(new SourceFile(file, text), Token)
                .OrderBy(t => t.Span.Line)
                .ThenBy(t => t.Name, StringComparer.Ordinal)
                .ThenBy(t => t.Span.EndLine)
                .ThenBy(t => t.Span.EndColumn)
                .Select(t => $"{t.Name} {t.Span} {t.Fingerprint}")];

            Assert.Equal(expected, actual);
            compared += actual.Length;
        }

        Assert.True(compared > 20, $"Only {compared} tests compared.");
    }
}
