// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using System.Text.Json;
using Json.Schema;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Reporters.Summary;
using Xping.Reporters.Tests.Json;
using Xping.Reporters.Tests.Summary;
using Xping.Testing;
using static Xping.Reporters.Tests.Text.TextFixtures;

namespace Xping.Reporters.Tests.CodeQuality;

/// <summary>The GitLab Code Quality report (Spec 036 §6).</summary>
public sealed class CodeQualityReportTests
{
    private const char WordJoiner = (char)0x2060;
    private const char Replacement = (char)0xFFFD;

    // Parsed once: the validator registers a schema by its $id and refuses to register it twice.
    private static readonly Lazy<JsonSchema> Schema = new(() =>
        JsonSchema.FromText(File.ReadAllText(RepositoryPaths.Combine("samples", "code-quality", "gitlab-code-quality.schema.json"))));

    public static TheoryData<string> Reports() => [.. SummaryGoldenTests.CodeQualityNames];

    [Theory]
    [MemberData(nameof(Reports))]
    public void EveryReportMatchesGitLabsFormat(string name)
    {
        string json = File.ReadAllText(Path.Combine(CheckResultSamples.Directory, name + ".codequality.json"));

        EvaluationResults results = Validate(json);

        Assert.True(results.IsValid, Describe(results));
    }

    [Fact]
    public void TheEmptyReportMatchesGitLabsFormat() => Assert.True(Validate(Empty()).IsValid);

    [Fact]
    public void TheEmptyReportIsAnEmptyArray()
    {
        Assert.Equal("[]\n", Empty());
        Assert.Equal("[]\n", Write(Result([])));
    }

    [Fact]
    public void TheFingerprintIsTheFindingId()
    {
        CheckResult result = CheckResultSamples.All["problem2-hollowed"];

        string[] fingerprints = [.. Entries(result).Select(entry => entry.GetProperty("fingerprint").GetString()!)];

        Assert.Equal(result.Findings.Where(finding => finding.Locations.Count > 0).Select(finding => finding.Id), fingerprints);
    }

    [Fact]
    public void ARerunGivesTheSameFingerprints()
    {
        CheckResult result = CheckResultSamples.All["problem1-timeout"];
        CheckResult rerun = result with { Timing = new CheckTiming(DateTimeOffset.UnixEpoch.AddDays(1), 5_000, [new StageTiming("rules", 5_000)]) };

        Assert.Equal(Write(result), Write(rerun));
    }

    [Theory]
    [InlineData(PolicyLevel.Block, "critical")]
    [InlineData(PolicyLevel.Warn, "minor")]
    [InlineData(PolicyLevel.Info, "info")]
    public void SeverityFollowsTheLevel(PolicyLevel level, string severity)
    {
        CheckResult result = Result([Finding(RuleIds.AssertionRemoved, level, FactsTest("T"), [OnHead("tests/T.cs")])]);

        Assert.Equal(severity, Assert.Single(Entries(result)).GetProperty("severity").GetString());
    }

    [Fact]
    public void AHeadLocationGivesItsLine()
    {
        CheckResult result = Result([Finding(RuleIds.AssertionRemoved, PolicyLevel.Warn, FactsTest("T"), [OnHead("tests/T.cs", line: 42)])]);

        JsonElement location = Assert.Single(Entries(result)).GetProperty("location");

        Assert.Equal("tests/T.cs", location.GetProperty("path").GetString());
        Assert.Equal(42, location.GetProperty("lines").GetProperty("begin").GetInt32());
    }

    [Fact]
    public void AHeadLocationWithoutASpanIsLine1()
    {
        CheckResult result = Result([Finding(RuleIds.PipelineWeakened, PolicyLevel.Warn, new ReportedFileSubject("ci.yml"), [new FindingLocation("ci.yml", LocationSide.Head)])]);

        Assert.Equal(1, Assert.Single(Entries(result)).GetProperty("location").GetProperty("lines").GetProperty("begin").GetInt32());
    }

