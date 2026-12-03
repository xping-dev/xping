// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;

namespace Xping.Core.Tests.Facts;

public sealed class FactsJsonTests
{
    // Written by hand in canonical form: reading it and writing it back gives the same bytes.
    private const string Canonical = """
        {
          "factsVersion": 1,
          "files": [
            {
              "path": "tests/fee.test.js",
              "status": "modified",
              "language": "javascript",
              "old": {
                "analysis": "analyzed",
                "tests": [
                  {
                    "name": "fee > refunds",
                    "framework": "jest",
                    "span": {
                      "line": 3,
                      "column": 3,
                      "endLine": 5,
                      "endColumn": 6
                    },
                    "assertions": [
                      {
                        "matcher": "jest:toBe",
                        "level": "exact",
                        "subject": {
                          "root": "total",
                          "aspect": "value"
                        },
                        "expected": {
                          "fingerprint": "42",
                          "literal": true
                        },
                        "span": {
                          "line": 4,
                          "column": 5,
                          "endLine": 4,
                          "endColumn": 29
                        },
                        "text": "expect(total).toBe(42);"
                      }
                    ],
                    "body": {
                      "hash": "0123456789abcdef",
                      "tokens": [
                        "expect",
                        "(",
                        "$",
                        ")"
                      ]
                    }
                  }
                ]
              },
              "new": {
                "analysis": "notAnalyzed",
                "notAnalyzedReason": "parseError"
              },
              "diagnostics": [
                {
                  "code": "XPD008",
                  "severity": "warning",
                  "message": "The new version of tests/fee.test.js was not analyzed (parseError); its tests get no findings."
                }
              ]
            }
          ]
        }

        """;

    [Fact]
    public void FactsRoundTripLosslessly()
    {
        string written = FactsJson.Write(FactsSamples.Full());

        ChangeSetFacts read = FactsJson.Read(written);

        Assert.Equal(written, FactsJson.Write(read));
        TestFacts expected = FactsSamples.FullTest();
        TestFacts test = read.Files[0].Old!.Tests[0];
        Assert.Equal(expected.Span, test.Span);
        Assert.Equal(expected.Skip, test.Skip);
        Assert.Equal(expected.Disabled, test.Disabled);
        Assert.Equal(expected.Assertions[0].Site, test.Assertions[0].Site);
        Assert.Equal(expected.Assertions[0].ValueOrigin, test.Assertions[0].ValueOrigin);
        Assert.Equal(expected.Timeouts[0].Value, test.Timeouts[0].Value);
        Assert.Equal(expected.Body!.Tokens, test.Body!.Tokens);
        Assert.Equal(expected.ClassUnderTest!.From, test.ClassUnderTest!.From);
    }

    [Fact]
    public void AHandWrittenCanonicalDocumentReadsAndWritesBackByteForByte() =>
        Assert.Equal(Canonical.ReplaceLineEndings("\n"), FactsJson.Write(FactsJson.Read(Canonical)));

