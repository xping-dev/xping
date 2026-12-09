// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using Xping.Core.Facts;
using Xping.Testing;

namespace Xping.Analyzers.CSharp.Tests;

/// <summary>
/// The C# sides of <c>samples/facts/</c>, for the fields Spec 012 owns (§11.3) and the fields
/// Spec 013 owns (§14.2), the timeouts Spec 014 owns (§12.2) and the skips Spec 015 owns (§12).
/// </summary>
public sealed class FactsFixtureTests
{
    private static readonly string Root = RepositoryPaths.Combine("samples", "facts");

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    // The JSON form requires a test span; the assertion part doesn't compare it.
    private static readonly Span NoSpan = new() { Line = 1, Column = 1, EndLine = 1, EndColumn = 1 };

    // Spec 012 §11.3.
    private static readonly Part IdentityPart = new(
        "identity",
        Identity,
        IdentityFields,
        (want, actual) => want with
        {
            Name = actual.Name,
            ConcreteClasses = actual.ConcreteClasses,
            Fingerprint = actual.Fingerprint,
            Parameterized = actual.Parameterized,
            Framework = actual.Framework,
            Span = actual.Span,
            Suppressions = actual.Suppressions,
            Body = actual.Body,
        });

    // Spec 013 §14.2. valueOrigin is Spec 016's and expected.resolved Spec 014's: neither compared nor replaced.
    private static readonly Part AssertionPart = new(
        "assertions",
        AssertionsOf,
        AssertionFields,
        (want, actual) => want with
        {
            Assertions = [.. actual.Assertions.Select((a, i) => want.Assertions.Count == actual.Assertions.Count
                ? WithResolved(a, want.Assertions[i].Expected?.Resolved) with { ValueOrigin = want.Assertions[i].ValueOrigin }
                : a)],
            HelperCalls = actual.HelperCalls,
        });

    // Spec 014 §12.2.
    private static readonly Part TimeoutPart = new(
        "timeouts",
        TimeoutsOf,
        TimeoutFields,
        (want, actual) => want with { Timeouts = actual.Timeouts });

    // Spec 014 §13.
    private static readonly Part ResolvedPart = new(
        "resolved",
        ResolvedOf,
        (want, actual) => ["expected.resolved"],
        (want, actual) => want with
        {
            Assertions = [.. want.Assertions.Select((a, i) => i < actual.Assertions.Count ? WithResolved(a, actual.Assertions[i].Expected?.Resolved) : a)],
        });

    // Spec 015 §12: the skip of every live test, and every field of every disabled test.
    private static readonly Part SkipPart = new(
        "skips",
        t => t.Disabled is null ? SkipOf(t) : AsJson(t),
        (want, actual) => want.Disabled is null && actual.Disabled is null ? ["skip"] : ["disabled test"],
        (want, actual) => want.Disabled is null && actual.Disabled is null ? want with { Skip = actual.Skip } : actual,
        Disabled: true);

    // Spec 016 §11.2: mocks, constructions, the guess, and each assertion's valueOrigin.
    private static readonly Part MockPart = new(
        "mocks",
        MocksOf,
        MockFields,
        (want, actual) => want with
        {
            Assertions = [.. want.Assertions.Select((a, i) => i < actual.Assertions.Count ? a with { ValueOrigin = actual.Assertions[i].ValueOrigin } : a)],
            Mocks = actual.Mocks,
            Constructions = actual.Constructions,
            ClassUnderTest = actual.ClassUnderTest,
        });

    public static TheoryData<string> Fixtures { get; } =
    [
        .. Directory.GetDirectories(Root)
            .Where(d => File.Exists(Path.Combine(d, "facts.json")))
            .Select(d => Path.GetFileName(d))
            .Order(StringComparer.Ordinal),
    ];

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void TheAnalyzerReproducesTheIdentityPartOfEveryFactsFixture(string fixture) => Check(fixture, IdentityPart);

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void TheAnalyzerReproducesTheAssertionPartOfEveryFactsFixture(string fixture) => Check(fixture, AssertionPart);

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void TheAnalyzerReproducesTheTimeoutPartOfEveryFactsFixture(string fixture) => Check(fixture, TimeoutPart);

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void TheAnalyzerReproducesTheResolvedValuesOfEveryFactsFixture(string fixture) => Check(fixture, ResolvedPart);

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void TheAnalyzerReproducesTheSkipAndDisabledPartOfEveryFactsFixture(string fixture) => Check(fixture, SkipPart);

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void TheAnalyzerReproducesTheMockPartOfEveryFactsFixture(string fixture) => Check(fixture, MockPart);

