// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Runs;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Providers.Abstractions.Tests;

public sealed class ProviderStampingTests
{
    private static readonly HostFacts Host = new(RunnerOs.Linux, RunnerArch.X64, 4);

    private static readonly ProviderContext Context = new()
    {
        Provider = SessionCiProvider.GitHub,
        Event = RunEvent.PullRequest,
        ServerUrl = new Uri("https://github.com"),
        Repository = "acme/shop",
        RunId = "42",
        RunAttempt = 2,
        JobAttempt = "2",
        CommitSha = "1111111111111111111111111111111111111111",
        Branch = "feature",
        DefaultBranch = "main",
        RunStartedAt = DateTimeOffset.UnixEpoch,
        PullRequest = new PullRequestRef
        {
            Number = 7,
            BaseBranch = "main",
            HeadBranch = "feature",
            HeadSha = "2222222222222222222222222222222222222222",
            IsFork = false,
            Title = "Fix",
            Author = new PullRequestAuthor("octocat", IsBot: false),
        },
        Job = new JobIdentity { Name = "ci.yml:test" },
        Runner = new RunnerFacts(RunnerOs.Windows, RunnerArch.Arm64, "win22", null, null, RunnerType.Hosted, "runner-7"),
    };

    [Fact]
    public void RunMapsOntoTheSessionRunBlock()
    {
        Assert.Equal(
            new RunContext
            {
                Provider = SessionCiProvider.GitHub,
                Repository = "acme/shop",
                RunId = "42",
                RunAttempt = 2,
                CommitSha = "1111111111111111111111111111111111111111",
                Branch = "feature",
                PullRequest = new PullRequestInfo { Number = 7, BaseBranch = "main", HeadBranch = "feature" },
            },
            ProviderStamping.Run(Context));
    }

    [Fact]
    public void EnvironmentUsesHostFactsAndTheOverride()
    {
        SessionEnvironment local = ProviderStamping.Environment(null, Host, envOverride: null);

        Assert.Equal("linux-x64", local.Key);
        Assert.Equal(EnvironmentKeySource.Auto, local.KeySource);
        Assert.Null(local.Job);
        Assert.Equal(4, local.Runner!.CpuCount);

        SessionEnvironment ci = ProviderStamping.Environment(Context, Host, envOverride: " pg16 ");

        // The provider's OS and architecture win; the CPU count is always the process's.
        Assert.Equal(new RunnerClass { Os = RunnerOs.Windows, Arch = RunnerArch.Arm64, Image = "win22" }, ci.RunnerClass);
        Assert.Equal(new JobIdentity { Name = "ci.yml:test", MatrixLeg = "pg16" }, ci.Job);
        Assert.Equal(new RunnerInfo { Name = "runner-7", Type = RunnerType.Hosted, CpuCount = 4 }, ci.Runner);
        Assert.Equal("windows-arm64/image:win22/job:ci.yml:test/leg:pg16", ci.Key);
        Assert.Equal(EnvironmentKeySource.Override, ci.KeySource);

        SessionEnvironment blank = ProviderStamping.Environment(Context, Host, envOverride: "  ");
        Assert.Equal("windows-arm64/image:win22/job:ci.yml:test", blank.Key);
        Assert.Equal(EnvironmentKeySource.Auto, blank.KeySource);
    }

    [Fact]
    public void EnvironmentIsEnvironmentCapturesBuild() =>
        Assert.Equal(
            EnvironmentCapture.Build(Context.Job, Context.Runner, Host),
            ProviderStamping.Environment(Context, Host, envOverride: null));

    [Fact]
    public void RunnerNameStaysOutOfTheKey()
    {
        SessionEnvironment one = ProviderStamping.Environment(Context, Host, null);
        SessionEnvironment other = ProviderStamping.Environment(Context with { Runner = Context.Runner with { Name = "runner-8" } }, Host, null);

        Assert.Equal(one.Key, other.Key);
        Assert.DoesNotContain("runner-7", one.Key, StringComparison.Ordinal);
    }
}