    [Fact]
    public void AFilesOwnDiagnosticsKeepTheirFileInTheModelButNotInTheJson()
    {
        ChangeSetFacts read = FactsJson.Read(Canonical);

        Assert.Equal("tests/fee.test.js", read.Files[0].Diagnostics[0].File);
        Assert.DoesNotContain("\"file\"", FactsJson.Write(read), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{ "factsVersion": 2 }""")]
    [InlineData("""{ "factsVersion": "1" }""")]
    [InlineData("""{ "files": [] }""")]
    public void AnotherFactsVersionIsRefused(string json)
    {
        NotSupportedException refused = Assert.Throws<NotSupportedException>(() => FactsJson.Read(json));

        Assert.Contains("factsVersion 1", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NullsAndPlaceholdersAreNeverWritten()
    {
        TestFacts bare = new() { Name = "A.B.C", Span = FactsSamples.At(1) };
        ChangeSetFacts facts = FactsSamples.OneTest(bare with
        {
            Assertions = [new AssertionFact { Span = FactsSamples.At(2), Text = "Assert.True(x);", Site = new AssertionSite() }],
        });

        string written = FactsJson.Write(facts);

        Assert.DoesNotContain("null", written, StringComparison.Ordinal);
        Assert.DoesNotContain("false", written, StringComparison.Ordinal);
        Assert.DoesNotContain("[]", written, StringComparison.Ordinal);
        Assert.DoesNotContain("\"\"", written, StringComparison.Ordinal);
        Assert.DoesNotContain("\"site\"", written, StringComparison.Ordinal);
        Assert.DoesNotContain("\"old\"", written, StringComparison.Ordinal);
    }

    [Fact]
    public void BodyTokensOfAnyListTypeAreWritten()
    {
        string[] tokens = ["x", "Assert", ".", "True", "(", "$", ")", ";"];
        IReadOnlyList<string> segment = new ArraySegment<string>(tokens, 1, tokens.Length - 1);
        TestFacts test = new()
        {
            Name = "A.B.C",
            Span = FactsSamples.At(1),
            Body = new BodyFacts { Hash = BodyHash.Of(segment), Tokens = segment },
        };

        TestFacts read = FactsJson.Read(FactsJson.Write(FactsSamples.OneTest(test))).Files[0].New!.Tests[0];

        Assert.Equal(segment, read.Body!.Tokens);
    }

    [Fact]
    public void QuotedSourceIsWrittenRawExceptOutsideTheBmp()
    {
        const string text = "Assert.Equal(\"<é>\", \"🎉\");";
        TestFacts test = new()
        {
            Name = "A.B.C",
            Span = FactsSamples.At(1),
            Assertions = [new AssertionFact { Span = FactsSamples.At(2), Text = text }],
        };

        string written = FactsJson.Write(FactsSamples.OneTest(test));

        // Built from parts: the expected JSON holds a backslash-u escape, which a C# literal would decode.
        const string bs = "\\";
        string emoji = bs + "uD83C" + bs + "uDF89";
        Assert.Contains("Assert.Equal(" + bs + "\"<é>" + bs + "\", " + bs + "\"" + emoji + bs + "\");", written, StringComparison.Ordinal);
        Assert.Equal(text, FactsJson.Read(written).Files[0].New!.Tests[0].Assertions[0].Text);
    }

    [Fact]
    public void ANullReadsAsAbsent()
    {
        const string json = """
            { "factsVersion": 1, "diagnostics": null, "files": [ { "path": "a.cs", "oldPath": null, "status": "added",
              "language": "csharp", "old": null, "new": { "analysis": "analyzed", "tests": [ null,
              { "name": "A.B", "fingerprint": null, "span": { "line": 1, "column": 1, "endLine": 1, "endColumn": 2 } } ] } } ] }
            """;

        ChangeSetFacts read = FactsJson.Read(json);

        FileFacts file = Assert.Single(read.Files);
        Assert.Null(file.OldPath);
        Assert.Null(file.Old);
        Assert.Null(Assert.Single(file.New!.Tests).Fingerprint);
        Assert.Empty(read.Diagnostics);
    }

    [Fact]
    public void ListsWithoutASpanHaveAFixedOrder()
    {
        TestFacts test = FactsSamples.FullTest();
        AssertionFact assertion = test.Assertions[0];
        Diagnostic d1 = DiagnosticCodes.Create(DiagnosticCodes.FileNotAnalyzed, "b", "x.cs", 2);
        Diagnostic d2 = DiagnosticCodes.Create(DiagnosticCodes.FingerprintConflict, "a", "x.cs", 9);
        Diagnostic d3 = DiagnosticCodes.Create(DiagnosticCodes.FileNotAnalyzed, "a", "x.cs", 2);

        ChangeSetFacts Build(bool shuffled) => FactsSamples.OneTest(test with
        {
            ConcreteClasses = shuffled ? ["B", "a", "A"] : ["A", "B", "a"],
            Assertions =
            [
                assertion with
                {
                    Parameters = shuffled
                        ? [Parameter(ParameterRole.UpperBound, 1), Parameter(ParameterRole.Tolerance, 2), Parameter(ParameterRole.Tolerance, 1)]
                        : [Parameter(ParameterRole.Tolerance, 1), Parameter(ParameterRole.Tolerance, 2), Parameter(ParameterRole.UpperBound, 1)],
                },
            ],
            ClassUnderTest = test.ClassUnderTest! with
            {
                From = shuffled
                    ? [ClassUnderTestSignal.ActingCall, ClassUnderTestSignal.Name]
                    : [ClassUnderTestSignal.Name, ClassUnderTestSignal.ActingCall],
            },
            Suppressions = [test.Suppressions[0] with { Rules = shuffled ? ["XP002", "XP001"] : ["XP001", "XP002"] }],
        }) with
        {
            Diagnostics = shuffled ? [d1, d2, d3] : [d3, d1, d2],
        };

        Assert.Equal(FactsJson.Write(Build(shuffled: false)), FactsJson.Write(Build(shuffled: true)));
    }

    [Fact]
    public void ListsWithASpanAreInSourceOrder()
    {
        TestFacts first = new() { Name = "A.Z", Span = FactsSamples.At(1) };
        TestFacts second = new() { Name = "A.B", Span = FactsSamples.At(5) };
        TestFacts sameLine = new() { Name = "A.A", Span = FactsSamples.At(5, column: 9) };
        HelperCall early = new() { Name = "AssertA", Span = FactsSamples.At(2, column: 3) };
        HelperCall late = new() { Name = "AssertB", Span = FactsSamples.At(2, column: 9) };

        ChangeSetFacts facts = FactsSamples.OneTest(first with { HelperCalls = [late, early] }) with { };
        facts = facts with
        {
            Files = [facts.Files[0] with { New = facts.Files[0].New! with { Tests = [second, sameLine, facts.Files[0].New!.Tests[0]] } }],
        };

        ChangeSetFacts read = FactsJson.Read(FactsJson.Write(facts));

        Assert.Equal(["A.Z", "A.A", "A.B"], read.Files[0].New!.Tests.Select(t => t.Name));
        Assert.Equal(["AssertA", "AssertB"], read.Files[0].New!.Tests[0].HelperCalls.Select(h => h.Name));
    }

    [Fact]
    public void TwoTestsWithOneNameOnOneLineAreOrderedBySpanEnd()
    {
        TestFacts longer = new() { Name = "A.M", Span = FactsSamples.At(3, endLine: 7, endColumn: 6) };
        TestFacts shorter = new() { Name = "A.M", Span = FactsSamples.At(3, endLine: 5, endColumn: 6), Fingerprint = "short" };
        ChangeSetFacts facts = FactsSamples.OneTest(longer);
        facts = facts with
        {
            Files = [facts.Files[0] with { New = facts.Files[0].New! with { Tests = [longer, shorter] } }],
        };

        ChangeSetFacts read = FactsJson.Read(FactsJson.Write(facts));

        Assert.Equal([5, 7], read.Files[0].New!.Tests.Select(t => t.Span.EndLine));
    }

    [Fact]
    public void ANotAnalyzedSideHasNoTests()
    {
        SourceFilePair pair = new("a.cs", null, FileChangeStatus.Modified, "csharp", "x", "y");
        FileFacts notAnalyzed = StaticAnalysis.NotAnalyzed(pair, NotAnalyzedReason.TooLarge);

        Assert.Empty(notAnalyzed.Old!.Tests);
        Assert.Empty(notAnalyzed.New!.Tests);
        Assert.Equal(
            ["The old version of a.cs was not analyzed (tooLarge); its tests get no findings.",
             "The new version of a.cs was not analyzed (tooLarge); its tests get no findings."],
            notAnalyzed.Diagnostics.Select(d => d.Message));
        Assert.All(notAnalyzed.Diagnostics, d => Assert.Equal(DiagnosticCodes.FileNotAnalyzed, d.Code));

        FileFacts withTests = notAnalyzed with
        {
            New = notAnalyzed.New with { Tests = [new TestFacts { Name = "A.B", Span = FactsSamples.At(1) }] },
        };
        Assert.Throws<ArgumentException>(() => FactsJson.Write(new ChangeSetFacts { Files = [withTests] }));

        const string json = """
            { "factsVersion": 1, "files": [ { "path": "a.cs", "status": "added", "language": "csharp",
              "new": { "analysis": "notAnalyzed", "notAnalyzedReason": "fileCap",
                "tests": [ { "name": "A.B", "span": { "line": 1, "column": 1, "endLine": 1, "endColumn": 2 } } ] } } ] }
            """;
        Assert.Empty(FactsJson.Read(json).Files[0].New!.Tests);
    }

    [Fact]
    public void AnOpenSetValueSurvivesARoundTrip()
    {
        const string json = """
            { "factsVersion": 1, "files": [ { "path": "main_test.go", "status": "added", "language": "go",
              "new": { "analysis": "notAnalyzed", "notAnalyzedReason": "unsupportedLanguage" } } ] }
            """;

        string written = FactsJson.Write(FactsJson.Read(json));

        Assert.Contains("\"language\": \"go\"", written, StringComparison.Ordinal);
        Assert.Equal("go", FactsJson.Read(written).Files[0].Language);
    }

    [Fact]
    public void AnUnknownClosedEnumValueReadsAsAbsent()
    {
        const string json = """
            { "factsVersion": 1, "files": [
              { "path": "gone.cs", "status": "vanished", "language": "csharp" },
              { "path": "a.cs", "status": "added", "language": "csharp",
                "new": { "analysis": "analyzed", "tests": [ { "name": "A.B",
                  "span": { "line": 1, "column": 1, "endLine": 9, "endColumn": 2 },
                  "disabled": { "how": "deleted" },
                  "skip": { "how": "quarantine", "span": { "line": 1, "column": 1, "endLine": 1, "endColumn": 2 } },
                  "assertions": [ { "level": "superExact", "subject": { "root": "fee", "aspect": "shape" },
                    "parameters": [ { "role": "epsilon", "value": 1 }, { "role": "tolerance", "value": 2 } ],
                    "valueOrigin": { "kind": "database" },
                    "span": { "line": 2, "column": 1, "endLine": 2, "endColumn": 2 }, "text": "x" } ],
                  "timeouts": [ { "source": "frameworkAttribute", "value": { "kind": "adaptive", "ms": 5 },
                    "span": { "line": 3, "column": 1, "endLine": 3, "endColumn": 2 }, "text": "t" } ],
                  "constructions": [ { "type": "Fee", "via": "reflection", "span": { "line": 4, "column": 1, "endLine": 4, "endColumn": 2 } } ],
                  "classUnderTest": { "type": "Fee", "confidence": "certain" }
                } ] },
                "old": { "analysis": "partial" },
                "diagnostics": [ { "code": "XPD999", "severity": "fatal", "message": "m" } ] } ] }
            """;

        ChangeSetFacts read = FactsJson.Read(json);

        FileFacts file = Assert.Single(read.Files);
        Assert.Equal(SideAnalysis.NotAnalyzed, file.Old!.Analysis);
        Assert.Empty(file.Diagnostics);
        TestFacts test = Assert.Single(file.New!.Tests);
        Assert.NotNull(test.Disabled);
        Assert.Null(test.Disabled.How);
        Assert.Null(test.Skip!.How);
        AssertionFact assertion = Assert.Single(test.Assertions);
        Assert.Null(assertion.Level);
        Assert.Equal("fee", assertion.Subject!.Root);
        Assert.Null(assertion.Subject.Aspect);
        Assert.Equal(ParameterRole.Tolerance, Assert.Single(assertion.Parameters).Role);
        Assert.Null(assertion.ValueOrigin);
        TimeoutFact timeout = Assert.Single(test.Timeouts);
        Assert.Equal(TimeoutValueKind.Unresolved, timeout.Value.Kind);
        Assert.Null(timeout.Value.Ms);
        Assert.Empty(test.Constructions);
        Assert.Null(test.ClassUnderTest);
    }

    [Fact]
    public void AMissingRequiredPropertyIsRefused() =>
        Assert.ThrowsAny<JsonException>(() => FactsJson.Read("""{ "factsVersion": 1, "files": [ { "path": "a.cs", "status": "added" } ] }"""));

    [Theory]
    [InlineData("""{ "message": "x" }""")]
    [InlineData("""{ "code": "XPD008", "message": "x" }""")]
    [InlineData("""{ "code": "XPD008", "severity": "warning" }""")]
    [InlineData("""{ "code": null, "severity": "warning", "message": "x" }""")]
    public void ADiagnosticMissingARequiredPropertyIsRefused(string diagnostic) =>
        Assert.ThrowsAny<JsonException>(() => FactsJson.Read($$"""{ "factsVersion": 1, "diagnostics": [ {{diagnostic}} ] }"""));

    [Fact]
    public void ADiagnosticWithoutFileOrLineIsRead()
    {
        ChangeSetFacts facts = FactsJson.Read("""{ "factsVersion": 1, "diagnostics": [ { "code": "XPD008", "severity": "warning", "message": "x" } ] }""");

        Assert.Equal(new Diagnostic("XPD008", DiagnosticSeverity.Warning, "x"), Assert.Single(facts.Diagnostics));
    }

    [Fact]
    public void CancellationStopsTheRunInsteadOfFailingAFile()
    {
        SourceFilePair pair = new("a.cs", null, FileChangeStatus.Modified, "csharp", "x", "y");
        using CancellationTokenSource run = new();
        run.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            StaticAnalysis.Run(new ThrowingAnalyzer(new OperationCanceledException(run.Token)), pair, run.Token));

        FileFacts failed = StaticAnalysis.Run(new ThrowingAnalyzer(new InvalidOperationException("bug")), pair, CancellationToken.None);
        Assert.Equal(NotAnalyzedReason.AnalyzerFailed, failed.New!.NotAnalyzedReason);
        Assert.Equal(2, failed.Diagnostics.Count);

        // Cancellation that isn't the run's own is a failed file, not a stopped run.
        FileFacts timedOut = StaticAnalysis.Run(new ThrowingAnalyzer(new OperationCanceledException()), pair, CancellationToken.None);
        Assert.Equal(NotAnalyzedReason.AnalyzerFailed, timedOut.Old!.NotAnalyzedReason);
    }

    private static NumericParameter Parameter(ParameterRole role, double value) => new() { Role = role, Value = value };

    private sealed class ThrowingAnalyzer(Exception exception) : IStaticAnalyzer
    {
        public IReadOnlyList<string> Languages { get; } = ["csharp"];

        public FileFacts Analyze(SourceFilePair file, CancellationToken cancellationToken) => throw exception;
    }
}
