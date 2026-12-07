// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Runs;
using Xping.Reporters.Comment;
using Xping.Reporters.Summary;
using Xping.Reporters.Tests.Json;
using Xping.Session.Models.Runs;
using static Xping.Reporters.Tests.Comment.CommentFixtures;
using static Xping.Reporters.Tests.Text.TextFixtures;

namespace Xping.Reporters.Tests.Summary;

/// <summary>The Markdown job summary (Spec 036 §5).</summary>
public sealed class SummaryReportTests
{
    private const string BaseSha = "4f1c2a9e8b7d6c5b4a3f2e1d0c9b8a7f6e5d4c3b";
    private const string HeadSha = "9a8b7c6d5e4f3a2b1c0d9e8f7a6b5c4d3e2f1a0b";

    public static TheoryData<string> Summaries() => [.. SummaryGoldenTests.SummaryNames];

    [Theory]
    [MemberData(nameof(Summaries))]
    public void TheSummaryHasNoMarker(string name)
    {
        string summary = SummaryReport.Render(CheckResultSamples.All[name], CiProvider.GitHub);

        Assert.StartsWith("### ", summary, StringComparison.Ordinal);
        Assert.DoesNotContain(CommentReport.Marker, summary, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(RunEvent.Push, "acme/shop", "Push to `acme/shop`.")]
    [InlineData(RunEvent.Push, null, "Push.")]
    [InlineData(RunEvent.MergeQueue, "acme/shop", "Merge queue run in `acme/shop`.")]
    [InlineData(RunEvent.MergeQueue, null, "Merge queue run.")]
    [InlineData(RunEvent.Scheduled, "acme/shop", "Scheduled run in `acme/shop`.")]
    [InlineData(RunEvent.Scheduled, null, "Scheduled run.")]
    [InlineData(RunEvent.Manual, "acme/shop", "Manual run in `acme/shop`.")]
    [InlineData(RunEvent.Manual, null, "Manual run.")]
    [InlineData(RunEvent.WorkflowRun, "acme/shop", "Workflow run in `acme/shop`.")]
    [InlineData(RunEvent.WorkflowRun, null, "Workflow run.")]
    [InlineData(RunEvent.PullRequest, "acme/shop", "Pull request run in `acme/shop`.")]
    [InlineData(RunEvent.PullRequest, null, "Pull request run.")]
    [InlineData(null, "acme/shop", "Run in `acme/shop`.")]
    [InlineData(null, null, "Run.")]
    public void TheHeaderNamesTheEvent(RunEvent? runEvent, string? repository, string sentence)
    {
        CheckResult result = Blocked(new CheckInputs { Event = runEvent, Repository = repository, Head = new HeadInput(HeadSha, "main") });

        Assert.Contains($"\n\n<sub>{sentence} Head `9a8b7c6` (`main`).", Render(result), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("acme/shop", "Pull request #128 in `acme/shop`.")]
    [InlineData(null, "Pull request #128.")]
    public void TheHeaderNamesThePullRequest(string? repository, string sentence)
    {
        CheckResult result = Blocked(PullRequestInputs(repository));

        Assert.Contains(
            $"\n\n<sub>{sentence} Head `9a8b7c6` (`feature`) against `main` `4f1c2a9`.",
            Render(result),
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheRepositoryIsACodeSpan()
    {
        CheckResult result = Blocked(PullRequestInputs("@team/`x`"));

        Assert.Contains("Pull request #128 in `` @team/`x` ``.", Render(result), StringComparison.Ordinal);
    }

    [Fact]
    public void OutsideCiThereIsNoSentence()
    {
        CheckResult result = Blocked(PullRequestInputs("acme/shop")) with { Mode = CheckMode.Local };

        Assert.Contains("\n\n<sub>Head `9a8b7c6`", Render(result), StringComparison.Ordinal);
        Assert.DoesNotContain("Pull request #128", Render(result), StringComparison.Ordinal);
    }

    [Fact]
    public void ACleanSummaryIsWritten()
    {
        CheckResult result = Result([], inputs: PullRequestInputs("acme/shop"));

        Assert.Equal(CommentKind.Clean, CommentReport.KindOf(result));
        Assert.Equal(
            "### ✅ Xping: no findings\n\n<sub>Pull request #128 in `acme/shop`. Head `9a8b7c6` (`feature`) against `main` `4f1c2a9`. Nothing to report.</sub>\n\n" + Footer,
            Render(result));
    }

    [Fact]
    public void TheErrorSummaryDoesNotMentionAComment()
    {
        CheckResult error = Result([], inputs: PullRequestInputs("acme/shop"), diagnostics: [new Diagnostic(DiagnosticCodes.ConfigInvalid, DiagnosticSeverity.Error, "Bad.")]) with
        {
            Outcome = CheckOutcome.Error,
            ExitCode = ExitCodes.InputError,
            Policy = null,
        };

        string summary = Render(error);

        Assert.Contains(
            "### ❌ Xping: check failed\n\nPull request #128 in `acme/shop`. Invalid input (exit 2) on head `9a8b7c6`. The job log has the details.\n\n",
            summary,
            StringComparison.Ordinal);
        Assert.DoesNotContain("comment", summary, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("comment", Render(CheckResultSamples.All["error-config"]), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TruncationNamesTheSummaryLimit()
    {
        CheckResult oversized = CheckResultSamples.All["oversized"];
        string summary = Render(oversized);

        Assert.Contains("(summary size limit). The job log and `--format json` have them all.", summary, StringComparison.Ordinal);
        Assert.DoesNotContain("comment size limit", summary, StringComparison.Ordinal);
        Assert.True(summary.Length <= CommentReport.BodyBudget);
    }

    [Fact]
    public void TheSummaryHasNoTiming()
    {
        CheckResult result = CheckResultSamples.All["problem1-timeout"];
        CheckResult later = result with { Timing = new CheckTiming(DateTimeOffset.UnixEpoch, 99_999, [new StageTiming("posting", 99_999)]) };

        Assert.Equal(Render(result), Render(later));
    }

    [Theory]
    [InlineData(CiProvider.GitHub)]
    [InlineData(CiProvider.AzureDevOps)]
    public void TheHostileClaimRendersInertInTheSummary(CiProvider provider)
    {
        string summary = SummaryReport.Render(CheckResultSamples.All["hostile-claim"], provider);
        string plain = PlainWithoutOwnMarkup(summary);

        Assert.DoesNotContain("<script", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("](", plain, StringComparison.Ordinal);
        for (int i = plain.IndexOf('@', StringComparison.Ordinal); i >= 0; i = plain.IndexOf('@', i + 1))
            Assert.Equal(WordJoiner, plain[i + 1]);

        // The quoted PR text is one code span, exactly as in the JSON.
        string quote = FindingText.Quote(CheckResultSamples.HostileDescription);
        Assert.Contains(quote[2..^2], Split(summary).Code);
        Assert.DoesNotContain((char)7, summary);
    }

    [Fact]
    public void TheSummaryIsTheCommentBodyWithoutTheMarker()
    {
        // Same builder: only the frame differs, so the sections match the comment byte for byte.
        CheckResult result = CheckResultSamples.All["problem2-hollowed"] with { Mode = CheckMode.Local };

        Assert.Equal(
            CommentReport.Render(result, CiProvider.GitHub).Markdown,
            CommentReport.Marker + "\n" + Render(result));
    }

    [Fact]
    public void GitLabHasNoMarkdownSummary() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => SummaryReport.Render(CheckResultSamples.All["problem2-hollowed"], CiProvider.GitLab));

    private static string Render(CheckResult result) => SummaryReport.Render(result, CiProvider.GitHub);

    private static CheckResult Blocked(CheckInputs inputs) =>
        Result([Finding("XP001", Core.Rules.PolicyLevel.Block, FactsTest("T"), [OnHead("tests/T.cs")])], inputs: inputs);

    private static CheckInputs PullRequestInputs(string? repository) => new()
    {
        Provider = CiProvider.GitHub,
        Repository = repository,
        Event = RunEvent.PullRequest,
        PullRequest = new PullRequestInput(128, "main", "feature"),
        Base = new BaseInput(BaseSha, "main"),
        Head = new HeadInput(HeadSha, "refs/pull/128/merge"),
    };
}
