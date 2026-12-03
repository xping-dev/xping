// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Runs;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.Abstractions.Tests;

public sealed class ProviderContextLookupsTests
{
    private const string HeadSha = "1111111111111111111111111111111111111111";

    private static readonly DateTimeOffset RunStart = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset JobStart = new(2026, 12, 1, 10, 5, 0, TimeSpan.Zero);

    private static readonly ProviderContext Push = new()
    {
        Provider = SessionCiProvider.GitHub,
        Event = RunEvent.Push,
        ServerUrl = new Uri("https://github.com"),
        ApiUrl = new Uri("https://api.github.com"),
        Branch = "main",
        Tokens = new TokenPresence(Api: true, HistoryWriter: true),
    };

    // A workflow_run relaying a fork PR: GitHub's payload names no PR, only the triggering run.
    private static readonly ProviderContext ForkRelay = Push with
    {
        Event = RunEvent.WorkflowRun,
        Branch = null,
        TriggeringRun = new TriggeringRunRef { HeadSha = HeadSha, HeadRepository = "fork/shop", IsFork = true, IsPullRequest = true },
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task LookupsRunOnlyForNullFields()
    {
        ProviderContext known = Push with
        {
            RunStartedAt = RunStart,
            JobStartedAt = JobStart,
            DefaultBranch = "main",
            PullRequest = new PullRequestRef { Number = 7, Title = "Fix" },
        };
        var api = new RecordingProviderApi();

        (ProviderContext completed, IReadOnlyList<Diagnostic> diagnostics) = await ProviderContextLookups.CompleteAsync(
            known, ContextNeeds.JobTimes | ContextNeeds.DefaultBranch | ContextNeeds.PullRequestText | ContextNeeds.PullRequestOfRun, api, Ct);

        Assert.Empty(api.Calls);
        Assert.Empty(diagnostics);
        Assert.Equal(known with { Capabilities = completed.Capabilities }, completed);
    }

    [Fact]
    public async Task OnlyWhatTheCommandNeedsIsLookedUp()
    {
        var api = new RecordingProviderApi { DefaultBranch = RecordingProviderApi.Found("main") };

        (ProviderContext completed, _) = await ProviderContextLookups.CompleteAsync(Push, ContextNeeds.DefaultBranch, api, Ct);

        Assert.Equal([nameof(IProviderApi.GetDefaultBranchAsync)], api.Calls);
        Assert.Equal("main", completed.DefaultBranch);
        Assert.Null(completed.JobStartedAt);
    }

    [Fact]
    public async Task ALookupRecomputesCapabilities()
    {
        var api = new RecordingProviderApi
        {
            PullRequestOfRun = RecordingProviderApi.Found(new PullRequestRef { Number = 42, HeadSha = "2222222222222222222222222222222222222222", IsFork = false }),
        };
        Assert.False(ProviderCapabilities.From(ForkRelay, api).Comment.IsAvailable);

        (ProviderContext completed, IReadOnlyList<Diagnostic> diagnostics) = await ProviderContextLookups.CompleteAsync(ForkRelay, ContextNeeds.PullRequestOfRun, api, Ct);

        Assert.Empty(diagnostics);
        Assert.Equal(42, completed.PullRequest!.Number);
        Assert.True(completed.Capabilities.Comment.IsAvailable);

        // The head and the fork flag are the trusted payload's, not the response's.
        Assert.Equal(HeadSha, completed.PullRequest.HeadSha);
        Assert.True(completed.PullRequest.IsFork);
    }

    [Fact]
    public async Task APushTriggeredWorkflowRunMakesNoPullRequestLookup()
    {
        ProviderContext pushRelay = ForkRelay with { TriggeringRun = ForkRelay.TriggeringRun! with { IsPullRequest = false } };
        var api = new RecordingProviderApi();

        (ProviderContext completed, _) = await ProviderContextLookups.CompleteAsync(pushRelay, ContextNeeds.PullRequestOfRun, api, Ct);

        Assert.Empty(api.Calls);
        Assert.Null(completed.PullRequest);
    }

    [Fact]
    public async Task AFailedLookupIsXPD021AndLeavesTheFieldNull()
    {
        var api = new RecordingProviderApi
        {
            DefaultBranch = new ApiLookup<string>(null, ApiLookupStatus.Failed, [new LookupGap("DefaultBranch", 403, "forbidden", "contents: read")]),
        };

        (ProviderContext completed, IReadOnlyList<Diagnostic> diagnostics) = await ProviderContextLookups.CompleteAsync(Push, ContextNeeds.DefaultBranch, api, Ct);

        Assert.Null(completed.DefaultBranch);
        Diagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Equal(DiagnosticCodes.ProviderLookupFailed, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Contains("DefaultBranch", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("403", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("contents: read", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFailureWithoutGapsIsStillReported()
    {
        var api = new RecordingProviderApi { DefaultBranch = new ApiLookup<string>(null, ApiLookupStatus.Failed, []) };

        (_, IReadOnlyList<Diagnostic> diagnostics) = await ProviderContextLookups.CompleteAsync(Push, ContextNeeds.DefaultBranch, api, Ct);

        Assert.Equal(DiagnosticCodes.ProviderLookupFailed, Assert.Single(diagnostics).Code);
    }

    [Fact]
    public async Task APartialLookupWarnsOncePerMissingField()
    {
        var api = new RecordingProviderApi
        {
            RunTimes = new ApiLookup<RunTimes>(
                new RunTimes(RunStart, null),
                ApiLookupStatus.Partial,
                [new LookupGap("JobStartedAt", null, "no running job on this runner", null)]),
        };

        (ProviderContext completed, IReadOnlyList<Diagnostic> diagnostics) = await ProviderContextLookups.CompleteAsync(Push, ContextNeeds.JobTimes, api, Ct);

        Assert.Equal(RunStart, completed.RunStartedAt);
        Assert.Null(completed.JobStartedAt);
        Diagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Contains("JobStartedAt", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AFieldTheContextAlreadyHadIsNotReported()
    {
        // Azure DevOps has the run start in env; the lookup is for the job start only.
        var api = new RecordingProviderApi
        {
            RunTimes = new ApiLookup<RunTimes>(
                new RunTimes(null, JobStart),
                ApiLookupStatus.Partial,
                [new LookupGap("RunStartedAt", 500, "server error", null)]),
        };

        (ProviderContext completed, IReadOnlyList<Diagnostic> diagnostics) = await ProviderContextLookups.CompleteAsync(
            Push with { RunStartedAt = RunStart }, ContextNeeds.JobTimes, api, Ct);

        Assert.Equal(RunStart, completed.RunStartedAt);
        Assert.Equal(JobStart, completed.JobStartedAt);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public async Task ATitleMeansThePullRequestTextIsFilled()
    {
        var api = new RecordingProviderApi();
        ProviderContext pr = Push with { Event = RunEvent.PullRequest, PullRequest = new PullRequestRef { Number = 7, Title = "Fix" } };

        await ProviderContextLookups.CompleteAsync(pr, ContextNeeds.PullRequestText, api, Ct);

        Assert.Empty(api.Calls);
    }

    [Fact]
    public async Task PullRequestTextFillsTitleAndDescription()
    {
        var api = new RecordingProviderApi { PullRequestText = RecordingProviderApi.Found(new PullRequestDetails("Fix", "Body")) };
        ProviderContext pr = Push with { Event = RunEvent.PullRequest, PullRequest = new PullRequestRef { Number = 7 } };

        (ProviderContext completed, _) = await ProviderContextLookups.CompleteAsync(pr, ContextNeeds.PullRequestText, api, Ct);

        Assert.Equal("Fix", completed.PullRequest!.Title);
        Assert.Equal("Body", completed.PullRequest.Description);
    }

    [Fact]
    public async Task ADescriptionTheContextAlreadyHadIsNotReported()
    {
        var api = new RecordingProviderApi
        {
            PullRequestText = new ApiLookup<PullRequestDetails>(
                null,
                ApiLookupStatus.Partial,
                [
                    new LookupGap("PullRequest.Title", 500, "server error", null),
                    new LookupGap("PullRequest.Description", 500, "server error", null),
                ]),
        };
        ProviderContext pr = Push with
        {
            Event = RunEvent.PullRequest,
            PullRequest = new PullRequestRef { Number = 7, Description = "from env" },
        };

        (ProviderContext completed, IReadOnlyList<Diagnostic> diagnostics) = await ProviderContextLookups.CompleteAsync(pr, ContextNeeds.PullRequestText, api, Ct);

        Assert.Equal("from env", completed.PullRequest!.Description);
        Diagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Contains("PullRequest.Title", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NoProviderApiAddsNoDiagnostic()
    {
        (ProviderContext completed, IReadOnlyList<Diagnostic> diagnostics) = await ProviderContextLookups.CompleteAsync(
            ForkRelay with { PullRequest = new PullRequestRef { Number = 7 } },
            ContextNeeds.JobTimes | ContextNeeds.DefaultBranch | ContextNeeds.PullRequestText | ContextNeeds.PullRequestOfRun,
            NoProviderApi.Instance,
            Ct);

        Assert.Empty(diagnostics);
        Assert.Null(completed.JobStartedAt);
        Assert.Null(completed.DefaultBranch);
        Assert.Null(completed.PullRequest!.Title);
    }

    [Fact]
    public async Task NoProviderApiMakesLookupsNotSupported()
    {
        NoProviderApi api = NoProviderApi.Instance;

        Assert.False(api.IsSupported);
        Assert.Equal(ApiLookupStatus.NotSupported, (await api.GetRunTimesAsync(Ct)).Status);
        Assert.Equal(ApiLookupStatus.NotSupported, (await api.GetDefaultBranchAsync(Ct)).Status);
        Assert.Equal(ApiLookupStatus.NotSupported, (await api.GetPullRequestTextAsync(Ct)).Status);
        Assert.Equal(ApiLookupStatus.NotSupported, (await api.GetPullRequestOfRunAsync(Ct)).Status);

        (ProviderContext completed, _) = await ProviderContextLookups.CompleteAsync(Push, ContextNeeds.None, api, Ct);
        Assert.Equal(CapabilityReason.NotSupported, completed.Capabilities.ApiLookups.Reason);
    }
}