    [Fact]
    public void ABaseLocationPointsAtTheHeadPathLine1()
    {
        CheckResult result = Result(
        [
            Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest("A"), [OnBase("tests/Old.cs", line: 30, headPath: "tests/New.cs")]),
            Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest("B"), [OnBase("tests/Gone.cs", line: 30)]),
        ]);

        JsonElement[] entries = [.. Entries(result)];

        Assert.Equal("tests/New.cs", entries[0].GetProperty("location").GetProperty("path").GetString());
        Assert.Equal(1, entries[0].GetProperty("location").GetProperty("lines").GetProperty("begin").GetInt32());
        Assert.Equal("tests/Gone.cs", entries[1].GetProperty("location").GetProperty("path").GetString());
        Assert.Equal(1, entries[1].GetProperty("location").GetProperty("lines").GetProperty("begin").GetInt32());
    }

    [Fact]
    public void AFindingWithoutALocationIsLeftOut()
    {
        ReportedFinding located = Finding(RuleIds.FailureTriage, PolicyLevel.Info, ResultsTest("A", "key:A"), [OnHead("tests/A.cs")]);
        ReportedFinding unlocated = Finding(RuleIds.FailureTriage, PolicyLevel.Info, ResultsTest("B", "key:B"));

        Assert.Equal([located.Id], Entries(Result([unlocated, located])).Select(entry => entry.GetProperty("fingerprint").GetString()));
    }

    [Fact]
    public void SuppressedFindingsAreLeftOut()
    {
        CheckResult result = CheckResultSamples.All["problem2-hollowed"];
        Assert.NotEmpty(result.Suppressed);

        string[] fingerprints = [.. Entries(result).Select(entry => entry.GetProperty("fingerprint").GetString()!)];

        Assert.DoesNotContain(fingerprints, id => result.Suppressed.Any(finding => finding.Id == id));
    }

    [Fact]
    public void TheDescriptionNamesTheRuleAndLinksItsPage()
    {
        CheckResult result = Result([Finding(RuleIds.AssertionRemoved, PolicyLevel.Block, FactsTest("T"), [OnHead("tests/T.cs")], message: "Removed `x`.")]);

        string description = Assert.Single(Entries(result)).GetProperty("description").GetString()!;

        Assert.Equal(
            $"XP001 Assertion removed or weakened:{WordJoiner} Removed `x`.{WordJoiner} See https://docs.xping.io/reference/rules/xp001.html.",
            description);
    }

    [Fact]
    public void ARuleNotInTheCatalogGetsNoLink()
    {
        CheckResult result = Result([Finding("XP099", PolicyLevel.Warn, FactsTest("T"), [OnHead("tests/T.cs")])]);

        Assert.DoesNotContain("See ", Assert.Single(Entries(result)).GetProperty("description").GetString()!, StringComparison.Ordinal);
    }

    [Fact]
    public void TheHostileClaimIsPlainAndInert()
    {
        string json = Write(CheckResultSamples.All["hostile-claim"]);
        string description = Assert.Single(Entries(json)).GetProperty("description").GetString()!;
        string text = description[..description.LastIndexOf(" See ", StringComparison.Ordinal)];

        // The code span keeps its backticks; no escape is added, since GitLab escapes HTML itself.
        Assert.Contains('`', text);
        Assert.DoesNotContain('\\', text);
        Assert.DoesNotContain("&lt;", text, StringComparison.Ordinal);

        foreach (Rune rune in text.EnumerateRunes())
            AssertAllowed(rune);

        for (int i = text.IndexOf('@', StringComparison.Ordinal); i >= 0; i = text.IndexOf('@', i + 1))
            Assert.Equal(WordJoiner, text[i + 1]);
    }

    [Fact]
    public void PlainReplacesControlsAndJoinsMentions()
    {
        string text = "a" + (char)7 + "b" + (char)0x202E + "c" + (char)0x2028 + "@team #1 https://e.x";

        Assert.Equal(
            $"a{Replacement}b{Replacement}c{Replacement}@{WordJoiner}team #{WordJoiner}1 https:{WordJoiner}//e.{WordJoiner}x",
            CodeQualityText.Plain(text));
    }

    [Fact]
    public void DescriptionValuesAreCutAt200()
    {
        string longTitle = new('t', 300);
        string longMessage = new('m', 300);
        ReportedFinding finding = Finding(new string('X', 300), PolicyLevel.Warn, FactsTest("T"), [OnHead("tests/T.cs")], message: longMessage) with
        {
            Title = longTitle,
        };

        string description = Assert.Single(Entries(Result([finding]))).GetProperty("description").GetString()!;

        Assert.Equal(
            new string('X', 199) + "… " + new string('t', 199) + "…:" + WordJoiner + " " + new string('m', 199) + "…",
            description);
    }

    private static void AssertAllowed(Rune rune)
    {
        UnicodeCategory category = Rune.GetUnicodeCategory(rune);
        Assert.False(category is UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator, $"U+{rune.Value:X4}");
        Assert.True(category != UnicodeCategory.Format || rune.Value == WordJoiner, $"U+{rune.Value:X4}");
    }

    private static string Empty()
    {
        using var stream = new MemoryStream();
        CodeQualityReport.WriteEmpty(stream);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static string Write(CheckResult result) => SummaryGoldenTests.CodeQuality(result);

    private static JsonElement[] Entries(CheckResult result) => Entries(Write(result));

    private static JsonElement[] Entries(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return [.. document.RootElement.EnumerateArray().Select(entry => entry.Clone())];
    }

    private static EvaluationResults Validate(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return Schema.Value.Evaluate(document.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });
    }

    private static string Describe(EvaluationResults results) =>
        string.Join(
            Environment.NewLine,
            (results.Details ?? []).Where(d => d.Errors is { Count: > 0 })
                .SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation}: {e.Value}")));
}
