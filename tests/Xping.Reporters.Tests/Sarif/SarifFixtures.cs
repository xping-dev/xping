// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.Json;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Reporters.Sarif;
using static Xping.Reporters.Tests.Text.TextFixtures;

namespace Xping.Reporters.Tests.Sarif;

/// <summary>Writes and reads SARIF logs for the tests.</summary>
internal static class SarifFixtures
{
    public static byte[] Bytes(CheckResult result)
    {
        using var stream = new MemoryStream();
        SarifLog.Write(result, stream);
        return stream.ToArray();
    }

    public static string Text(CheckResult result) => Encoding.UTF8.GetString(Bytes(result));

    public static string Empty()
    {
        using var stream = new MemoryStream();
        SarifLog.WriteEmpty(ProducerInfo.Xping("0.4.0+9a8b7c6"), stream);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>The single run of the log of <paramref name="result"/>, cloned so it outlives the document.</summary>
    public static JsonElement Run(CheckResult result)
    {
        using JsonDocument document = JsonDocument.Parse(Bytes(result));
        return document.RootElement.GetProperty("runs")[0].Clone();
    }

    public static JsonElement[] Results(CheckResult result) =>
        [.. Run(result).GetProperty("results").EnumerateArray()];

    public static JsonElement[] Rules(CheckResult result) =>
        [.. Run(result).GetProperty("tool").GetProperty("driver").GetProperty("rules").EnumerateArray()];

    public static JsonElement[] Notifications(CheckResult result) =>
        [.. Run(result).GetProperty("invocations")[0].GetProperty("toolExecutionNotifications").EnumerateArray()];

    public static string MessageText(JsonElement result) => result.GetProperty("message").GetProperty("text").GetString()!;

    public static string MessageMarkdown(JsonElement result) => result.GetProperty("message").GetProperty("markdown").GetString()!;

    public static JsonElement Region(JsonElement location) => location.GetProperty("physicalLocation").GetProperty("region");

    public static string Uri(JsonElement location) =>
        location.GetProperty("physicalLocation").GetProperty("artifactLocation").GetProperty("uri").GetString()!;

    public static Span Span(int line, int column, int endLine, int endColumn) =>
        new() { Line = line, Column = column, EndLine = endLine, EndColumn = endColumn };

    public static ReportedSuppression Inline(string reason = "rewritten in #412", bool? added = false) =>
        new(SuppressionSource.Inline, [RuleIds.AssertionRemoved], reason, "tests/T.cs", 85, AddedInChange: added);

    public static ReportedSuppression Config(string reason = "legacy", bool? added = false) =>
        new(SuppressionSource.Config, [RuleIds.AssertionRemoved], reason, ".xping.yml", 12, Test: "T", AddedInChange: added);

    /// <summary>Every shape the writer handles, in one result.</summary>
    public static CheckResult Mixed() =>
        Result(
            [
                Finding(
                    RuleIds.AssertionRemoved,
                    PolicyLevel.Block,
                    FactsTest("A"),
                    [
                        new FindingLocation("tests/My Tests/#1.cs", LocationSide.Head, Span(12, 26, 14, 3)),
                        new FindingLocation("tests/A.cs", LocationSide.Head, Span(20, 5, 22, 9)),
                        new FindingLocation("tests/A.cs", LocationSide.Head, Span(30, 1, 31, 1)),
                        new FindingLocation("tests/Old.cs", LocationSide.Base, Span(7, 9, 7, 20), "tests/New.cs"),
                    ],
                    evidence: ["One.", string.Empty, "Two."]),
                Finding("XP999", PolicyLevel.Warn, FactsTest("B"), [OnHead("tests/B.cs")]),
            ],
            suppressed:
            [
                Finding(RuleIds.AssertionRemoved, PolicyLevel.Block, FactsTest("C"), [OnHead("tests/T.cs")], suppression: Inline(added: true)),
                Finding(RuleIds.AssertionRemoved, PolicyLevel.Warn, FactsTest("D"), [OnHead("tests/T.cs")], suppression: Config()),
            ],
            diagnostics:
            [
                DiagnosticCodes.Create(DiagnosticCodes.ConfigKeyIgnored, "unknown key 'later'", ".xping.yml", 4, 3),
                DiagnosticCodes.Create(DiagnosticCodes.TestsWithoutFingerprint, "3 tests have no fingerprint."),
            ]);
}
