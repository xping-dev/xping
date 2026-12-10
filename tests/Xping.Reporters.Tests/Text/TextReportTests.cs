// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Runs;
using Xping.Reporters.Json;
using Xping.Reporters.Layout;
using Xping.Reporters.Tests.Json;
using Xping.Reporters.Text;
using static Xping.Reporters.Tests.Text.TextFixtures;

namespace Xping.Reporters.Tests.Text;

/// <summary>The text layout, part by part (Spec 034 §4–§7).</summary>
public sealed class TextReportTests
{
    private static readonly ReportGlyphs G = ReportGlyphs.Unicode;
    private const string TestFile = "tests/Shop.Tests/CartTests.cs";

    // ---- Terminal safety (§7) ----

    [Fact]
    public void TheHostileClaimPrintsAsPlainText()
    {
        CheckResult result = CheckResultSamples.All["hostile-claim"];
        string text = Render(result);

        Assert.Contains("      " + result.Findings[0].Message, Lines(text));
        Assert.Contains("<script>alert(1)</script> [x](http://evil.example) @team **bold**", result.Findings[0].Message, StringComparison.Ordinal);
        Assert.All(text, c => Assert.True(c == '\n' || c >= 0x20, $"U+{(int)c:X4} in the report"));
        Assert.DoesNotContain(Esc, text, StringComparison.Ordinal);
        Assert.DoesNotContain(LineSeparator, text, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryValueIsMadePrintable()
    {
        string bad = "a" + Esc + Rlo + LineSeparator + "b";
        ReportedFinding finding = Finding(
            RuleIds.TestSkipped,
            PolicyLevel.Warn,
            FactsTest("Name_" + bad),
            [OnHead("tests/" + bad + ".cs")],
            message: "Message " + bad + ".",
            evidence: ["Evidence " + bad + "."]);
        ReportedFinding suppressed = Finding(
            RuleIds.AssertionRemoved,
            PolicyLevel.Block,
            FactsTest("Other"),
            [OnHead(TestFile)],
            suppression: new ReportedSuppression(SuppressionSource.Inline, [RuleIds.AssertionRemoved], "Reason " + bad, TestFile, 9));
        CheckResult result = Result(
            [finding],
            [suppressed],
            new PolicySummary(Authorship.Human, AppliedPolicy.Base, [new PolicySignal("kind", "Signal " + bad + ".")]),
            new CheckInputs
            {
                Repository = "acme/" + bad,
                PullRequest = new PullRequestInput(1, "main", "branch-" + bad),
                Base = new BaseInput("1234567890", "main"),
                Head = new HeadInput("abcdef1234"),
            });

        string text = Render(result);

        foreach (string where in new[] { "`Name_a???b`", "tests/a???b.cs:10", "Message a???b.", "Evidence a???b.", "Reason a???b", "Signal a???b", "acme/a???b", "branch-a???b" })
            Assert.Contains(where, text, StringComparison.Ordinal);
        Assert.DoesNotContain(Esc, text, StringComparison.Ordinal);
        Assert.DoesNotContain(Rlo, text, StringComparison.Ordinal);
        Assert.DoesNotContain(LineSeparator, text, StringComparison.Ordinal);
    }

    // ---- Sections (§4.1, §6.2) ----

    [Fact]
    public void SectionsFollowTheLevelOrder()
    {
        CheckResult result = Result(
        [
            Finding(RuleIds.FingerprintMissing, PolicyLevel.Info, FactsTest("A")),
            Finding(RuleIds.ExpectationChanged, PolicyLevel.Info, FactsTest("B")),
            Finding(RuleIds.FailureTriage, PolicyLevel.Info, ResultsTest("C", "key:C")),
            Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest("D")),
            Finding(RuleIds.AssertionRemoved, PolicyLevel.Block, FactsTest("E")),
        ]);

        string[] lines = Lines(Render(result));

        int[] order =
        [
            Array.IndexOf(lines, $"{G.Fail} Blocking (1)"),
            Array.IndexOf(lines, $"{G.Warning} Warnings (1)"),
            Array.IndexOf(lines, $"{G.Fail} Failing tests (1)"),
            Array.IndexOf(lines, $"{G.Info} Expectations changed (1)"),
            Array.IndexOf(lines, $"{G.Info} Info (1)"),
        ];
        Assert.All(order, index => Assert.True(index > 0));
        Assert.Equal(order.Order(), order);
    }

    [Fact]
    public void Xp005AtInfoIsFailingTests()
    {
        string text = Render(Result([Finding(RuleIds.FailureTriage, PolicyLevel.Info, ResultsTest("T", "key:T"), [OnHead(TestFile)])]));

        Assert.Contains($"{G.Fail} Failing tests (1)\n\n    {G.Fail} `T`  {TestFile}:10\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("  XP005 ", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Xp005ReadAtWarnIsAWarning()
    {
        ReportedFinding finding = Finding(RuleIds.FailureTriage, PolicyLevel.Warn, ResultsTest("T", "key:T"));

        string text = Render(Result([finding]));

        Assert.Equal(ReportSectionKind.Warnings, ReportSections.KindOf(finding));
        Assert.Contains($"{G.Warning} Warnings (1)\n\n  XP005 {finding.Title}\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Failing tests", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Xp009AtInfoIsExpectationsChanged()
    {
        string text = Render(Result([Finding(RuleIds.ExpectationChanged, PolicyLevel.Info, FactsTest("T"))]));

        Assert.Contains($"{G.Info} Expectations changed (1)\n\n    {G.Info} `T`\n", text, StringComparison.Ordinal);
        Assert.Contains("Passed: 1 expectation changed. Exit 0.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Xp009RaisedToBlockIsBlocking()
    {
        ReportedFinding finding = Finding(RuleIds.ExpectationChanged, PolicyLevel.Block, FactsTest("T"));

        string text = Render(Result([finding]));

        Assert.Contains($"{G.Fail} Blocking (1)\n\n  XP009 {finding.Title}\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Expectations changed", text, StringComparison.Ordinal);
        Assert.Contains("Blocked: 1 blocking. Exit 1.", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(PolicyLevel.Block, "Blocked: 1 blocking, 1 info. Exit 1.")]
    [InlineData(PolicyLevel.Warn, "Passed with warnings: 1 warning, 1 info. Exit 0.")]
    [InlineData(PolicyLevel.Info, "Passed: 2 info. Exit 0.")]
    public void TheSummaryAlwaysAgreesWithTheOutcome(PolicyLevel level, string summary)
    {
        // A rule that is usually info, raised: counted by its level, as the outcome is.
        CheckResult result = Result(
        [
            Finding(RuleIds.FingerprintMissing, level, FactsTest("A")),
            Finding(RuleIds.FingerprintMissing, PolicyLevel.Info, FactsTest("B")),
        ]);

        Assert.Contains("\n" + summary + "\n", Render(result), StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnknownRuleIsShownByItsTitle()
    {
        using FileStream stream = File.OpenRead(CheckResultSamples.PathOf("future-minor"));
        CheckResult result = CheckResultReader.Read(stream).Result!;
        ReportedFinding unknown = Assert.Single(result.Findings, finding => finding.RuleId == "XP099");

        string text = Render(result);

        Assert.Contains("\n  XP099 Assertion moved to an unchecked helper\n", text, StringComparison.Ordinal);
        Assert.Contains("      " + unknown.Message + "\n", text, StringComparison.Ordinal);
    }

    // ---- Hints (§4.3, §6.2) ----

    [Fact]
    public void HintsAreInlineForATestOnHead()
    {
        ReportedFinding finding = Finding(RuleIds.AssertionRemoved, PolicyLevel.Block, FactsTest("T"), [OnHead(TestFile)]);

        Assert.Equal(new InlineHint("XP001"), SuppressionHints.For(finding));
        Assert.Contains("\n      To suppress: add `xping:ignore XP001: <why>` to the test.\n", Render(Result([finding])), StringComparison.Ordinal);
    }

    [Fact]
    public void HintsUseConfigForADeletedTest()
    {
        ReportedFinding withFingerprint = Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest("A", "7d1c9e2a"), [OnBase(TestFile)]);
        ReportedFinding withoutFingerprint = Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest("Shop.CartTests.B"), [OnBase(TestFile)]);

        string text = Render(Result([withFingerprint, withoutFingerprint]));

        Assert.Contains(
            "To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP003], test: \"fp:7d1c9e2a\", reason: \"<why>\" }` (applies once merged).",
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            "To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP003], test: \"Shop.CartTests.B\", reason: \"<why>\" }` (applies once merged).",
            text,
            StringComparison.Ordinal);
    }

    [Fact]
    public void HintsUseConfigForXp005()
    {
        ReportedFinding finding = Finding(RuleIds.FailureTriage, PolicyLevel.Warn, ResultsTest("Shop.CartTests.C", "key:C"), [OnHead(TestFile)]);

        Assert.Equal(new ConfigTestHint("XP005", "Shop.CartTests.C", appliesOnceMerged: false), SuppressionHints.For(finding));
        Assert.Contains(
            "To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP005], test: \"Shop.CartTests.C\", reason: \"<why>\" }`.\n",
            Render(Result([finding])),
            StringComparison.Ordinal);
    }

    [Fact]
    public void FileSubjectsGetAPathHint()
    {
        ReportedFinding finding = Finding(
            RuleIds.PipelineWeakened, PolicyLevel.Block, new ReportedFileSubject(".github/workflows/ci.yml"), [new FindingLocation(".github/workflows/ci.yml", LocationSide.Head)]);

        string text = Render(Result([finding]));

        Assert.Contains($"    {G.Fail} `.github/workflows/ci.yml`  .github/workflows/ci.yml\n", text, StringComparison.Ordinal);
        Assert.Contains(
            "To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP010], path: \".github/workflows/ci.yml\", reason: \"<why>\" }` (applies once merged).",
            text,
            StringComparison.Ordinal);
    }

    [Fact]
    public void AFileFindingWithoutALocationHasNoHint()
    {
        ReportedFinding finding = Finding(RuleIds.PipelineWeakened, PolicyLevel.Block, new ReportedFileSubject(".github/workflows/ci.yml"));

        Assert.Null(SuppressionHints.For(finding));
        Assert.DoesNotContain("To suppress", Render(Result([finding])), StringComparison.Ordinal);
    }

    [Fact]
    public void AValuePrintableChangesHasNoHint()
    {
        ReportedFinding name = Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest("adds" + Zwj + "item"), [OnBase(TestFile)]);
        string tabbed = "config/a" + (char)9 + "b.yml";
        ReportedFinding path = Finding(RuleIds.PipelineWeakened, PolicyLevel.Block, new ReportedFileSubject(tabbed), [OnHead(tabbed)]);

        Assert.Null(SuppressionHints.For(name));
        Assert.Null(SuppressionHints.For(path));
        Assert.DoesNotContain("To suppress", Render(Result([name, path])), StringComparison.Ordinal);
    }

    [Fact]
    public void AHintWithALogCommandHasNoHint()
    {
        // Printable breaks both (Spec 036 §8), so a pasted value would no longer match.
        ReportedFinding name = Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest("Shop.##vso[task.complete]T"), [OnBase(TestFile)]);
        ReportedFinding path = Finding(
            RuleIds.PipelineWeakened, PolicyLevel.Block, new ReportedFileSubject("::error::x.yml"), [OnHead("::error::x.yml")]);

        Assert.Null(SuppressionHints.For(name));
        Assert.Null(SuppressionHints.For(path));

        string text = Render(Result([name, path]));
        Assert.DoesNotContain("To suppress", text, StringComparison.Ordinal);
        Assert.DoesNotContain("##vso[", text, StringComparison.Ordinal);
    }

    [Fact]
    public void InfoFindingsHaveNoHint()
    {
        ReportedFinding finding = Finding(RuleIds.FingerprintMissing, PolicyLevel.Info, FactsTest("T"), [OnHead(TestFile)]);

        Assert.NotNull(SuppressionHints.For(finding));
        Assert.DoesNotContain("To suppress", Render(Result([finding])), StringComparison.Ordinal);
    }

    [Fact]
    public void AgentRunsHaveNoHint()
    {
        ReportedFinding finding = Finding(RuleIds.AssertionRemoved, PolicyLevel.Block, FactsTest("T"), [OnHead(TestFile)]);

        string text = Render(Result([finding], policy: new PolicySummary(Authorship.Agent, AppliedPolicy.Agent, [])));

        Assert.DoesNotContain("To suppress", text, StringComparison.Ordinal);
        Assert.DoesNotContain("To suppress", Render(CheckResultSamples.All["problem2-hollowed"]), StringComparison.Ordinal);
    }

    [Fact]
    public void HintsNeverHoldAReason()
    {
        CheckResult result = Result(
        [
            Finding(RuleIds.AssertionRemoved, PolicyLevel.Block, FactsTest("A"), [OnHead(TestFile)], message: "Assertion removed; reason: legacy."),
            Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest("B"), [OnBase(TestFile)], message: "Skipped as flaky."),
            Finding(RuleIds.PipelineWeakened, PolicyLevel.Block, new ReportedFileSubject("ci.yml"), [OnHead("ci.yml")]),
        ]);

        string[] hints = [.. Lines(Render(result)).Where(line => line.Contains("To suppress", StringComparison.Ordinal))];

        Assert.Equal(3, hints.Length);
        Assert.All(hints, hint => Assert.Contains("<why>", hint, StringComparison.Ordinal));
        Assert.All(hints, hint => Assert.DoesNotContain("legacy", hint, StringComparison.Ordinal));
        Assert.All(hints, hint => Assert.DoesNotContain("flaky", hint, StringComparison.Ordinal));
    }

    [Fact]
    public void ConfigHintTestValuesAreQuoted()
    {
        const string name = "Shop.Tests.Says(\"a\\b: c #d\")";
        ReportedFinding finding = Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest(name), [OnBase(TestFile)]);

        Assert.Contains(
            "`- { rules: [XP003], test: \"Shop.Tests.Says(\\\"a\\\\b: c #d\\\")\", reason: \"<why>\" }`",
            Render(Result([finding])),
            StringComparison.Ordinal);
    }

    [Fact]
    public void HintValuesKeepNonAscii()
    {
        ReportedFinding finding = Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest("Größe_Berechnung"), [OnBase(TestFile)]);

        string text = Render(Result([finding]), ReportGlyphs.Ascii);

        Assert.Contains("    ! `Gr??e_Berechnung`  ", text, StringComparison.Ordinal);
        Assert.Contains("test: \"Größe_Berechnung\"", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("config/*.yml")]
    [InlineData("config/a?.yml")]
    [InlineData("config/{a}.yml")]
    [InlineData("config/!a.yml")]
    public void NoPathHintForGlobCharacters(string path)
    {
        ReportedFinding finding = Finding(RuleIds.PipelineWeakened, PolicyLevel.Block, new ReportedFileSubject(path), [OnHead(path)]);

        Assert.Null(SuppressionHints.For(finding));
        Assert.DoesNotContain("To suppress", Render(Result([finding])), StringComparison.Ordinal);
    }

    [Fact]
    public void ThePathHintUsesThePolicyPath()
    {
        ReportedFinding finding = Finding(
            RuleIds.PipelineWeakened, PolicyLevel.Block, new ReportedFileSubject("ci/new.yml"), [OnBase("ci/old.yml", 3, headPath: "ci/new.yml")]);

        string text = Render(Result([finding]));

        Assert.Equal(new ConfigPathHint("XP010", "ci/new.yml"), SuppressionHints.For(finding));
        Assert.Contains($"    {G.Fail} `ci/new.yml`  ci/old.yml:3 (base, now ci/new.yml)\n", text, StringComparison.Ordinal);
        Assert.Contains("path: \"ci/new.yml\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void NamesAreNotCut()
    {
        string name = "Shop.Tests." + new string('N', 109);
        Assert.Equal(120, name.Length);

        Assert.Contains($"`{name}`", Render(Result([Finding(RuleIds.AssertionRemoved, PolicyLevel.Block, FactsTest(name))])), StringComparison.Ordinal);
    }

    // ---- Header (§6.1) ----

    [Fact]
    public void TheErrorHeaderLeavesOutEmptyResults()
    {
        CheckResult error = CheckResultSamples.All["error-config"];
        CheckResult pass = Result([], inputs: new CheckInputs { Changes = new ChangeCounts(2, 0) });

        Assert.Empty(error.Inputs.Results);
        Assert.DoesNotContain("Results:", Render(error), StringComparison.Ordinal);
        Assert.Contains("\n2 files changed, no test files. Results: none.\n", Render(pass), StringComparison.Ordinal);
    }

    public static TheoryData<Authorship?, AppliedPolicy?, bool, string?> PolicyCases() => new()
    {
        { Authorship.Agent, AppliedPolicy.Agent, true, "Agent policy: Signal one; Signal two." },
        { Authorship.Agent, AppliedPolicy.Base, true, "Agent PR, base policy (no agents overlay): Signal one; Signal two." },
        { Authorship.Unknown, AppliedPolicy.Base, false, "Authorship unknown: base policy." },
        { Authorship.Unknown, AppliedPolicy.Base, true, "Authorship unknown: base policy. Signals: Signal one; Signal two." },
        { null, AppliedPolicy.Base, false, "Authorship unknown: base policy." },
        { Authorship.Human, AppliedPolicy.Base, true, "Base policy: Signal one; Signal two." },
        { Authorship.Human, AppliedPolicy.Base, false, null },
        { Authorship.Agent, null, true, "Agent PR, base policy (no agents overlay): Signal one; Signal two." },
        { Authorship.Human, AppliedPolicy.Agent, true, "Agent policy: Signal one; Signal two." },
    };

    [Theory]
    [MemberData(nameof(PolicyCases))]
    public void EveryPolicyCaseHasText(Authorship? authorship, AppliedPolicy? applied, bool signals, string? expected)
    {
        var policy = new PolicySummary(
            authorship, applied, signals ? [new PolicySignal("a", "Signal one."), new PolicySignal("b", "Signal two")] : []);

        string[] header = Lines(Render(Result([], policy: policy)))[..3];

        Assert.Equal(["Run.", "Results: none.", expected ?? string.Empty], header);
    }

    public static TheoryData<CheckMode?, string, string> HeaderCases() => new()
    {
        { CheckMode.Ci, "pr", "Pull request #128 in acme/shop: base main 1a2b3c4, head agent/fees 5d6e7f8." },
        { CheckMode.Ci, "push", "Push to acme/shop: base 1a2b3c4, head main 5d6e7f8." },
        { CheckMode.Ci, "schedule", "Scheduled run to acme/shop: base 1a2b3c4, head main 5d6e7f8." },
        { CheckMode.Ci, "pr-event", "Pull request run to acme/shop: base 1a2b3c4, head main 5d6e7f8." },
        { CheckMode.Ci, "other", "Run to acme/shop: base 1a2b3c4, head main 5d6e7f8." },
        { null, "other", "Run to acme/shop: base 1a2b3c4, head main 5d6e7f8." },
        { CheckMode.Local, "local", "Local check: base origin/main 1a2b3c4 (fetched 3 days ago), head 5d6e7f8 plus uncommitted changes." },
        { CheckMode.Batch, "batch", "Batch analysis: base v1.4.0 1a2b3c4, head v1.5.0 5d6e7f8." },
        { CheckMode.Ci, "no-base", "Pull request #128 in acme/shop." },
        { CheckMode.Local, "no-base", "Local check." },
        { CheckMode.Ci, "no-repository", "Pull request #128: base main 1a2b3c4, head agent/fees 5d6e7f8." },
    };

    [Theory]
    [MemberData(nameof(HeaderCases))]
    public void TheHeaderMatchesTheMode(CheckMode? mode, string inputsCase, string expected)
    {
        const string baseSha = "1a2b3c4d5e6f";
        const string headSha = "5d6e7f8a9b0c";
        DateTimeOffset started = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        CheckInputs inputs = inputsCase switch
        {
            "pr" => new()
            {
                Repository = "acme/shop",
                Event = RunEvent.PullRequest,
                PullRequest = new PullRequestInput(128, "main", "agent/fees"),
                Base = new BaseInput(baseSha),
                Head = new HeadInput(headSha, "refs/pull/128/merge"),
            },
            "push" => Ci(RunEvent.Push),
            "schedule" => Ci(RunEvent.Scheduled),
            "pr-event" => Ci(RunEvent.PullRequest),
            "other" => Ci(RunEvent.Other),
            "local" => new()
            {
                Base = new BaseInput(baseSha, "origin/main", started.AddDays(-3).AddHours(-5)),
                Head = new HeadInput(headSha, WorkingTree: true),
            },
            "batch" => new() { Base = new BaseInput(baseSha, "v1.4.0"), Head = new HeadInput(headSha, "v1.5.0") },
            "no-base" => new() { Repository = mode == CheckMode.Ci ? "acme/shop" : null, PullRequest = new PullRequestInput(128) },
            "no-repository" => new()
            {
                PullRequest = new PullRequestInput(128, "main", "agent/fees"),
                Base = new BaseInput(baseSha),
                Head = new HeadInput(headSha),
            },
            _ => throw new ArgumentOutOfRangeException(nameof(inputsCase)),
        };

        CheckResult result = Result([], inputs: inputs, mode: mode, timing: new CheckTiming(started, 1000, []));

        Assert.Equal(expected, Lines(Render(result))[0]);

        static CheckInputs Ci(RunEvent runEvent) => new()
        {
            Repository = "acme/shop",
            Event = runEvent,
            Base = new BaseInput(baseSha),
            Head = new HeadInput(headSha, "main"),
        };
    }

    [Theory]
    [InlineData(30, "fetched under an hour ago")]
    [InlineData(-30, "fetched under an hour ago")]
    [InlineData(60, "fetched 1 hour ago")]
    [InlineData(47 * 60 + 59, "fetched 47 hours ago")]
    [InlineData(48 * 60, "fetched 2 days ago")]
    public void TheLocalLineShowsTheBaseAge(int minutes, string age)
    {
        DateTimeOffset started = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        CheckInputs inputs = new() { Base = new BaseInput("1a2b3c4d", "origin/main", started.AddMinutes(-minutes)), Head = new HeadInput("5d6e7f8a") };

        string line = Lines(Render(Result([], inputs: inputs, mode: CheckMode.Local, timing: new CheckTiming(started, 1000, []))))[0];

        Assert.Equal($"Local check: base origin/main 1a2b3c4 ({age}), head 5d6e7f8.", line);
    }

    [Fact]
    public void NoFetchedAtLeavesTheAgeOut()
    {
        DateTimeOffset started = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        CheckInputs withoutAge = new() { Base = new BaseInput("1a2b3c4d", "origin/main"), Head = new HeadInput("5d6e7f8a", WorkingTree: true) };
        CheckInputs withAge = withoutAge with { Base = new BaseInput("1a2b3c4d", "origin/main", started.AddDays(-3)) };

        string noFetchedAt = Lines(Render(Result([], inputs: withoutAge, mode: CheckMode.Local, timing: new CheckTiming(started, 1000, []))))[0];
        string noTiming = Lines(Render(Result([], inputs: withAge, mode: CheckMode.Local)))[0];

        Assert.Equal("Local check: base origin/main 1a2b3c4, head 5d6e7f8 plus uncommitted changes.", noFetchedAt);
        Assert.Equal(noFetchedAt, noTiming);
    }

    // ---- Suppressed, summary, diagnostics, timing (§6.3–§6.5) ----

    [Fact]
    public void SuppressionsAddedInThisChangeAreMarked()
    {
        string text = Render(CheckResultSamples.All["problem2-hollowed"]);

        Assert.Contains($"\n{G.Suppressed} Suppressed (1, 1 added in this change)\n\n", text, StringComparison.Ordinal);
        Assert.Contains(
            $"\n      {G.Warning} Suppressed inline at tests/Acme.Billing.Tests/FeeCalculatorTests.cs:16, added in this change: \"Currency is checked by CurrencyTests.\"\n",
            text,
            StringComparison.Ordinal);
        Assert.Contains("1 suppressed (1 added in this change). Exit 1.", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ZeroCountsAreLeftOut()
    {
        Assert.Contains("\nPassed with warnings: 1 warning. Exit 0.\n", Render(CheckResultSamples.All["problem1-timeout"]), StringComparison.Ordinal);
        Assert.Contains("\nPassed: no findings. Exit 0.\n", Render(Result([])), StringComparison.Ordinal);

        ReportedFinding suppressed = Finding(
            RuleIds.AssertionRemoved,
            PolicyLevel.Block,
            FactsTest("T"),
            suppression: new ReportedSuppression(SuppressionSource.Config, ["XP001"], "Why.", ".xping.yml", 4, Test: "T", AddedInChange: true));
        Assert.Contains("\nPassed: 1 suppressed (1 added in this change). Exit 0.\n", Render(Result([], [suppressed])), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ExitCodes.InputError, "Check failed: invalid input. Exit 2.")]
    [InlineData(ExitCodes.InternalError, "Check failed: internal error. Exit 70.")]
    public void TheSummaryNamesTheExitCode(int exitCode, string summary)
    {
        CheckResult result = CheckResults.Error(
            exitCode,
            CheckMode.Ci,
            CheckInputs.Empty,
            [DiagnosticCodes.Create(exitCode == ExitCodes.InputError ? DiagnosticCodes.ConfigInvalid : DiagnosticCodes.InternalError, "Broken.")],
            null,
            ProducerInfo.Xping("0.0.0"),
            MessageScrubber.PatternsOnly);

        Assert.Equal($"Run.\n\n{summary}\nDiagnostics: 1 error (on stderr).\n", Render(result));
    }

    private static readonly Diagnostic[] SomeDiagnostics =
    [
        DiagnosticCodes.Create(DiagnosticCodes.ConfigInvalid, "Unknown key `polcy`.", ".xping.yml", 3, 1),
        new("XPD010", DiagnosticSeverity.Warning, "Key ignored.", ".xping.yml", 7),
        new("XPD012", DiagnosticSeverity.Warning, "Base config unusable."),
        new("XPD029", DiagnosticSeverity.Info, "No test results: skipped XP005."),
    ];

    [Fact]
    public void DiagnosticsAreCountedOnStdout()
    {
        string text = Render(Result([], diagnostics: SomeDiagnostics));

        Assert.Contains("\nDiagnostics: 1 error, 2 warnings, 1 info (on stderr).\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Unknown key", text, StringComparison.Ordinal);
    }

    [Fact]
    public void DiagnosticsAreListedInAFile()
    {
        string text = Render(Result([], diagnostics: SomeDiagnostics), form: DiagnosticsForm.List);

        Assert.Contains(
            "\nDiagnostics (4)\n\n"
            + "  XPD009 .xping.yml:3:1: Unknown key `polcy`.\n"
            + "  XPD010 .xping.yml:7: Key ignored.\n"
            + "  XPD012 Base config unusable.\n"
            + "  XPD029 No test results: skipped XP005.\n\n"
            + "Passed: no findings. Exit 0.\n",
            text,
            StringComparison.Ordinal);
        Assert.DoesNotContain("on stderr", text, StringComparison.Ordinal);
    }

    [Fact]
    public void FailingTestsCountDistinctTests()
    {
        ReportedFinding linux = Finding(RuleIds.FailureTriage, PolicyLevel.Info, ResultsTest("T", "key:T"), [OnHead(TestFile)], evidence: ["Failed on linux."]);
        ReportedFinding windows = linux with { Id = "f-windows", Evidence = [.. Finding(RuleIds.FailureTriage, PolicyLevel.Info, null, evidence: ["Failed on windows."]).Evidence] };

        CheckResult result = Result([linux, windows]);
        string text = Render(result);

        Assert.Equal(1, ReportCounts.Of(result).FailingTests);
        Assert.Contains($"{G.Fail} Failing tests (1)\n", text, StringComparison.Ordinal);
        Assert.Equal(2, Lines(text).Count(line => line == $"    {G.Fail} `T`  {TestFile}:10"));
        Assert.Contains("\nPassed: 1 failing test. Exit 0.\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TimingNamesTheSlowestStageOverBudget()
    {
        CheckTiming timing = new(
            new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero),
            48_000,
            [new StageTiming("git", 5_000), new StageTiming("history", 31_000), new StageTiming("rules", 12_000)]);

        Assert.EndsWith("\nTook 48.0 s, over the 30 s budget (history 31.0 s).\n", Render(Result([], timing: timing)), StringComparison.Ordinal);
        Assert.EndsWith("\nTook 6.2 s.\n", Render(Result([], timing: timing with { DurationMs = 6_182 })), StringComparison.Ordinal);
        Assert.EndsWith("\nTook 30.0 s.\n", Render(Result([], timing: timing with { DurationMs = 30_000 })), StringComparison.Ordinal);
    }

    [Fact]
    public void TheOverBudgetLineUsesTheBudgetConstant()
    {
        long budget = (long)CheckBudget.Total.TotalMilliseconds;
        CheckTiming timing = new(
            new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero), budget, [new StageTiming("history", budget)]);

        Assert.DoesNotContain("budget", Render(Result([], timing: timing)), StringComparison.Ordinal);
        Assert.Contains(
            $", over the {(long)CheckBudget.Total.TotalSeconds} s budget (history ",
            Render(Result([], timing: timing with { DurationMs = budget + 1 })),
            StringComparison.Ordinal);
    }

    [Fact]
    public void NoTimingNoTimingLine()
    {
        string text = Render(Result([]));

        Assert.DoesNotContain("Took", text, StringComparison.Ordinal);
        Assert.EndsWith("\nPassed: no findings. Exit 0.\n", text, StringComparison.Ordinal);
    }
}
