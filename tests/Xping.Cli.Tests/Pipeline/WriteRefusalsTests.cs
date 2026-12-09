// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Pipeline;
using Xping.Core.Diagnostics;
using Xping.Core.Runs;
using Xping.History.Git;
using Xping.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.Tests.Pipeline;

/// <summary>The write gate and the refusals <c>record</c>, <c>compact</c> and <c>history repair</c> share (Spec 040 §5, Spec 041 §5, §8).</summary>
public sealed class WriteRefusalsTests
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
        Diagnostic refused = WriteRefusals.For(reason, Context(runEvent, branch, defaultBranch), "record");

        Assert.Equal(DiagnosticCodes.HistoryWriteRefused, refused.Code);
        Assert.Equal(DiagnosticSeverity.Error, refused.Severity);
        Assert.Equal(message, refused.Message);
    }

    // Spec 041 §11.1: Spec 040 §5's rows, for both commands.
    [Theory]
    [InlineData("record")]
    [InlineData("compact")]
    public void WriteRefusalsNameTheCommand(string command)
    {
        Assert.Equal($"{command} runs only in CI: no CI provider detected.", WriteRefusals.NoContext(false, command).Message);
        Assert.Equal($"{command} runs only in CI: --provider none turns CI off.", WriteRefusals.NoContext(true, command).Message);
        Assert.Equal(
            $"XPING_HISTORY_TOKEN is not set. {command} writes history only with the writer credential, never the job token.",
            WriteRefusals.For(CapabilityReason.NoToken, Context(RunEvent.Scheduled), command).Message);
        Assert.Equal(
            $"The default branch is unknown, so {command} can't tell whether this run may write history. "
                + $"Map GITHUB_TOKEN into the {command} step so the default branch can be looked up.",
            WriteRefusals.For(CapabilityReason.DefaultBranchUnknown, Context(RunEvent.Scheduled, defaultBranch: null), command).Message);
        Assert.Equal(
            "History is written only from default-branch runs; this is a pullRequest run.",
            WriteRefusals.For(CapabilityReason.NotDefaultBranch, Context(RunEvent.PullRequest, "feature"), command).Message);
        Assert.Equal("History can't be written: no origin remote.", WriteRefusals.NoRemote("no origin remote").Message);
        Assert.Equal(
            $"History on `xping-history` was written by a newer Xping; upgrade to {command}.",
            WriteRefusals.NewerHistory("xping-history", command).Message);
        Assert.Equal(
            $"Branch `xping-history` exists and isn't Xping history (no meta.json); {command} never writes into it.",
            WriteRefusals.NotHistory("xping-history", command).Message);
    }

    [Fact]
    public void TheGateRefusesWithoutAContextOrTheCapability()
    {
        Assert.Equal(
            "compact runs only in CI: --provider none turns CI off.",
            WriteGate.Check(null, providerNone: true, "compact")?.Message);

        // Capabilities not derived: HistoryWrite is unavailable.
        Assert.Equal(DiagnosticCodes.HistoryWriteRefused, WriteGate.Check(Context(RunEvent.Scheduled), providerNone: false, "compact")?.Code);
    }

    [Fact]
    public void AzureDevOpsHintsAtItsAccessToken()
    {
        ProviderContext context = Context(RunEvent.Push, defaultBranch: null) with { Provider = SessionCiProvider.AzureDevOps };

        Assert.EndsWith(
            "Map SYSTEM_ACCESSTOKEN into the record step so the default branch can be looked up.",
            WriteRefusals.For(CapabilityReason.DefaultBranchUnknown, context, "record").Message,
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
            WriteRefusals.For(CapabilityReason.DefaultBranchUnknown, context, "record").Message,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HistoryStoreFailure.AuthenticationFailed, true)]
    [InlineData(HistoryStoreFailure.RefProtected, true)]
    [InlineData(HistoryStoreFailure.NotHistory, true)]
    [InlineData(HistoryStoreFailure.Unreachable, false)]
    [InlineData(HistoryStoreFailure.Timeout, false)]
    [InlineData(HistoryStoreFailure.PushRetriesExhausted, false)]
    [InlineData(HistoryStoreFailure.Unreadable, false)]
    public void StoreFailuresSplitIntoRefusalsAndTransientOnes(HistoryStoreFailure failure, bool refused)
    {
        Diagnostic? diagnostic = WriteRefusals.For(new HistoryStoreException(failure, "remote: denied"), "xping-history", "compact");

        if (refused)
            Assert.Equal(DiagnosticCodes.HistoryWriteRefused, diagnostic?.Code);
        else
            Assert.Null(diagnostic);
    }

    [Fact]
    public void ANotHistoryRefusalHintsAtRepairOnlyWhenTheTipLooksLikeHistory()
    {
        HistoryStoreException notHistory = new(HistoryStoreFailure.NotHistory, "no meta.json");

        Assert.Equal(
            "Branch `xping-history` exists and isn't Xping history (no meta.json); record never writes into it.",
            WriteRefusals.For(notHistory, "xping-history", "record")!.Message);
        Assert.EndsWith(
            "If meta.json was deleted, `xping history verify` reports it and `xping history repair` restores it.",
            WriteRefusals.For(notHistory, "xping-history", "record", looksLikeHistory: true)!.Message,
            StringComparison.Ordinal);
    }
}
