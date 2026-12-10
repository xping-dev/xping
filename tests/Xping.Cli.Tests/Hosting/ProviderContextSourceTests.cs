// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xping.Cli.Hosting;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Runs;
using Xping.Providers;
using Xping.Providers.AzureDevOps;
using Xping.Providers.Comments;
using Xping.Providers.Environment;
using Xping.Providers.GitHub;
using Xping.Providers.GitLab;
using Xping.Testing;
using Xping.Testing.Cli;
using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.Tests.Hosting;

/// <summary>How commands get their CI provider (Spec 008 §7, §8, §13).</summary>
public sealed class ProviderContextSourceTests
{
    private static readonly string NoRepo = Path.Combine(Path.GetTempPath(), "xping-no-such-dir-" + Guid.NewGuid().ToString("N"));

    private static (int ExitCode, string Output, string Error) Run(
        IEnvironmentVariableProvider? environment, ICiProviderAdapter? adapter, params string[] args) =>
        RunIn(new FakeWorkspace(NoRepo), environment, adapter, args);

    private static (int ExitCode, string Output, string Error) RunIn(
        IWorkspace workspace, IEnvironmentVariableProvider? environment, ICiProviderAdapter? adapter, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = TestCli.Run(args, output, error, configureServices: services =>
        {
            services.AddSingleton(workspace);
            if (environment is not null)
                services.AddSingleton(environment);
            if (adapter is not null)
                services.AddSingleton(adapter);
        });
        return (exitCode, output.ToString(), error.ToString());
    }

    private static ProviderContextSource Source(IEnvironmentVariableProvider environment) =>
        new(environment, [new GitHubAdapter(), new GitLabAdapter(), new AzureDevOpsAdapter()], NullLogger<ProviderContextSource>.Instance);

    [Theory]
    [InlineData("GITHUB_ACTIONS", "true")]
    [InlineData("GITLAB_CI", "TRUE")]
    [InlineData("TF_BUILD", " True ")]
    [InlineData("TF_BUILD", "false")]
    [InlineData("GITHUB_ACTIONS", "1")]
    [InlineData("CI", "true")]
    public void TheSdksDetectionMatchesTheAdapters(string marker, string value)
    {
        // Spec 024 §3: the SDK's EnvironmentCapture.DetectProvider and the CLI's adapters read the same markers.
        var environment = new FakeEnvironment((marker, value));
        ICiProviderAdapter[] adapters = [new GitHubAdapter(), new GitLabAdapter(), new AzureDevOpsAdapter()];
        SessionCiProvider[] active = [.. adapters.Where(a => a.IsActive(environment)).Select(a => a.Provider)];

        SessionCiProvider? detected = Session.Models.Environments.EnvironmentCapture.DetectProvider(environment.GetVariable);

        Assert.Equal(active.Length == 1 ? active[0] : null, detected);
        Assert.All(
            adapters,
            adapter => Assert.Equal(
                adapter.IsActive(environment),
                detected == adapter.Provider));
    }

    [Fact]
    public void TheSharedHttpClientDoesNotFollowRedirects()
    {
        using DelegatingHandler handler = ProviderContextSource.CreateHandler(new Uri("https://api.github.com"), NullLogger.Instance);

        Assert.False(Assert.IsType<SocketsHttpHandler>(handler.InnerHandler).AllowAutoRedirect);
    }

