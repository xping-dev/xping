// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Record;
using Xping.Core.Diagnostics;
using Xping.Core.Rules.Inputs;
using Xping.Core.Runs;
using Xping.History.Git;
using Xping.History.Model;
using Xping.History.Projection;
using Xping.Providers;
using Xping.Session.Models.Environments;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.Tests.Record;

/// <summary><c>record</c>'s refusals and its stdout line (Spec 040 §4.9, §5, §6).</summary>
public sealed class RecordRefusalsTests
{
    private static ProviderContext Context(RunEvent runEvent, string? branch = "main", string? defaultBranch = "main") => new()
    {
        Provider = SessionCiProvider.GitHub,
        Event = runEvent,
        Branch = branch,
        DefaultBranch = defaultBranch,
    };

    public static TheoryData<CapabilityReason, RunEvent, string?, string?, string> CapabilityRows => new()
    {
        { CapabilityReason.NotDefaultBranch, RunEvent.PullRequest, "feature", "main", "History is written only from default-branch runs; this is a pullRequest run." },
        { CapabilityReason.NotDefaultBranch, RunEvent.MergeQueue, null, "main", "History is written only from default-branch runs; this is a mergeQueue run." },
        { CapabilityReason.NotDefaultBranch, RunEvent.WorkflowRun, "main", "main", "History is written only from default-branch runs; this is a workflowRun run." },
        { CapabilityReason.NotDefaultBranch, RunEvent.Push, "release", "main", "History is written only from the default branch `main`; this run is on `release`." },
        { CapabilityReason.NotDefaultBranch, RunEvent.Scheduled, "a`b", "main", "History is written only from the default branch `main`; this run is on `a'b`." },
        {
            CapabilityReason.DefaultBranchUnknown, RunEvent.Push, "main", null,
            "The default branch is unknown, so record can't tell whether this run may write history. Map GITHUB_TOKEN into the record step so the default branch can be looked up."
        },
        {
            CapabilityReason.DefaultBranchUnknown, RunEvent.Push, null, "main",
            "The default branch is unknown, so record can't tell whether this run may write history. The branch isn't known either: set GITHUB_REF_NAME (XPD020)."
        },
        { CapabilityReason.NoToken, RunEvent.Push, "main", "main", "XPING_HISTORY_TOKEN is not set. record writes history only with the writer credential, never the job token." },
        { CapabilityReason.UnsupportedRepository, RunEvent.Push, "main", "main", "History can't be written: the repository isn't hosted by the CI provider." },
    };

    [Theory]
    [MemberData(nameof(CapabilityRows))]
    public void EachCapabilityReasonHasItsMessage(CapabilityReason reason, RunEvent runEvent, string? branch, string? defaultBranch, string message)
    {
        Diagnostic refused = RecordRefusals.For(reason, Context(runEvent, branch, defaultBranch));

        Assert.Equal(DiagnosticCodes.RecordRefused, refused.Code);
        Assert.Equal(DiagnosticSeverity.Error, refused.Severity);
        Assert.Equal(message, refused.Message);
    }