    // Spec 016 §11.2's acceptance case.
    [Fact]
    public void TheProblem2FixtureTracesFeeToTheMockSetup()
    {
        FileFacts file = Assert.Single(FactsJson.Read(File.ReadAllText(Path.Combine(Root, "problem2-hollowed", "facts.json"))).Files);
        FileFacts analyzed = new CSharpTestAnalyzer().Analyze(
            new SourceFilePair(
                file.Path,
                null,
                FileChangeStatus.Modified,
                "csharp",
                File.ReadAllText(Path.Combine(Root, "problem2-hollowed", "old.cs")),
                File.ReadAllText(Path.Combine(Root, "problem2-hollowed", "new.cs"))),
            TestContext.Current.CancellationToken);

        TestFacts before = analyzed.Old!.Tests[0];
        ConstructionFact construction = Assert.Single(before.Constructions);
        Assert.Equal("FeeCalculator", construction.Type);
        Assert.True(construction.ActedOn);
        Assert.All(before.Assertions, a => Assert.Equal(ValueOriginKind.RealCall, a.ValueOrigin?.Kind));

        TestFacts after = analyzed.New!.Tests[0];
        MockFact mock = Assert.Single(after.Mocks);
        Assert.Equal(("calculator", "IFeeCalculator"), (mock.Variable, mock.Type));
        Assert.Equal("42.5", Assert.Single(mock.Setups).Returns?.Fingerprint);
        AssertionFact fee = Assert.Single(after.Assertions);
        Assert.Equal(new ValueOrigin { Kind = ValueOriginKind.MockReturn, Mock = "calculator" }, fee.ValueOrigin);
    }

    private static void Check(string fixture, Part part)
    {
        ChangeSetFacts facts = FactsJson.Read(File.ReadAllText(Path.Combine(Root, fixture, "facts.json")));
        List<string> differences = [];

        List<FileFacts> corrected = [];
        foreach (FileFacts file in facts.Files)
        {
            if (file.Language != "csharp")
            {
                corrected.Add(file);
                continue;
            }

            // The pair as a change set holds it: attributeRemoved reads the old side (Spec 015 §10.4).
            string? oldText = file.Old is null ? null : Source(fixture, facts, file, "old");
            string? newText = file.New is null ? null : Source(fixture, facts, file, "new");
            if (oldText is null && newText is null)
            {
                corrected.Add(file);
                continue;
            }

            FileFacts analyzed = new CSharpTestAnalyzer().Analyze(
                new SourceFilePair(file.Path, file.OldPath, StatusOf(file, oldText, newText), "csharp", oldText, newText),
                TestContext.Current.CancellationToken);
            corrected.Add(file with
            {
                Old = Compare(file, "old", file.Old, oldText is null ? null : analyzed.Old, part, differences),
                New = Compare(file, "new", file.New, newText is null ? null : analyzed.New, part, differences),
            });
        }

        if (differences.Count > 0)
        {
            // artifacts/ is ignored by git: review the file, then copy it over facts.json.
            string written = RepositoryPaths.Combine("artifacts", "facts", part.Name, fixture + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(written)!);
            File.WriteAllText(written, FactsJson.Write(facts with { Files = corrected }));
            Assert.Fail($"{fixture}: the analyzer differs from facts.json; the analyzer's fields written to {written}.\n" + string.Join("\n", differences));
        }
    }