    [Fact]
    public void TheTestHostSeesNoCiEnvironment()
    {
        var (exitCode, _, error) = Run(null, null, "backfill", "--verbose");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains("No CI provider detected", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("check", "auto")]
    [InlineData("check", "github")]
    [InlineData("check", "none")]
    public void CheckAcceptsTheProviderValues(string command, string provider)
    {
        // Outside a repo: XPD017, an input error, not a usage error.
        var (exitCode, _, error) = Run(null, null, command, "--provider", provider);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains("not in a git repository", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("backfill", "gitlab")]
    [InlineData("backfill", "azure-devops")]
    [InlineData("backfill", "auto")]
    [InlineData("backfill", "github")]
    [InlineData("backfill", "none")]
    public void ProviderAcceptsItsFiveValues(string command, string provider)
    {
        // Parsed, then refused by the write gate: no CI run here may write history (Spec 052 §4.2).
        var (exitCode, _, error) = Run(null, null, command, "--provider", provider);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.DoesNotContain("--help` for usage.", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("check", "jenkins")]
    [InlineData("record", "GitHub")]
    [InlineData("compact", "AzureDevOps")]
    [InlineData("backfill", "")]
    public void AnUnknownProviderIsAUsageError(string command, string provider)
    {
        var (exitCode, _, error) = Run(null, null, command, "--provider", provider);

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Contains("--help` for usage.", error, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoActiveProvidersAreXPD019AndAnInputError()
    {
        var environment = new FakeEnvironment(("GITHUB_ACTIONS", "true"), ("TF_BUILD", "True"));

        var (exitCode, _, error) = Run(environment, null, "record");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains("several CI providers detected (GitHub, Azure DevOps); pass --provider", error, StringComparison.Ordinal);
    }

    [Fact]
    public void TwoActiveProvidersOnCheckAreAnErrorResultWithXPD019()
    {
        var environment = new FakeEnvironment(("GITHUB_ACTIONS", "true"), ("TF_BUILD", "True"));

        var (exitCode, output, _) = Run(environment, null, "check", "--format", "json");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains($"\"{DiagnosticCodes.ProviderAmbiguous}\"", output, StringComparison.Ordinal);
    }

    [Fact]
    public void ACheckConfigErrorResultKeepsTheProvidersXPD020()
    {
        // No event: no diff, so the head commit's config is the only one (Spec 038 §4.3).
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit("init", (".xping.yml", "schemaVersion: \"1.0\"\npolcy:\n  default: warn\n"));
        var workspace = new FakeWorkspace(repo.Root, repo.Root);

        var (exitCode, output, _) = RunIn(workspace, null, null, "check", "--provider", "github", "--format", "json");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains($"\"{DiagnosticCodes.ProviderContextIncomplete}\"", output, StringComparison.Ordinal);
        Assert.Contains("polcy", output, StringComparison.Ordinal);
    }

    [Fact]
    public void AForcedProviderReportsItsMissingValuesAndGoesOn()
    {
        var (exitCode, _, error) = Run(null, null, "backfill", "--provider", "github");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains("GITHUB_SERVER_URL", error, StringComparison.Ordinal);
    }

    [Fact]
    public void TheFakeAdapterIsWhatCommandsSee()
    {
        var adapter = new FakeProviderAdapter(SessionCiProvider.GitLab)
        {
            Context = new ProviderContext { Provider = SessionCiProvider.GitLab, Event = RunEvent.Scheduled, Repository = "group/fake", RunId = "4242" },
        };
        var environment = new FakeEnvironment((adapter.MarkerVariable, "true"));

        var (exitCode, _, error) = Run(environment, adapter, "backfill", "--verbose");

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains("CI provider: GitLab, event Scheduled, repository group/fake, run 4242", error, StringComparison.Ordinal);
        Assert.Equal(1, adapter.Reads);
    }

    [Fact]
    public void SecretsAreRedactedFromVerboseLogs()
    {
        // No token shape: only the registration removes it.
        string token = "job-secret-" + Guid.NewGuid().ToString("N");
        var adapter = new FakeProviderAdapter
        {
            // A job value that happens to hold a token, logged with the context.
            Context = new ProviderContext { Provider = SessionCiProvider.GitHub, Event = RunEvent.Push, Repository = token },
            Secrets = new ProviderSecrets(new VcsCredential(token), null, null, []),
        };
        var environment = new FakeEnvironment((adapter.MarkerVariable, "true"));

        var (_, _, error) = Run(environment, adapter, "compact", "--verbose");

        Assert.Contains("CI provider: GitHub", error, StringComparison.Ordinal);
        Assert.DoesNotContain(token, error, StringComparison.Ordinal);
        Assert.Contains($"repository {Redaction.Placeholder}", error, StringComparison.Ordinal);
    }

    [Fact]
    public void TheGitLabJobTokenIsTheHistoryReaderAndIsRedacted()
    {
        string jobToken = "job-token-" + Guid.NewGuid().ToString("N");
        var environment = new FakeEnvironment(
            ("GITLAB_CI", "true"), ("CI_SERVER_URL", "https://gitlab.example.com"), ("CI_JOB_TOKEN", jobToken));
        using ProviderContextSource source = Source(environment);

        ProviderResolution resolution = source.Resolve(ProviderChoice.Auto);

        Assert.Equal(SessionCiProvider.GitLab, resolution.Context?.Provider);
        Assert.Equal(jobToken, resolution.Secrets.HistoryReader?.Token);
        Assert.Null(resolution.Secrets.Api);
        Assert.Null(resolution.Secrets.HistoryWriter);
        Assert.Equal($"token {Redaction.Placeholder}", Redaction.Scrub($"token {jobToken}"));
    }

    [Fact]
    public void TheContextIsReadOnceAndHasCapabilities()
    {
        var adapter = new FakeProviderAdapter { Active = true };
        using var source = new ProviderContextSource(new FakeEnvironment(), [adapter], NullLogger<ProviderContextSource>.Instance);

        ProviderResolution first = source.Resolve(ProviderChoice.Auto);
        ProviderResolution second = source.Resolve(ProviderChoice.Auto);

        Assert.Same(first, second);
        Assert.Equal(1, adapter.Reads);
        Assert.NotEqual(ProviderCapabilities.NotDerived, first.Context?.Capabilities);
        Assert.True(first.Context?.Capabilities.Summary.IsAvailable);
    }

    [Fact]
    public void NoneGivesNoContextAndNoApi()
    {
        using ProviderContextSource source = Source(new FakeEnvironment(("GITHUB_ACTIONS", "true")));

        ProviderResolution resolution = source.Resolve(ProviderChoice.None);

        Assert.Null(resolution.Context);
        Assert.Same(NoProviderApi.Instance, resolution.Api);
        Assert.Empty(resolution.Diagnostics);
    }

    [Fact]
    public void AmbiguityIsReportedWithoutReadingSecrets()
    {
        using ProviderContextSource source = Source(new FakeEnvironment(("GITHUB_ACTIONS", "true"), ("GITLAB_CI", "true")));

        ProviderResolution resolution = source.Resolve(ProviderChoice.Auto);

        Assert.True(resolution.IsAmbiguous);
        Assert.Null(resolution.Context);
        Assert.Equal([DiagnosticCodes.ProviderAmbiguous], resolution.Diagnostics.Select(d => d.Code));
    }
}
