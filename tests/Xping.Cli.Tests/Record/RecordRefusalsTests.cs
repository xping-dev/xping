// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Record;
using Xping.Core.Diagnostics;
using Xping.Core.Rules.Inputs;
using Xping.History.Git;
using Xping.History.Model;
using Xping.History.Projection;
using Xping.Session.Models.Environments;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.Tests.Record;

/// <summary>
/// <c>record</c>'s own refusals, its XPD059 and its stdout line (Spec 040 §4.9, §6). The shared refusals
/// are <c>WriteRefusalsTests</c>'.
/// </summary>
public sealed class RecordRefusalsTests
{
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

        Assert.Equal(DiagnosticCodes.HistoryWriteRefused, refused.Code);
        Assert.Equal(message, refused.Message);
    }

    [Theory]
    [InlineData(HistoryStoreFailure.Timeout, "History not written: the push timed out; this run is not in history.")]
    [InlineData(HistoryStoreFailure.Unreachable, "History not written: the remote was unreachable; this run is not in history.")]
    [InlineData(HistoryStoreFailure.PushRetriesExhausted, "History not written: 10 pushes lost the race; this run is not in history.")]
    [InlineData(HistoryStoreFailure.Unreadable, "History not written: the history couldn't be read; this run is not in history.")]
    public void EachTransientFailureHasItsMessage(HistoryStoreFailure failure, string message)
    {
        Diagnostic diagnostic = RecordRefusals.NotWritten(failure);

        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal(message, diagnostic.Message);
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
