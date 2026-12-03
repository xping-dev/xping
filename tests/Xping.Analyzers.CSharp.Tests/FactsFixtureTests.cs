// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using Xping.Core.Facts;
using Xping.Testing;

namespace Xping.Analyzers.CSharp.Tests;

/// <summary>The C# sides of <c>samples/facts/</c> (Spec 012 §11.3), for the fields Spec 012 owns.</summary>
public sealed class FactsFixtureTests
{
    private static readonly string Root = RepositoryPaths.Combine("samples", "facts");

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    public static TheoryData<string> Fixtures { get; } =
    [
        .. Directory.GetDirectories(Root)
            .Where(d => File.Exists(Path.Combine(d, "facts.json")))
            .Select(d => Path.GetFileName(d))
            .Order(StringComparer.Ordinal),
    ];

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void TheAnalyzerReproducesTheIdentityPartOfEveryFactsFixture(string fixture)
    {
        ChangeSetFacts facts = FactsJson.Read(File.ReadAllText(Path.Combine(Root, fixture, "facts.json")));
        List<string> differences = [];

        List<FileFacts> corrected = [];
        foreach (FileFacts file in facts.Files)
        {
            corrected.Add(file.Language != "csharp" ? file : file with
            {
                Old = Compare(fixture, facts, file, "old", file.Old, differences),
                New = Compare(fixture, facts, file, "new", file.New, differences),
            });
        }

        if (differences.Count > 0)
        {
            // artifacts/ is ignored by git: review the file, then copy it over facts.json.
            string written = RepositoryPaths.Combine("artifacts", "facts", fixture + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(written)!);
            File.WriteAllText(written, FactsJson.Write(facts with { Files = corrected }));
            Assert.Fail($"{fixture}: the analyzer differs from facts.json; the analyzer's fields written to {written}.\n" + string.Join("\n", differences));
        }
    }

    // The side with the analyzer's fields in place of the fixture's, where its tests line up.
    private static FactsSide? Compare(string fixture, ChangeSetFacts facts, FileFacts file, string side, FactsSide? expected, List<string> differences)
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
            string expectedJson = Identity(want[i]);
            string actualJson = Identity(actual.Tests[i]);
            if (!string.Equals(expectedJson, actualJson, StringComparison.Ordinal))
            {
                differences.Add($"{where}: {want[i].Name}: {string.Join(", ", Fields(want[i], actual.Tests[i]))}");
                merged[want[i]] = want[i] with
                {
                    Name = actual.Tests[i].Name,
                    ConcreteClasses = actual.Tests[i].ConcreteClasses,
                    Fingerprint = actual.Tests[i].Fingerprint,
                    Parameterized = actual.Tests[i].Parameterized,
                    Framework = actual.Tests[i].Framework,
                    Span = actual.Tests[i].Span,
                    Suppressions = actual.Tests[i].Suppressions,
                    Body = actual.Tests[i].Body,
                };
            }
        }

        return expected with { Tests = [.. expected.Tests.Select(t => merged.GetValueOrDefault(t, t))] };
    }

    private static IEnumerable<string> Fields(TestFacts expected, TestFacts actual)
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

    private static string Json(SuppressionFact suppression) => JsonSerializer.Serialize(suppression);

    // The fields Spec 012 owns, written through the facts JSON form so a difference reads as JSON.
    private static string Identity(TestFacts test)
    {
        TestFacts identity = new()
        {
            Name = test.Name,
            ConcreteClasses = test.ConcreteClasses,
            Fingerprint = test.Fingerprint,
            Parameterized = test.Parameterized,
            Framework = test.Framework,
            Span = test.Span,
            Suppressions = test.Suppressions,
            Body = test.Body,
        };

        ChangeSetFacts wrapper = new()
        {
            Files =
            [
                new FileFacts
                {
                    Path = "x.cs",
                    Status = FileChangeStatus.Added,
                    Language = "csharp",
                    New = new FactsSide { Analysis = SideAnalysis.Analyzed, Tests = [identity] },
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
}
