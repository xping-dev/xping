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

    // Spec 013 §14.2. valueOrigin is Spec 016's: neither compared nor replaced.
    private static readonly Part AssertionPart = new(
        "assertions",
        AssertionsOf,
        AssertionFields,
        (want, actual) => want with
        {
            Assertions = [.. actual.Assertions.Select((a, i) => want.Assertions.Count == actual.Assertions.Count
                ? a with { ValueOrigin = want.Assertions[i].ValueOrigin }
                : a)],
            HelperCalls = actual.HelperCalls,
        });

    // Spec 014 §12.2.
    private static readonly Part TimeoutPart = new(
        "timeouts",
        TimeoutsOf,
        TimeoutFields,
        (want, actual) => want with { Timeouts = actual.Timeouts });

    // Spec 015 §12, for live tests. TODO(spec): Spec 015 phase 2 — every field of every disabled test.
    private static readonly Part SkipPart = new(
        "skips",
        SkipOf,
        (want, actual) => Json(want.Skip) == Json(actual.Skip) ? [] : ["skip"],
        (want, actual) => want with { Skip = actual.Skip });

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
    public void TheAnalyzerReproducesTheSkipAndDisabledPartOfEveryFactsFixture(string fixture) => Check(fixture, SkipPart);

    private static void Check(string fixture, Part part)
    {
        ChangeSetFacts facts = FactsJson.Read(File.ReadAllText(Path.Combine(Root, fixture, "facts.json")));
        List<string> differences = [];

        List<FileFacts> corrected = [];
        foreach (FileFacts file in facts.Files)
        {
            corrected.Add(file.Language != "csharp" ? file : file with
            {
                Old = Compare(fixture, facts, file, "old", file.Old, part, differences),
                New = Compare(fixture, facts, file, "new", file.New, part, differences),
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
    private static FactsSide? Compare(string fixture, ChangeSetFacts facts, FileFacts file, string side, FactsSide? expected, Part part, List<string> differences)
    {
        if (expected is null)
            return null;

        string source = SourcePath(fixture, facts, file, side);
        if (!File.Exists(source))
            return expected;

        string text = File.ReadAllText(source);
        SourceFilePair pair = side == "old"
            ? new SourceFilePair(file.OldPath ?? file.Path, null, FileChangeStatus.Deleted, "csharp", text, null)
            : new SourceFilePair(file.Path, null, FileChangeStatus.Added, "csharp", null, text);
        FileFacts analyzed = new CSharpTestAnalyzer().Analyze(pair, TestContext.Current.CancellationToken);
        FactsSide actual = (side == "old" ? analyzed.Old : analyzed.New)!;

        string where = $"{file.Path} ({side})";
        if (actual.Analysis != expected.Analysis || actual.NotAnalyzedReason != expected.NotAnalyzedReason)
        {
            differences.Add($"{where}: {actual.Analysis}/{actual.NotAnalyzedReason}, expected {expected.Analysis}/{expected.NotAnalyzedReason}");
            return expected;
        }

        // Disabled tests are Spec 015's.
        List<TestFacts> want = [.. expected.Tests.Where(t => t.Disabled is null)];
        if (!want.Select(t => t.Name).SequenceEqual(actual.Tests.Select(t => t.Name)))
        {
            differences.Add($"{where}: tests [{string.Join(", ", actual.Tests.Select(t => t.Name))}], expected [{string.Join(", ", want.Select(t => t.Name))}]");
            return expected;
        }

        Dictionary<TestFacts, TestFacts> merged = new(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < want.Count; i++)
        {
            string expectedJson = part.Json(want[i]);
            string actualJson = part.Json(actual.Tests[i]);
            if (!string.Equals(expectedJson, actualJson, StringComparison.Ordinal))
            {
                differences.Add($"{where}: {want[i].Name}: {string.Join(", ", part.Fields(want[i], actual.Tests[i]))}");
                merged[want[i]] = part.Take(want[i], actual.Tests[i]);
            }
        }

        return expected with { Tests = [.. expected.Tests.Select(t => merged.GetValueOrDefault(t, t))] };
    }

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
        if (!expected.Assertions.Select(a => Json(a with { ValueOrigin = null })).SequenceEqual(actual.Assertions.Select(a => Json(a with { ValueOrigin = null }))))
            yield return "assertions";
        if (!expected.HelperCalls.Select(Json).SequenceEqual(actual.HelperCalls.Select(Json)))
            yield return "helperCalls";
    }

    private static IEnumerable<string> TimeoutFields(TestFacts expected, TestFacts actual)
    {
        if (!expected.Timeouts.Select(Json).SequenceEqual(actual.Timeouts.Select(Json)))
            yield return "timeouts";
    }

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

    // The fields Spec 013 owns, without valueOrigin (Spec 016's). The model has no
    // expected.resolved yet (Spec 014's), so there is nothing else to leave out.
    private static string AssertionsOf(TestFacts test) => AsJson(new TestFacts
    {
        Name = test.Name,
        Span = NoSpan,
        Assertions = [.. test.Assertions.Select(a => a with { ValueOrigin = null })],
        HelperCalls = test.HelperCalls,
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
    private static string SourcePath(string fixture, ChangeSetFacts facts, FileFacts file, string side)
    {
        string folder = Path.Combine(Root, fixture);
        if (facts.Files.Count > 1)
            folder = Path.Combine(folder, Path.GetFileNameWithoutExtension(file.Path));

        string path = side == "old" ? file.OldPath ?? file.Path : file.Path;
        return Path.Combine(folder, side + Path.GetExtension(path));
    }

    // The fields one spec owns: their JSON to compare, which of them differ, and the expected
    // test with the analyzer's values for them.
    private sealed record Part(
        string Name,
        Func<TestFacts, string> Json,
        Func<TestFacts, TestFacts, IEnumerable<string>> Fields,
        Func<TestFacts, TestFacts, TestFacts> Take);
}