    [Fact]
    public void AzureDevOpsHintsAtItsAccessToken()
    {
        ProviderContext context = Context(RunEvent.Push, defaultBranch: null) with { Provider = SessionCiProvider.AzureDevOps };

        Assert.EndsWith(
            "Map SYSTEM_ACCESSTOKEN into the record step so the default branch can be looked up.",
            RecordRefusals.For(CapabilityReason.DefaultBranchUnknown, context).Message,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SessionCiProvider.GitLab, "CI_COMMIT_BRANCH")]
    [InlineData(SessionCiProvider.AzureDevOps, "BUILD_SOURCEBRANCH")]
    public void AnUnknownBranchNamesTheProvidersVariable(SessionCiProvider provider, string variable)
    {
        ProviderContext context = Context(RunEvent.Push, branch: null) with { Provider = provider };

        Assert.Contains(
            $"The branch isn't known either: set {variable} (XPD020).",
            RecordRefusals.For(CapabilityReason.DefaultBranchUnknown, context).Message,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(RunProjectionRefusal.NoRunId, "Run not recorded (`linux-x64/test`): the provider's run id is unknown.")]
    [InlineData(RunProjectionRefusal.InvalidCommitSha, "Run not recorded (`linux-x64/test`): the commit SHA is missing or not a full SHA.")]
    [InlineData(RunProjectionRefusal.InvalidJobAttempt, "Run not recorded (`linux-x64/test`): the job attempt is empty.")]
    [InlineData(
        RunProjectionRefusal.NoStartTime,
        "Run not recorded (`linux-x64/test`): no start time is known: no job or run start from the provider, and no result file has one.")]
    public void EachProjectionRefusalHasItsMessage(RunProjectionRefusal refusal, string message)
    {
        Diagnostic refused = RecordRefusals.For(refusal, "linux-x64/test");

        Assert.Equal(DiagnosticCodes.RecordRefused, refused.Code);
        Assert.Equal(message, refused.Message);
    }

    [Theory]
    [InlineData(HistoryStoreFailure.AuthenticationFailed, true)]
    [InlineData(HistoryStoreFailure.RefProtected, true)]
    [InlineData(HistoryStoreFailure.NotHistory, true)]
    [InlineData(HistoryStoreFailure.Unreachable, false)]
    [InlineData(HistoryStoreFailure.Timeout, false)]
    [InlineData(HistoryStoreFailure.PushRetriesExhausted, false)]
    [InlineData(HistoryStoreFailure.Unreadable, false)]
    public void StoreFailuresSplitIntoRefusalsAndWarnings(HistoryStoreFailure failure, bool refused)
    {
        Diagnostic? diagnostic = RecordRefusals.For(new HistoryStoreException(failure, "remote: denied"), "xping-history");

        if (refused)
            Assert.Equal(DiagnosticCodes.RecordRefused, diagnostic?.Code);
        else
            Assert.Null(diagnostic);

        Assert.Equal(DiagnosticSeverity.Warning, RecordRefusals.NotWritten(failure).Severity);
    }

    [Theory]
    [InlineData(HistoryStoreFailure.Timeout, "History not written: the push timed out; this run is not in history.")]
    [InlineData(HistoryStoreFailure.Unreachable, "History not written: the remote was unreachable; this run is not in history.")]
    [InlineData(HistoryStoreFailure.PushRetriesExhausted, "History not written: 10 pushes lost the race; this run is not in history.")]
    [InlineData(HistoryStoreFailure.Unreadable, "History not written: the history couldn't be read; this run is not in history.")]
    public void EachTransientFailureHasItsMessage(HistoryStoreFailure failure, string message) =>
        Assert.Equal(message, RecordRefusals.NotWritten(failure).Message);

    [Fact]
    public void ANotHistoryRefusalHintsAtRepairOnlyWhenTheTipLooksLikeHistory()
    {
        HistoryStoreException notHistory = new(HistoryStoreFailure.NotHistory, "no meta.json");

        Assert.Equal(
            "Branch `xping-history` exists and isn't Xping history (no meta.json); record never writes into it.",
            RecordRefusals.For(notHistory, "xping-history")!.Message);
        Assert.EndsWith(
            "If meta.json was deleted, `xping history verify` reports it and `xping history repair` restores it.",
            RecordRefusals.For(notHistory, "xping-history", looksLikeHistory: true)!.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void TheRecordedLineHasPathKeyAndCounts()
    {
        RunFile file = File(
            "linux-x64/test",
            [RunOutcome.Pass, RunOutcome.Pass, RunOutcome.Flaky, RunOutcome.Flaky, RunOutcome.Fail]);

        Assert.Equal(
            "Recorded runs/abc.json (linux-x64/test): 5 tests, 2 flaky, 1 failed.",
            RecordPipeline.RecordedLine("runs/abc.json", file));
    }

    [Fact]
    public void ZeroCountsAreLeftOut()
    {
        Assert.Equal(
            "Recorded runs/abc.json (windows-x64/test): 1 test.",
            RecordPipeline.RecordedLine("runs/abc.json", File("windows-x64/test", [RunOutcome.Pass])));
        Assert.Equal(
            "Recorded runs/abc.json (windows-x64/test): 2 tests, 1 failed.",
            RecordPipeline.RecordedLine("runs/abc.json", File("windows-x64/test", [RunOutcome.Pass, RunOutcome.Fail])));
    }

    [Fact]
    public void BatchesSplitInPathOrderWithinTheLimits()
    {
        RecordLimits limits = new(MaxFiles: 2, MaxBytes: 10);
        int[] sizes = [4, 4, 4, 9, 1, 1, 1];

        List<int[]> batches = limits.Split(sizes, size => size);

        Assert.Equal([[4, 4], [4], [9, 1], [1, 1]], batches);
    }

    private static RunFile File(string key, IReadOnlyList<RunOutcome> outcomes) => new()
    {
        Producer = new HistoryProducer("xping", "0.0.0"),
        Run = new RunInfo
        {
            Provider = SessionCiProvider.GitHub,
            RunId = "1",
            JobAttempt = "1",
            CommitSha = new string('a', 40),
            StartedAt = DateTimeOffset.UnixEpoch,
            RecordedAt = DateTimeOffset.UnixEpoch,
        },
        Environment = new SessionEnvironment { Key = key, KeySource = EnvironmentKeySource.Auto },
        Tests = [.. outcomes.Select((outcome, i) => new RunTest { Key = "fqn:T" + i, Outcome = outcome })],
    };
}