    // The side with the analyzer's fields in place of the fixture's, where its tests line up.
    private static FactsSide? Compare(FileFacts file, string side, FactsSide? expected, FactsSide? actual, Part part, List<string> differences)
    {
        if (expected is null || actual is null)
            return expected;

        string where = $"{file.Path} ({side})";
        if (actual.Analysis != expected.Analysis || actual.NotAnalyzedReason != expected.NotAnalyzedReason)
        {
            differences.Add($"{where}: {actual.Analysis}/{actual.NotAnalyzedReason}, expected {expected.Analysis}/{expected.NotAnalyzedReason}");
            return expected;
        }

        // Disabled tests are Spec 015's: only its part compares them.
        List<TestFacts> want = [.. expected.Tests.Where(t => part.Disabled || t.Disabled is null)];
        List<TestFacts> got = [.. actual.Tests.Where(t => part.Disabled || t.Disabled is null)];
        if (!want.Select(Label).SequenceEqual(got.Select(Label)))
        {
            differences.Add($"{where}: tests [{string.Join(", ", got.Select(Label))}], expected [{string.Join(", ", want.Select(Label))}]");
            return part.Disabled ? expected with { Tests = actual.Tests } : expected;
        }

        Dictionary<TestFacts, TestFacts> merged = new(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < want.Count; i++)
        {
            string expectedJson = part.Json(want[i]);
            string actualJson = part.Json(got[i]);
            if (!string.Equals(expectedJson, actualJson, StringComparison.Ordinal))
            {
                differences.Add($"{where}: {want[i].Name}: {string.Join(", ", part.Fields(want[i], got[i]))}");
                merged[want[i]] = part.Take(want[i], got[i]);
            }
        }

        return expected with { Tests = [.. expected.Tests.Select(t => merged.GetValueOrDefault(t, t))] };
    }

    private static string Label(TestFacts test) => test.Disabled is null ? test.Name : $"{test.Name} (disabled)";

    private static IEnumerable<string> IdentityFields(TestFacts expected, TestFacts actual)
    {
        if (!expected.ConcreteClasses.SequenceEqual(actual.ConcreteClasses))
            yield return "concreteClasses";
        if (expected.Fingerprint != actual.Fingerprint)
            yield return "fingerprint";
        if (expected.Parameterized != actual.Parameterized)
            yield return "parameterized";
        if (expected.Framework != actual.Framework)
            yield return "framework";
        if (expected.Span != actual.Span)
            yield return "span";
        if (!expected.Suppressions.Select(Json).SequenceEqual(actual.Suppressions.Select(Json)))
            yield return "suppressions";
        if (expected.Body?.Hash != actual.Body?.Hash || !(expected.Body?.Tokens ?? []).SequenceEqual(actual.Body?.Tokens ?? []))
            yield return "body";
    }

    private static IEnumerable<string> AssertionFields(TestFacts expected, TestFacts actual)
    {
        if (!expected.Assertions.Select(a => Json(Spec013Fields(a))).SequenceEqual(actual.Assertions.Select(a => Json(Spec013Fields(a)))))
            yield return "assertions";
        if (!expected.HelperCalls.Select(Json).SequenceEqual(actual.HelperCalls.Select(Json)))
            yield return "helperCalls";
    }

    private static IEnumerable<string> TimeoutFields(TestFacts expected, TestFacts actual)
    {
        if (!expected.Timeouts.Select(Json).SequenceEqual(actual.Timeouts.Select(Json)))
            yield return "timeouts";
    }

    private static IEnumerable<string> MockFields(TestFacts expected, TestFacts actual)
    {
        if (!expected.Assertions.Select(a => Json(a.ValueOrigin)).SequenceEqual(actual.Assertions.Select(a => Json(a.ValueOrigin))))
            yield return "valueOrigin";
        if (!expected.Mocks.Select(Json).SequenceEqual(actual.Mocks.Select(Json)))
            yield return "mocks";
        if (!expected.Constructions.Select(Json).SequenceEqual(actual.Constructions.Select(Json)))
            yield return "constructions";
        if (Json(expected.ClassUnderTest) != Json(actual.ClassUnderTest))
            yield return "classUnderTest";
    }

    // The fields Spec 016 owns: each assertion only by its valueOrigin.
    private static string MocksOf(TestFacts test) => AsJson(new TestFacts
    {
        Name = test.Name,
        Span = NoSpan,
        Assertions = [.. test.Assertions.Select(a => new AssertionFact { ValueOrigin = a.ValueOrigin, Span = NoSpan, Text = "" })],
        Mocks = test.Mocks,
        Constructions = test.Constructions,
        ClassUnderTest = test.ClassUnderTest,
    });

