// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.RegularExpressions;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Reporters.Comment;
using Xping.Reporters.Markdown;
using Xping.Reporters.Tests.Json;
using Xping.Reporters.Tests.Text;
using Xping.Session.Models.Runs;
using static Xping.Reporters.Tests.Comment.CommentFixtures;
using static Xping.Reporters.Tests.Text.TextFixtures;

namespace Xping.Reporters.Tests.Comment;

/// <summary>The comment body (Spec 035 §4–§8).</summary>
public sealed partial class CommentReportTests
{
    private const string BaseSha = "4f1c2a9e8b7d6c5b4a3f2e1d0c9b8a7f6e5d4c3b";
    private const string HeadSha = "9a8b7c6d5e4f3a2b1c0d9e8f7a6b5c4d3e2f1a0b";

    // Every construct that could render live: HTML, a link, mentions, references on each provider,
    // autolinks, emphasis, a setext underline, an unmatched backtick run, and three controls.
    private static readonly string Hostile =
        "<b> [x](y) @team #12 GH-12 !12 &12 ~l %m $x$ $12 https://e.x www.e.x e.example *a* === x ``` y" + Esc + Rlo + LineSeparator;

    // The same as a repo-relative path: no empty segment.
    private static readonly string HostilePath = "src/" + Hostile.Replace("//", "/", StringComparison.Ordinal);

    private static readonly string[] LiveTokens =
        ["<b>", "[x](", "](", "@team", "#12", "GH-12", "!12", "&12", "~l", "%m", "$x$", "$12", "https://", "www.e", "e.example", "*a*", "==="];

    private static readonly string[] SectionHeadings =
        ["#### ❌ Blocking (1)", "#### ⚠️ Warnings (1)", "#### ❌ Failing tests (1)", "#### ℹ️ Expectations changed (1)", "#### ℹ️ Info (1)"];

    public static TheoryData<string> Goldens() => [.. CheckResultSamples.All.Keys.Order(StringComparer.Ordinal)];

    // ---- Markdown safety (§7) ----

