// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.Json;
using Xping.Core.Diagnostics;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Runs;
using Xping.Reporters.Json;

namespace Xping.Reporters.Tests.Json;

public sealed class CheckResultJsonTests
{
    public static TheoryData<string> Goldens() => [.. CheckResultSamples.All.Keys.Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Goldens))]
    public void EachGoldenIsWrittenByteForByte(string name)
    {
        byte[] expected = File.ReadAllBytes(CheckResultSamples.PathOf(name));

        byte[] written = Write(CheckResultSamples.All[name]);

        Assert.Equal(Encoding.UTF8.GetString(expected), Encoding.UTF8.GetString(written));
        Assert.Equal(expected, written);
    }

    [Fact]
    public void EveryGoldenFileIsBuiltInCode()
    {
        string[] files =
        [
            .. Directory.GetFiles(CheckResultSamples.Directory, "*.json")
                .Select(Path.GetFileNameWithoutExtension)
                .Where(name => !name!.StartsWith("future-", StringComparison.Ordinal) && !name.EndsWith(".codequality", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)!,
        ];

        Assert.Equal(CheckResultSamples.All.Keys.Order(StringComparer.Ordinal), files);
    }

    [Theory]
    [InlineData(RunEvent.PullRequest, "pullRequest")]
    [InlineData(RunEvent.MergeQueue, "mergeQueue")]
    [InlineData(RunEvent.Push, "push")]
    [InlineData(RunEvent.Scheduled, "scheduled")]
    [InlineData(RunEvent.Manual, "manual")]
    [InlineData(RunEvent.WorkflowRun, "workflowRun")]
    [InlineData(RunEvent.Other, "other")]
    public void EveryRunEventIsWrittenCamelCase(RunEvent runEvent, string expected)
    {
        CheckResult result = Minimal() with { Inputs = new CheckInputs { Event = runEvent } };

        using JsonDocument document = JsonDocument.Parse(Write(result));

        Assert.Equal(expected, document.RootElement.GetProperty("inputs").GetProperty("event").GetString());
    }

    [Fact]
    public void EveryRunEventHasATestCase() =>
        Assert.Equal(7, Enum.GetValues<RunEvent>().Length);

    [Theory]
    [InlineData(8.0, "8.0")]
    [InlineData(0.061, "0.061")]
    [InlineData(1E-07, "1E-07")]
    [InlineData(1.5E+300, "1.5E+300")]
    [InlineData(-2.0, "-2.0")]
    [InlineData(236.46, "236.46")]
    public void DoublesAreWrittenWithAFractionOrExponent(double value, string expected)
    {
        string json = WriteData(EvidenceValue.Of(value));

        Assert.Contains($"\"value\": {expected}\n", json, StringComparison.Ordinal);
    }

    [Fact]
    public void AListOfDoublesKeepsTheFractions()
    {
        string json = WriteData(EvidenceValue.List([8.0, 0.061, 1E-07]));

        Assert.Contains("\"value\": [\n", json, StringComparison.Ordinal);
        Assert.Contains("8.0,\n", json, StringComparison.Ordinal);
        Assert.Contains("0.061,\n", json, StringComparison.Ordinal);
        Assert.Contains("1E-07\n", json, StringComparison.Ordinal);
    }

    [Fact]
    public void IntegersStayIntegers()
    {
        string json = WriteData(EvidenceValue.List([8L, -1L, long.MaxValue]));

        Assert.Contains("8,\n", json, StringComparison.Ordinal);
        Assert.Contains("-1,\n", json, StringComparison.Ordinal);
        Assert.Contains("9223372036854775807\n", json, StringComparison.Ordinal);
        Assert.DoesNotContain("8.0", json, StringComparison.Ordinal);
    }

    [Fact]
    public void AbsentValuesAreNotWritten()
    {
        string json = Encoding.UTF8.GetString(Write(Minimal()));

        Assert.DoesNotContain("null", json, StringComparison.Ordinal);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement root = document.RootElement;
        Assert.False(root.TryGetProperty("policy", out _));
        Assert.False(root.TryGetProperty("timing", out _));
        Assert.Equal(["results"], root.GetProperty("inputs").EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public void EmptyArraysAreWritten()
    {
        string json = Encoding.UTF8.GetString(Write(Minimal()));

        Assert.Contains("\"findings\": []", json, StringComparison.Ordinal);
        Assert.Contains("\"suppressed\": []", json, StringComparison.Ordinal);
        Assert.Contains("\"results\": []", json, StringComparison.Ordinal);
    }

    [Fact]
    public void PropertiesAreWrittenInTheSpecsOrder()
    {
        using JsonDocument document = JsonDocument.Parse(Write(CheckResultSamples.All["full"]));

        Assert.Equal(
            ["schemaVersion", "producer", "mode", "outcome", "exitCode", "inputs", "policy", "findings", "suppressed", "diagnostics", "timing"],
            document.RootElement.EnumerateObject().Select(p => p.Name));
        Assert.Equal(
            ["provider", "repository", "event", "run", "pullRequest", "base", "head", "changes", "results", "history"],
            document.RootElement.GetProperty("inputs").EnumerateObject().Select(p => p.Name));
        Assert.Equal(
            [
                "id", "ruleId", "slug", "title", "category", "level", "message", "subject", "locations", "evidence",
                "confidence", "historyConfidence", "suppression",
            ],
            document.RootElement.GetProperty("suppressed")[0].EnumerateObject().Select(p => p.Name));
    }

    [Fact]
    public void OutputIsTheSameOnEveryOs()
    {
        byte[] bytes = Write(CheckResultSamples.All["full"]);

        Assert.False(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble), "No BOM.");
        Assert.DoesNotContain((byte)'\r', bytes);
        Assert.Equal((byte)'\n', bytes[^1]);
        Assert.NotEqual((byte)'\n', bytes[^2]);
        Assert.StartsWith("{\n  \"schemaVersion\": \"1.0\",\n", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
    }

    [Fact]
    public void NamesWithAngleBracketsAndQuotesStayReadable()
    {
        CheckResult result = Minimal() with
        {
            Diagnostics = [new Diagnostic("XPD004", DiagnosticSeverity.Warning, "List<int> isn't 'ok' → skipped & \"kept\".")],
        };

        string json = Encoding.UTF8.GetString(Write(result));

        Assert.Contains("\"message\": \"List<int> isn't 'ok' → skipped & \\\"kept\\\".\"", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("##vso[task.setvariable variable=x]1", "\\u0023\\u0023vso[task.setvariable variable=x]1")]
    [InlineData("see ##[error]boom", "see \\u0023\\u0023[error]boom")]
    [InlineData("a ### b # c", "a \\u0023\\u0023\\u0023 b # c")]
    [InlineData("line\n##[group]x", "line\\n\\u0023\\u0023[group]x")]
    public void RunsOfHashesAreEscaped(string message, string expected)
    {
        CheckResult result = Minimal() with { Diagnostics = [new Diagnostic("XPD004", DiagnosticSeverity.Warning, message)] };

        byte[] bytes = Write(result);
        string json = Encoding.UTF8.GetString(bytes);

        Assert.DoesNotContain("##", json, StringComparison.Ordinal);
        Assert.Contains($"\"message\": \"{expected}\"", json, StringComparison.Ordinal);
        using JsonDocument document = JsonDocument.Parse(bytes);
        Assert.Equal(message, document.RootElement.GetProperty("diagnostics")[0].GetProperty("message").GetString());
    }

    [Fact]
    public void AnEscapedListItemKeepsItsIndent()
    {
        string json = WriteData(EvidenceValue.List(["##[error]x", "plain"]));

        Assert.Contains(
            "\"value\": [\n              \"\\u0023\\u0023[error]x\",\n              \"plain\"\n            ]",
            json,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ALoneHashIsKept()
    {
        CheckResult result = Minimal() with { Diagnostics = [new Diagnostic("XPD004", DiagnosticSeverity.Warning, "Fixed in #412.")] };

        Assert.Contains("\"Fixed in #412.\"", Encoding.UTF8.GetString(Write(result)), StringComparison.Ordinal);
    }

    [Fact]
    public void DiagnosticsAreWrittenInOrder()
    {
        CheckResult result = Minimal() with
        {
            Diagnostics =
            [
                new Diagnostic("XPD009", DiagnosticSeverity.Error, "b", ".xping.yml", 9, 1),
                new Diagnostic("XPD009", DiagnosticSeverity.Error, "a", ".xping.yml", 3, 1),
                new Diagnostic("XPD005", DiagnosticSeverity.Info, "c"),
            ],
        };

        using JsonDocument document = JsonDocument.Parse(Write(result));

        Assert.Equal(
            ["c", "a", "b"],
            document.RootElement.GetProperty("diagnostics").EnumerateArray().Select(d => d.GetProperty("message").GetString()));
    }

    [Fact]
    public void ForComparisonDropsOnlyTimingAndVersion()
    {
        CheckResult full = CheckResultSamples.All["full"];

        CheckResult comparable = CheckResultJson.ForComparison(full);

        Assert.Null(comparable.Timing);
        Assert.Equal("0.0.0", comparable.Producer.Version);
        Assert.Equal(full.Producer.Name, comparable.Producer.Name);
        Assert.Equal(full with { Timing = null, Producer = comparable.Producer }, comparable);
        Assert.NotNull(full.Timing);
    }

    [Fact]
    public void AFindingAtOffIsRefused()
    {
        ReportedFinding finding = CheckResultSamples.All["no-history"].Findings[0] with { Level = PolicyLevel.Off };

        Assert.Throws<ArgumentException>(() => Write(Minimal() with { Findings = [finding] }));
    }

    [Fact]
    public void ASuppressedFindingInFindingsIsRefused()
    {
        ReportedFinding suppressed = CheckResultSamples.All["problem2-hollowed"].Suppressed[0];

        Assert.Throws<ArgumentException>(() => Write(Minimal() with { Findings = [suppressed] }));
    }

    internal static byte[] Write(CheckResult result)
    {
        using var stream = new MemoryStream();
        CheckResultJson.Write(result, stream);
        return stream.ToArray();
    }

    internal static CheckResult Minimal() =>
        new(
            CheckResultSchema.Current,
            ProducerInfo.Xping("0.0.0"),
            CheckMode.Ci,
            CheckOutcome.Pass,
            0,
            CheckInputs.Empty,
            Policy: null,
            [],
            [],
            [],
            Timing: null);

    private static string WriteData(EvidenceValue value)
    {
        ReportedFinding template = CheckResultSamples.All["no-history"].Findings[0];
        ReportedFinding finding = template with
        {
            Evidence = [new ReportedEvidence("sample", EvidenceSource.Diff, new Dictionary<string, EvidenceValue> { ["value"] = value }, "x")],
        };
        return Encoding.UTF8.GetString(Write(Minimal() with { Findings = [finding] }));
    }
}