    private static string Json<T>(T value) => JsonSerializer.Serialize(value);

    // The fields Spec 012 owns, written through the facts JSON form so a difference reads as JSON.
    private static string Identity(TestFacts test) => AsJson(new TestFacts
    {
        Name = test.Name,
        ConcreteClasses = test.ConcreteClasses,
        Fingerprint = test.Fingerprint,
        Parameterized = test.Parameterized,
        Framework = test.Framework,
        Span = test.Span,
        Suppressions = test.Suppressions,
        Body = test.Body,
    });

    // The fields Spec 013 owns, without valueOrigin (Spec 016's) and expected.resolved (Spec 014's).
    private static string AssertionsOf(TestFacts test) => AsJson(new TestFacts
    {
        Name = test.Name,
        Span = NoSpan,
        Assertions = [.. test.Assertions.Select(Spec013Fields)],
        HelperCalls = test.HelperCalls,
    });

    private static AssertionFact Spec013Fields(AssertionFact assertion) =>
        WithResolved(assertion, null) with { ValueOrigin = null };

    private static AssertionFact WithResolved(AssertionFact assertion, string? resolved) =>
        assertion.Expected is { } expected ? assertion with { Expected = expected with { Resolved = resolved } } : assertion;

    // Spec 014 §8.5: each assertion only by its expected value and what it resolves to.
    private static string ResolvedOf(TestFacts test) => AsJson(new TestFacts
    {
        Name = test.Name,
        Span = NoSpan,
        Assertions = [.. test.Assertions.Select(a => new AssertionFact { Expected = a.Expected, Span = NoSpan, Text = "" })],
    });

    // The field Spec 014 owns.
    private static string TimeoutsOf(TestFacts test) => AsJson(new TestFacts
    {
        Name = test.Name,
        Span = NoSpan,
        Timeouts = test.Timeouts,
    });

    // The field Spec 015 owns on a live test.
    private static string SkipOf(TestFacts test) => AsJson(new TestFacts
    {
        Name = test.Name,
        Span = NoSpan,
        Skip = test.Skip,
    });

    private static string AsJson(TestFacts test)
    {
        ChangeSetFacts wrapper = new()
        {
            Files =
            [
                new FileFacts
                {
                    Path = "x.cs",
                    Status = FileChangeStatus.Added,
                    Language = "csharp",
                    New = new FactsSide { Analysis = SideAnalysis.Analyzed, Tests = [test] },
                },
            ],
        };

        JsonNode json = JsonNode.Parse(FactsJson.Write(wrapper))!;
        return json["files"]![0]!["new"]!["tests"]![0]!.ToJsonString(Indented);
    }

    // As Xping.Core.Tests' FactsFixtures: old.<ext>/new.<ext>, in a subfolder per file when the
    // fixture has several.
    // The text of one side, or null when the fixture has no source for it.
    private static string? Source(string fixture, ChangeSetFacts facts, FileFacts file, string side)
    {
        string folder = Path.Combine(Root, fixture);
        if (facts.Files.Count > 1)
            folder = Path.Combine(folder, Path.GetFileNameWithoutExtension(file.Path));

        string path = Path.Combine(folder, side + Path.GetExtension(side == "old" ? file.OldPath ?? file.Path : file.Path));
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }

    private static FileChangeStatus StatusOf(FileFacts file, string? oldText, string? newText) =>
        oldText is null ? FileChangeStatus.Added
        : newText is null ? FileChangeStatus.Deleted
        : file.Status;

    // The fields one spec owns: their JSON to compare, which of them differ, and the expected
    // test with the analyzer's values for them. Disabled: whether the part compares disabled tests.
    private sealed record Part(
        string Name,
        Func<TestFacts, string> Json,
        Func<TestFacts, TestFacts, IEnumerable<string>> Fields,
        Func<TestFacts, TestFacts, TestFacts> Take,
        bool Disabled = false);
}
