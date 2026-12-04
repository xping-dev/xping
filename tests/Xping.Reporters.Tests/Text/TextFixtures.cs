// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Reporters.Text;

namespace Xping.Reporters.Tests.Text;

/// <summary>Small results built in code for the text layout tests.</summary>
internal static class TextFixtures
{
    // Unsafe characters, built from code points so no editor or tool turns them into something else.
    public static readonly string Esc = ((char)0x1B).ToString();
    public static readonly string Rlo = ((char)0x202E).ToString();
    public static readonly string LineSeparator = ((char)0x2028).ToString();
    public static readonly string Zwj = ((char)0x200D).ToString();

    private static readonly ProducerInfo Producer = ProducerInfo.Xping("0.4.0+9a8b7c6");

    public static CheckResult Result(
        IReadOnlyList<ReportedFinding> findings,
        IReadOnlyList<ReportedFinding>? suppressed = null,
        PolicySummary? policy = null,
        CheckInputs? inputs = null,
        IReadOnlyList<Diagnostic>? diagnostics = null,
        CheckTiming? timing = null,
        CheckMode? mode = CheckMode.Ci)
    {
        CheckOutcome outcome = CheckOutcomes.From(findings);
        return new CheckResult(
            CheckResultSchema.Current,
            Producer,
            mode,
            outcome,
            CheckOutcomes.ExitCode(outcome),
            inputs ?? CheckInputs.Empty,
            policy ?? new PolicySummary(Authorship.Human, AppliedPolicy.Base, []),
            findings,
            suppressed ?? [],
            diagnostics ?? [],
            timing);
    }

    public static ReportedFinding Finding(
        string ruleId,
        PolicyLevel level,
        ReportedSubject? subject,
        IReadOnlyList<FindingLocation>? locations = null,
        string message = "Something changed.",
        IReadOnlyList<string>? evidence = null,
        ReportedSuppression? suppression = null) =>
        new(
            "f-" + ruleId + "-" + (subject switch
            {
                ReportedTestSubject test => test.Key,
                ReportedFileSubject file => file.Path,
                _ => "none",
            }),
            ruleId,
            "slug",
            RuleCatalog.Find(ruleId)?.Title ?? "Some future rule",
            null,
            level,
            message,
            subject,
            locations ?? [],
            [.. (evidence ?? []).Select(text => new ReportedEvidence("kind", EvidenceSource.Diff, new Dictionary<string, EvidenceValue>(), text))],
            DetectionConfidence.High,
            null,
            null,
            null,
            suppression);

    public static ReportedTestSubject FactsTest(string name, string? fingerprint = null) =>
        new("key:" + name, SubjectOrigin.Facts, name, fingerprint);

    public static ReportedTestSubject ResultsTest(string name, string key) =>
        new(key, SubjectOrigin.Results, name);

    public static FindingLocation OnHead(string path, int line = 10) =>
        new(path, LocationSide.Head, Span(line));

    public static FindingLocation OnBase(string path, int line = 10, string? headPath = null) =>
        new(path, LocationSide.Base, Span(line), headPath);

    public static string Render(CheckResult result, ReportGlyphs? glyphs = null, DiagnosticsForm form = DiagnosticsForm.Count)
    {
        using var writer = new StringWriter(System.Globalization.CultureInfo.InvariantCulture);
        TextReport.Write(result, writer, glyphs ?? ReportGlyphs.Unicode, form);
        return writer.ToString();
    }

    public static string[] Lines(string text) => text.Split('\n');

    private static Span Span(int line) => new() { Line = line, Column = 5, EndLine = line, EndColumn = 30 };
}