    [Fact]
    public void TheHostileClaimRendersInert()
    {
        string body = Body(CheckResultSamples.All["hostile-claim"]);
        string plain = PlainWithoutOwnMarkup(body);

        Assert.DoesNotContain("<script", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("](", plain, StringComparison.Ordinal);
        AssertEveryAtIsJoined(plain);

        // The quoted PR text is one code span, exactly as in the JSON.
        string quote = FindingText.Quote(CheckResultSamples.HostileDescription);
        string messageLine = Assert.Single(body.Split('\n'), line => line.StartsWith("Test skipped as flaky", StringComparison.Ordinal));
        Assert.Contains(quote, messageLine, StringComparison.Ordinal);
        Assert.Contains(quote[2..^2], Split(body).Code);
    }

    [Fact]
    public void EveryValueIsEscaped()
    {
        string body = Body(HostileResult());
        string plain = PlainWithoutOwnMarkup(body);

        foreach (string token in LiveTokens)
            Assert.DoesNotContain(token, plain, StringComparison.Ordinal);
        Assert.DoesNotContain('<', plain);
        AssertEveryAtIsJoined(plain);

        Assert.DoesNotContain(Esc, body, StringComparison.Ordinal);
        Assert.DoesNotContain(Rlo, body, StringComparison.Ordinal);
        Assert.DoesNotContain(LineSeparator, body, StringComparison.Ordinal);
        Assert.Contains(R + R + R, body, StringComparison.Ordinal);

        // Each kind of value was rendered somewhere.
        Assert.Contains(MarkdownText.Code(Hostile), body, StringComparison.Ordinal);
        Assert.Contains(MarkdownText.Escape(Hostile), body, StringComparison.Ordinal);
    }

    [Fact]
    public void CodeValuesCantBreakTheirSpan()
    {
        const string value = "a\n\n@team [x](http:/e)";
        CheckResult result = Result([Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest(value), [OnHead("src/" + value)])]);

        string body = Body(result);

        Assert.Contains($"`a{R}{R}@team [x](http:/e)` in `src/a{R}{R}@team [x](http:/e):10`", body, StringComparison.Ordinal);
        Assert.DoesNotContain("\n\n@team", body, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnmatchedBacktickIsPlainText()
    {
        Assert.Equal("a \\` b", MarkdownText.Inline("a ` b"));
        Assert.Equal("\\`\\`a\\`", MarkdownText.Inline("``a`"));
    }

    [Fact]
    public void CodeSpansAreKeptWhole()
    {
        const string name = "a``b`c";
        string span = MarkdownText.Code(name);

        Assert.Equal(span, MarkdownText.Inline(span));
        Assert.Equal("Test " + FindingText.Name("x ` y") + " skipped\\." + J, MarkdownText.Inline("Test " + FindingText.Name("x ` y") + " skipped."));
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public void NoTablesAndNoValuesInSummaries(string name)
    {
        foreach (string body in new[] { Body(CheckResultSamples.All[name]), Body(HostileResult()) })
        {
            Assert.DoesNotContain('|', Split(body).Plain.Replace("\\|", string.Empty, StringComparison.Ordinal));
            foreach (Match summary in SummaryPattern().Matches(body))
                Assert.Matches("^Show [0-9]+$", summary.Groups[1].Value);
        }
    }

    // ---- Sections (§5.3) ----

    [Fact]
    public void SectionsFollowTheLevelOrder()
    {
        CheckResult result = Result(
        [
            Finding(RuleIds.FingerprintMissing, PolicyLevel.Info, FactsTest("A.Info")),
            Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest("A.Warn")),
            Finding(RuleIds.AssertionRemoved, PolicyLevel.Block, FactsTest("A.Block")),
            Finding(RuleIds.FailureTriage, PolicyLevel.Info, ResultsTest("A.Fails", "k1")),
            Finding(RuleIds.ExpectationChanged, PolicyLevel.Info, FactsTest("A.Expect")),
        ]);

        string body = Body(result);

        int[] positions = [.. SectionHeadings.Select(heading => body.IndexOf(heading, StringComparison.Ordinal))];
        Assert.All(positions, position => Assert.True(position > 0));
        Assert.Equal(positions.Order(), positions);
    }

    [Fact]
    public void Xp005AtInfoIsFailingTests()
    {
        string body = Body(Result([Finding(RuleIds.FailureTriage, PolicyLevel.Info, ResultsTest("A.Fails", "k1"))]));

        Assert.Contains("#### ❌ Failing tests (1)", body, StringComparison.Ordinal);
        Assert.DoesNotContain("**XP005", body, StringComparison.Ordinal);
        Assert.DoesNotContain("<details>", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Xp009IsGroupedByClassUnderTest()
    {
        string body = Body(Result([Expectation("T.One", "Fee"), Expectation("T.Two", "Tax"), Expectation("T.Three", "Fee")]));

        int fee = body.IndexOf("**`Fee`** (2)", StringComparison.Ordinal);
        int tax = body.IndexOf("**`Tax`** (1)", StringComparison.Ordinal);
        Assert.True(fee > 0 && tax > fee);
        Assert.InRange(body.IndexOf("`T.Three`", StringComparison.Ordinal), fee, tax);
        Assert.DoesNotContain("**XP009", body, StringComparison.Ordinal);
    }

    [Fact]
    public void Xp009WithoutAClassGoesLast()
    {
        string body = Body(Result([Expectation("T.One", null), Expectation("T.Two", "Fee")]));

        int fee = body.IndexOf("**`Fee`** (1)", StringComparison.Ordinal);
        int other = body.IndexOf("**Other tests** (1)", StringComparison.Ordinal);
        Assert.True(fee > 0 && other > fee);
    }

    [Fact]
    public void Xp009RaisedToBlockIsBlocking()
    {
        string body = Body(Result([Expectation("T.One", "Fee", PolicyLevel.Block)]));

        Assert.Contains("#### ❌ Blocking (1)", body, StringComparison.Ordinal);
        Assert.Contains("**XP009 ", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Expectations changed", body, StringComparison.Ordinal);
    }

    // ---- Caps (§8.2) ----

    [Fact]
    public void FailingTestsAreCappedByTest()
    {
        string body = Body(CheckResultSamples.All["many-failing"]);

        Assert.Contains("#### ❌ Failing tests (200)", body, StringComparison.Ordinal);
        Assert.Contains("\n\n… and 180 more failing tests. The job log lists them all.\n\n", body, StringComparison.Ordinal);

        // 20 tests, the first on two environments: every finding of a shown test is shown.
        Assert.Equal(21, Count(body, "❌ `Acme.Orders"));
        Assert.Equal(2, Count(body, "Query_001_ReturnsOrders"));
        Assert.DoesNotContain("Query_021_", body, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpectationsAreCappedPerClassAndInTotal()
    {
        string body = Body(CheckResultSamples.All["expectations"]);

        Assert.Contains("… and 7 more in `FeeCalculator`.", body, StringComparison.Ordinal);
        Assert.Contains("… and 3 more in `TaxCalculator`.", body, StringComparison.Ordinal);
        Assert.Contains("… and 5 more expectation changes.", body, StringComparison.Ordinal);
        Assert.Equal(25, Count(body, "ℹ️ `"));
    }

    [Fact]
    public void InfoIsCappedAndCollapsed()
    {
        CheckResult result = Result([.. Enumerable.Range(1, 25).Select(i => Finding(RuleIds.FingerprintMissing, PolicyLevel.Info, FactsTest($"T.Case{i:D2}")))]);

        string body = Body(result);

        Assert.Contains("#### ℹ️ Info (25)\n\n<details><summary>Show 25</summary>\n\n**XP008 ", body, StringComparison.Ordinal);
        Assert.Equal(20, Count(body, "ℹ️ `T.Case"));
        Assert.Contains("\n\n… and 5 more.\n\n</details>\n\n", body, StringComparison.Ordinal);
    }

    [Fact]
    public void CountsCountEverything()
    {
        Assert.Contains("\n**200 failing tests.**\n", Body(CheckResultSamples.All["many-failing"]), StringComparison.Ordinal);
        Assert.Contains("\n**40 expectations changed.**\n", Body(CheckResultSamples.All["expectations"]), StringComparison.Ordinal);
        Assert.Contains("\n**400 blocking.**\n", Body(CheckResultSamples.All["oversized"]), StringComparison.Ordinal);
    }

    // ---- Size (§8) ----

    [Theory]
    [MemberData(nameof(Goldens))]
    public void TheBodyNeverExceedsTheBudget(string name)
    {
        foreach (CiProvider provider in Enum.GetValues<CiProvider>())
            Assert.InRange(Body(CheckResultSamples.All[name], provider).Length, 1, CommentReport.BodyBudget);

        if (name == "oversized")
            Assert.Contains("> Not shown here:", Body(CheckResultSamples.All[name]), StringComparison.Ordinal);
    }

    [Fact]
    public void TruncationKeepsOrder()
    {
        CheckResult oversized = CheckResultSamples.All["oversized"];
        ReportedFinding small = Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest("T.Small"));
        string body = Body(oversized with { Findings = [.. oversized.Findings, small] });

        int shown = ShownEntries(body);
        Assert.InRange(shown, 1, 399);
        int[] positions = [.. Enumerable.Range(1, shown).Select(i => body.IndexOf($"Post_Entry{i:D3}_", StringComparison.Ordinal))];
        Assert.Equal(positions.Order(), positions);
        Assert.DoesNotContain($"Post_Entry{shown + 1:D3}_", body, StringComparison.Ordinal);

        // A later small finding never jumps ahead of a larger one that didn't fit.
        Assert.DoesNotContain("T.Small", body, StringComparison.Ordinal);
        Assert.DoesNotContain("#### ⚠️ Warnings", body, StringComparison.Ordinal);
    }

    [Fact]
    public void TruncationSaysWhatIsMissing()
    {
        CheckResult oversized = CheckResultSamples.All["oversized"];
        string body = Body(oversized);
        int missing = 400 - ShownEntries(body);
        Assert.Contains(
            $"\n\n> Not shown here: {missing} findings (comment size limit). The job log and `--format json` have them all.\n\n" + Footer,
            body,
            StringComparison.Ordinal);

        ReportedFinding older = Finding(
            RuleIds.AssertionRemoved, PolicyLevel.Block, FactsTest("T.Old"), suppression: Suppression("old", addedInChange: false));
        string withSuppressed = Body(oversized with { Suppressed = [older, older, older] });
        Assert.Contains($"> Not shown here: {400 - ShownEntries(withSuppressed)} findings and 3 suppressed findings (comment size limit).", withSuppressed, StringComparison.Ordinal);
    }

    [Fact]
    public void TruncationClosesAnOpenDetails()
    {
        string evidence = new('&', 200);
        CheckResult result = Result(
        [
            .. Enumerable.Range(1, 20).Select(i => Finding(
                RuleIds.FingerprintMissing,
                PolicyLevel.Info,
                FactsTest($"T.Case{i:D2}"),
                message: evidence,
                evidence: [.. Enumerable.Repeat(evidence, 10)])),
        ]);

        string body = Body(result);

        Assert.Contains("> Not shown here:", body, StringComparison.Ordinal);
        Assert.Equal(Count(body, "<details>"), Count(body, "</details>"));
        int close = body.LastIndexOf("</details>", StringComparison.Ordinal);
        int note = body.IndexOf("> Not shown here:", StringComparison.Ordinal);
        Assert.True(close < note && note < body.IndexOf(Footer, StringComparison.Ordinal));
        Assert.InRange(body.Length, 1, CommentReport.BodyBudget);
    }

    [Theory]
    [InlineData('&')]
    [InlineData('<')]
    public void TheFrameAlwaysFits(char c)
    {
        CheckResult result = FullFrame(new string(c, 1000), findings: []);

        string body = Body(result);

        Assert.InRange(body.Length, 1, CommentReport.BodyBudget);
        Assert.Contains("> … and 2 more notes in the job log.", body, StringComparison.Ordinal);
        Assert.Contains("; and 195 more.</sub>", body, StringComparison.Ordinal);
        Assert.Contains("#### ⚠️ Suppressions added in this change (12)", body, StringComparison.Ordinal);
        Assert.Equal(5, Count(body, "Suppressed inline at "));
        Assert.Contains("\n\n… and 7 more added in this change.\n\n", body, StringComparison.Ordinal);
        Assert.EndsWith("· [Feedback](" + CommentReport.FeedbackUrl + ")</sub>\n", body, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFirstFindingAlwaysFits()
    {
        string value = new('&', 1000);
        ReportedFinding big = Finding(
            value,
            PolicyLevel.Block,
            FactsTest(value),
            [OnBase(value, headPath: value + "x")],
            message: value,
            evidence: [.. Enumerable.Repeat(value, 50)]) with
        {
            Title = value,
        };

        string body = Body(FullFrame(value, [big]));

        Assert.InRange(body.Length, 1, CommentReport.BodyBudget);
        Assert.Contains("#### ❌ Blocking (1)", body, StringComparison.Ordinal);
        Assert.Contains("- … and 40 more in the job log.", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Not shown here", body, StringComparison.Ordinal);
    }

    [Fact]
    public void ValuesAreCutAt200()
    {
        string name = new('a', 300);
        string body = Body(Result([Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest(name))]));

        Assert.Contains("`" + new string('a', 199) + "…`", body, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('a', 200), body, StringComparison.Ordinal);

        // Never inside a surrogate pair.
        string emoji = new string('a', 198) + "😀" + "tail";
        Assert.Contains("`" + new string('a', 198) + "…`", Body(Result([Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest(emoji))])), StringComparison.Ordinal);
    }

    [Fact]
    public void ALongHintValueHasNoHint()
    {
        // A deleted test gets a config hint naming it: over 200 code units it would no longer be exact.
        string Rendered(string name) =>
            Body(Result([Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest(name), [OnBase("tests/A.cs")])]));

        Assert.Contains("To suppress", Rendered(new string('a', 150)), StringComparison.Ordinal);
        Assert.DoesNotContain("To suppress", Rendered(new string('a', 250)), StringComparison.Ordinal);
    }

    // ---- Suppressed (§5.5) ----

    [Fact]
    public void SuppressionsAddedInThisChangeAreOpen()
    {
        string body = Body(CheckResultSamples.All["problem2-hollowed"]);

        int added = body.IndexOf("#### ⚠️ Suppressions added in this change (1)\n\n⚠️ XP001 `", StringComparison.Ordinal);
        Assert.True(added > 0 && added < body.IndexOf("#### ❌ Blocking", StringComparison.Ordinal));
        Assert.DoesNotContain("<details>", body[..body.IndexOf("#### ❌ Blocking", StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    [Fact]
    public void SuppressionsAddedInThisChangeSurviveTruncation()
    {
        string message = new string('&', 190) + ".";
        CheckResult result = Result(
            [.. Enumerable.Range(1, 400).Select(i => Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest($"T.Case{i:D3}"), message: message, evidence: [message, message]))],
            suppressed: [Finding(RuleIds.AssertionRemoved, PolicyLevel.Block, FactsTest("T.Hidden"), suppression: Suppression("trust me", addedInChange: true))]);

        string body = Body(result);

        Assert.Contains("> Not shown here:", body, StringComparison.Ordinal);
        Assert.Contains("#### ⚠️ Suppressions added in this change (1)", body, StringComparison.Ordinal);
        Assert.Contains("Suppressed inline at `tests/A.cs:5`: `trust me`", body, StringComparison.Ordinal);
        Assert.InRange(body.Length, 1, CommentReport.BodyBudget);
    }

    [Fact]
    public void OlderSuppressionsAreCollapsed()
    {
        CheckResult result = Result(
            [],
            suppressed: [Finding(RuleIds.AssertionRemoved, PolicyLevel.Block, FactsTest("T.Old"), suppression: Suppression("old", addedInChange: false))]);

        string body = Body(result);

        Assert.Contains("#### 🔕 Suppressed (1)\n\n<details><summary>Show 1</summary>\n\n🔕 XP001 `T.Old`", body, StringComparison.Ordinal);
        Assert.DoesNotContain("Suppressions added in this change", body, StringComparison.Ordinal);
        Assert.Contains("**1 suppressed.**", body, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOlderSuppressedRuleIdCantStartACodeBlock()
    {
        CheckResult result = Result(
            [],
            suppressed: [Finding("    XP001", PolicyLevel.Block, FactsTest("T.Old"), suppression: Suppression("old", addedInChange: false))]);

        string body = Body(result);

        Assert.Contains("<summary>Show 1</summary>\n\n🔕     XP001 `T.Old`", body, StringComparison.Ordinal);
        Assert.DoesNotContain("\n    XP001", body, StringComparison.Ordinal);
    }

    [Fact]
    public void AnEvidenceTextCantStartACodeBlock()
    {
        CheckResult result = Result(
            [Finding(RuleIds.AssertionRemoved, PolicyLevel.Block, FactsTest("T.Case"), evidence: ["    <b>x</b>.", "    "])]);

        string body = Body(result);

        Assert.Contains("\n- &lt;b&gt;x&lt;/b&gt;\\.⁠\n", body + "\n", StringComparison.Ordinal);
        Assert.DoesNotContain("-     ", body, StringComparison.Ordinal);
        Assert.DoesNotContain("\n- \n", body + "\n", StringComparison.Ordinal);
    }

    [Fact]
    public void TheReasonIsACodeSpan()
    {
        CheckResult result = Result(
            [],
            suppressed: [Finding(RuleIds.AssertionRemoved, PolicyLevel.Block, FactsTest("T.Old"), suppression: Suppression("see #12 @team <b>", addedInChange: true))]);

        Assert.Contains(": `see #12 @team <b>`", Body(result), StringComparison.Ordinal);
    }

    [Fact]
    public void OlderSuppressedIsLeftOutWhenEmpty() =>
        Assert.DoesNotContain("🔕", Body(CheckResultSamples.All["problem2-hollowed"]), StringComparison.Ordinal);

    // ---- Check notes (§5.2) ----

    [Fact]
    public void CheckNotesShowWarningsAndErrors()
    {
        CheckResult result = Result(
            [Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest("T.A"))],
            diagnostics:
            [
                new Diagnostic(DiagnosticCodes.RuleFailed, DiagnosticSeverity.Warning, "XP001 failed (InvalidOperationException); its findings are left out."),
                new Diagnostic(DiagnosticCodes.RuleSkipped, DiagnosticSeverity.Info, "No test results: skipped XP005."),
            ]);

        string body = Body(result);

        Assert.Contains($"\n> ⚠️ XP001 failed \\(InvalidOperationException\\); its findings are left out\\.{J}\n", body, StringComparison.Ordinal);
        Assert.DoesNotContain("skipped XP005", body, StringComparison.Ordinal);
        Assert.Contains("### ⚠️ Xping: check incomplete", body, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckNotesAreCapped()
    {
        CheckResult result = Result(
            [Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest("T.A"))],
            diagnostics: [.. Enumerable.Range(1, 13).Select(i => new Diagnostic(DiagnosticCodes.CaseIdUnsafe, DiagnosticSeverity.Warning, $"Note {i}"))]);

        string body = Body(result);

        Assert.Equal(10, Count(body, "> ⚠️ Note "));
        Assert.Contains("<br>\n> … and 3 more notes in the job log.\n", body, StringComparison.Ordinal);
    }

    // ---- Hints (§5.4) ----

    [Fact]
    public void HintsOnlyForWarnAndBlock()
    {
        Assert.DoesNotContain("To suppress", Body(Result([Finding(RuleIds.FingerprintMissing, PolicyLevel.Info, FactsTest("T.A"), [OnHead("tests/A.cs")])])), StringComparison.Ordinal);
        Assert.Contains(
            "<sub>To suppress: add `xping:ignore XP008: <why>` to the test.</sub>",
            Body(Result([Finding(RuleIds.FingerprintMissing, PolicyLevel.Warn, FactsTest("T.A"), [OnHead("tests/A.cs")])])),
            StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public void HintsMatchTheTextReport(string name)
    {
        CheckResult result = CheckResultSamples.All[name];
        string[] text = [.. TextFixtures.Lines(TextFixtures.Render(result)).Select(line => line.Trim()).Where(line => line.StartsWith("To suppress:", StringComparison.Ordinal))];
        string[] comment = [.. HintPattern().Matches(Body(result)).Select(match => match.Groups[1].Value)];

        // A truncated comment shows the first of them.
        Assert.Equal(text.Take(comment.Length), comment);
        Assert.Equal(name == "oversized", comment.Length < text.Length);
    }

    // ---- Other bodies (§6) ----

    [Fact]
    public void TheCleanBodyHasNoSections()
    {
        CheckResult result = Result([], inputs: Inputs(head: true));

        CommentBody body = CommentReport.Render(result, CiProvider.GitHub);

        Assert.Equal(CommentKind.Clean, body.Kind);
        Assert.Equal(
            "<!-- xping:check -->\n### ✅ Xping: no findings\n\n<sub>Head `9a8b7c6` (`feature`) against `main` `4f1c2a9`. Nothing to report.</sub>\n\n" + Footer,
            body.Markdown);
    }

    [Fact]
    public void TheErrorBodyNamesTheExitCode()
    {
        CommentBody body = CommentReport.Render(CheckResultSamples.All["error-config"], CiProvider.GitHub);
        Assert.Equal(CommentKind.Error, body.Kind);
        Assert.Contains(
            "### ❌ Xping: check failed\n\nInvalid input (exit 2) on head `c3d4e5f`. The job log has the details. Earlier findings in this comment are out of date.\n\n> ❌ `.xping.yml:3:1`: ",
            body.Markdown,
            StringComparison.Ordinal);

        CheckResult crashed = Error(ExitCodes.InternalError, Inputs(head: true));
        Assert.Contains("Internal error (exit 70) on head `9a8b7c6`.", Body(crashed), StringComparison.Ordinal);
    }

    [Fact]
    public void AnErrorWithoutAHeadHasNoSha() =>
        Assert.Contains(
            "\n\nInvalid input (exit 2). The job log has the details.",
            Body(Error(ExitCodes.InputError, CheckInputs.Empty)),
            StringComparison.Ordinal);

    [Fact]
    public void ANoteAloneHasItsSummaryLine()
    {
        CheckResult result = Result(
            [],
            diagnostics: [new Diagnostic(DiagnosticCodes.RuleFailed, DiagnosticSeverity.Warning, "XP001 failed.")]);

        CommentBody body = CommentReport.Render(result, CiProvider.GitHub);

        Assert.Equal(CommentKind.Report, body.Kind);
        Assert.Contains("### ⚠️ Xping: check incomplete\n\n**No findings; 1 check note.**\n", body.Markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void OtherWarningsAloneAreClean()
    {
        CheckResult result = Result([], diagnostics: [new Diagnostic(DiagnosticCodes.CaseIdUnsafe, DiagnosticSeverity.Warning, "Unsafe.")]);

        CommentBody body = CommentReport.Render(result, CiProvider.GitHub);

        Assert.Equal(CommentKind.Clean, body.Kind);
        Assert.Contains($"\n\n> ⚠️ Unsafe\\.{J}\n\n", body.Markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void TheBodyHasNoTiming()
    {
        CheckResult result = CheckResultSamples.All["problem1-timeout"];
        CheckResult later = result with { Timing = new CheckTiming(DateTimeOffset.UnixEpoch, 99_999, [new StageTiming("rules", 99_999)]) };

        Assert.Equal(Body(result), Body(later));
        Assert.Equal(Body(result), Body(result with { Timing = null }));
    }

    [Theory]
    [MemberData(nameof(Goldens))]
    public void TheMarkerIsTheFirstLine(string name) =>
        Assert.StartsWith(CommentReport.Marker + "\n### ", Body(CheckResultSamples.All[name]), StringComparison.Ordinal);

    [Fact]
    public void AzureDevOpsBreaksLinesWithANewline()
    {
        string github = Body(CheckResultSamples.All["problem2-hollowed"], CiProvider.GitHub);
        string azure = Body(CheckResultSamples.All["problem2-hollowed"], CiProvider.AzureDevOps);

        Assert.DoesNotContain("<br>", azure, StringComparison.Ordinal);
        Assert.Equal(github.Replace("<br>\n", "\n", StringComparison.Ordinal), azure);
    }

    // ---- Helpers ----

    private static void AssertEveryAtIsJoined(string plain)
    {
        for (int i = plain.IndexOf('@', StringComparison.Ordinal); i >= 0; i = plain.IndexOf('@', i + 1))
            Assert.Equal(WordJoiner, plain[i + 1]);
    }

    private static int ShownEntries(string body) =>
        Enumerable.Range(1, 400).TakeWhile(i => body.Contains($"Post_Entry{i:D3}_", StringComparison.Ordinal)).Count();

    private static ReportedFinding Expectation(string test, string? classUnderTest, PolicyLevel level = PolicyLevel.Info)
    {
        Dictionary<string, EvidenceValue> data = new(StringComparer.Ordinal) { ["oldText"] = EvidenceValue.Of("1") };
        if (classUnderTest is not null)
            data["classUnderTest"] = EvidenceValue.Of(classUnderTest);
        return Finding(RuleIds.ExpectationChanged, level, FactsTest(test), [OnHead("tests/E.cs")]) with
        {
            Evidence = [new ReportedEvidence("expectedValueChanged", EvidenceSource.Diff, data, "`1` → `2`.")],
        };
    }

    private static ReportedSuppression Suppression(string reason, bool addedInChange) =>
        new(SuppressionSource.Inline, [RuleIds.AssertionRemoved], reason, "tests/A.cs", 5, AddedInChange: addedInChange);

    private static CheckInputs Inputs(bool head) =>
        head
            ? new CheckInputs
            {
                Provider = CiProvider.GitHub,
                PullRequest = new PullRequestInput(7, "main", "feature"),
                Base = new BaseInput(BaseSha, "main"),
                Head = new HeadInput(HeadSha, "refs/pull/7/merge"),
            }
            : CheckInputs.Empty;

    private static CheckResult Error(int exitCode, CheckInputs inputs) =>
        Result([], inputs: inputs, diagnostics: [new Diagnostic(DiagnosticCodes.ConfigInvalid, DiagnosticSeverity.Error, "Bad.")]) with
        {
            Outcome = CheckOutcome.Error,
            ExitCode = exitCode,
            Policy = null,
        };

    // Every frame string from the result is `value`: 12 notes, 200 signals, 12 added suppressions.
    private static CheckResult FullFrame(string value, IReadOnlyList<ReportedFinding> findings)
    {
        ReportedSuppression suppression = new(SuppressionSource.Inline, [value], value, value, 85, AddedInChange: true);
        ReportedFinding added = Finding(value, PolicyLevel.Block, FactsTest(value), [OnBase(value, headPath: value + "x")], message: value, suppression: suppression);

        return Result(
            findings,
            suppressed: [.. Enumerable.Repeat(added, 12)],
            policy: new PolicySummary(Authorship.Agent, AppliedPolicy.Agent, [.. Enumerable.Repeat(new PolicySignal("kind", value), 200)]),
            inputs: new CheckInputs
            {
                PullRequest = new PullRequestInput(7, value, value),
                Base = new BaseInput(value, value),
                Head = new HeadInput(value, value),
                Changes = new ChangeCounts(1000, 1000),
            },
            diagnostics: [.. Enumerable.Repeat(new Diagnostic(DiagnosticCodes.RuleFailed, DiagnosticSeverity.Warning, value, value, 1000, 1000), 12)]) with
        {
            Producer = new ProducerInfo("xping", value),
        };
    }

    // A rule ID, rule title, name, path, headPath, SHA, branch, classUnderTest, reason, signal,
    // evidence text, diagnostic message and diagnostic file, all hostile.
    private static CheckResult HostileResult()
    {
        ReportedFinding block = Finding(
            Hostile,
            PolicyLevel.Block,
            FactsTest(Hostile),
            [OnBase(HostilePath, headPath: HostilePath + "x")],
            message: Hostile,
            evidence: [Hostile]) with
        {
            Title = Hostile,
        };

        ReportedFinding expectation = Expectation(Hostile, Hostile);
        ReportedSuppression reason = new(SuppressionSource.Config, [RuleIds.AssertionRemoved], Hostile, HostilePath, 3, AddedInChange: true);
        ReportedSuppression older = reason with { AddedInChange = false };

        return Result(
            [block, expectation],
            suppressed:
            [
                Finding(RuleIds.AssertionRemoved, PolicyLevel.Block, FactsTest(Hostile), [OnHead(HostilePath)], message: Hostile, suppression: reason),
                Finding(RuleIds.AssertionRemoved, PolicyLevel.Block, FactsTest(Hostile), [OnHead(HostilePath)], message: Hostile, suppression: older),
            ],
            policy: new PolicySummary(Authorship.Human, AppliedPolicy.Base, [new PolicySignal("kind", Hostile)]),
            inputs: new CheckInputs
            {
                PullRequest = new PullRequestInput(7, Hostile, Hostile),
                Base = new BaseInput(Hostile, Hostile),
                Head = new HeadInput(Hostile, Hostile),
            },
            diagnostics: [new Diagnostic(DiagnosticCodes.CaseIdUnsafe, DiagnosticSeverity.Warning, Hostile, Hostile, 4, 2)]);
    }

    [GeneratedRegex("<summary>(.*?)</summary>")]
    private static partial Regex SummaryPattern();

    [GeneratedRegex("<sub>(To suppress: .*?)</sub>")]
    private static partial Regex HintPattern();
}
