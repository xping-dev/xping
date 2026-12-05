// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xping.Cli.Commands;
using Xping.Cli.Comments;
using Xping.Cli.Hosting;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Providers;
using Xping.Providers.AzureDevOps;
using Xping.Providers.Comments;
using Xping.Providers.GitHub;
using Xping.Providers.GitLab;
using Xping.Reporters;
using Xping.Reporters.Comment;
using Xping.Reporters.Json;
using Xping.Testing;
using Xping.Testing.Cli;
using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.IntegrationTests.Comments;

/// <summary>When <c>check</c> posts the PR comment, where, and what a failure does (Spec 035 §3, §9).</summary>
public sealed class PrCommentReporterTests
{
    private const string Token = "test-api-token-value";

    private readonly FakeVcsProvider _client = new();

    [Fact]
    public async Task AReportIsPostedOnThePullRequest()
    {
        IReadOnlyList<Diagnostic> diagnostics = await ReportAsync(Golden("problem2-hollowed"));

        Assert.Empty(diagnostics);
        Assert.Equal(["resolve", "find", "create"], _client.Calls.Select(c => c.Call));
        Assert.Equal(CommentReport.Render(Golden("problem2-hollowed"), SessionCiProvider.GitHub).Markdown, _client.Existing!.Body);
    }

    [Fact]
    public async Task Xpd030AloneCreatesAComment()
    {
        await ReportAsync(Clean(DiagnosticCodes.Create(DiagnosticCodes.RuleFailed, "XP001 failed (InvalidOperationException); its findings are left out.")));

        Assert.Equal(1, _client.Count("create"));
    }

    [Fact]
    public async Task Xpd030TitlesTheCommentIncomplete()
    {
        await ReportAsync(Clean(DiagnosticCodes.Create(DiagnosticCodes.RuleFailed, "XP001 failed (InvalidOperationException); its findings are left out.")));

        Assert.Contains("### ⚠️ Xping: check incomplete\n", _client.Existing!.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OtherWarningsAloneCreateNoComment()
    {
        IReadOnlyList<Diagnostic> diagnostics = await ReportAsync(Clean(DiagnosticCodes.Create(DiagnosticCodes.CaseIdUnsafe, "cases can't be told apart")));

        Assert.Empty(diagnostics);
        Assert.Equal(0, _client.Count("create"));
        Assert.Equal(1, _client.Count("find"));
    }

    [Fact]
    public async Task ACleanRunUpdatesAnExistingComment()
    {
        await ReportAsync(Golden("problem2-hollowed"));

        await ReportAsync(Clean());

        Assert.Contains("### ✅ Xping: no findings\n", _client.Existing!.Body, StringComparison.Ordinal);
        Assert.Equal(1, _client.Count("update"));
    }

    [Fact]
    public async Task AnErrorRunCreatesNoComment()
    {
        await ReportAsync(Golden("error-config"));

        Assert.Equal(0, _client.Count("create"));
    }

    [Fact]
    public async Task NoTokenMeansNoCallAndNoDiagnostic()
    {
        ProviderResolution resolution = Resolve(FakeEnvironment.Fixture("github", "pr-same-repo"));

        IReadOnlyList<Diagnostic> diagnostics = await ReportAsync(Golden("problem2-hollowed"), resolution);

        Assert.Empty(diagnostics);
        Assert.Empty(_client.Calls);
    }

    [Fact]
    public async Task AForkPrMeansNoCall()
    {
        ProviderResolution resolution = Resolve(FakeEnvironment.Fixture("github", "pr-fork").With(("GITHUB_TOKEN", Token)));

        IReadOnlyList<Diagnostic> diagnostics = await ReportAsync(Golden("problem2-hollowed"), resolution);

        Assert.Empty(diagnostics);
        Assert.Empty(_client.Calls);
    }

    [Fact]
    public async Task NoCommentFlagMeansNoCall()
    {
        IReadOnlyList<Diagnostic> diagnostics = await ReportAsync(Golden("problem2-hollowed"), noComment: true);

        Assert.Empty(diagnostics);
        Assert.Empty(_client.Calls);
    }

    [Fact]
    public void TheNoCommentFlagIsAnOptionOfCheck()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();

        int exitCode = TestCli.Run(["check", "--help"], output, error);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Contains("--no-comment", output.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LocalModeNeverPosts()
    {
        IReadOnlyList<Diagnostic> diagnostics = await ReportAsync(Golden("problem2-hollowed") with { Mode = CheckMode.Local });

        Assert.Empty(diagnostics);
        Assert.Empty(_client.Calls);
    }

    [Fact]
    public async Task ThePrComesFromTheContext()
    {
        CheckResult result = Golden("problem2-hollowed");
        Assert.NotEqual(42, result.Inputs.PullRequest!.Number);

        await ReportAsync(result);

        Assert.All(_client.Calls.Where(c => c.Call != "resolve"), c => Assert.Equal(42, c.PullRequest));
    }

    [Fact]
    public async Task AFailedPostIsXPD050AndKeepsTheExitCode()
    {
        _client.Fail("create", new VcsCallFailure(VcsFailureKind.Forbidden, "Creating the GitHub comment returned HTTP 403", 403, null));
        CheckResult result = Golden("problem2-hollowed");
        Assert.Equal(ExitCodes.Blocked, result.ExitCode);

        IReadOnlyList<Diagnostic> diagnostics = await ReportAsync(result);
        (int exitCode, string json) = await ReportJsonAsync(result with { Diagnostics = [.. result.Diagnostics, .. diagnostics] });

        Diagnostic xpd050 = Assert.Single(diagnostics);
        Assert.Equal(DiagnosticCodes.CommentNotPosted, xpd050.Code);
        Assert.Equal(DiagnosticSeverity.Warning, xpd050.Severity);
        Assert.Equal(ExitCodes.Blocked, exitCode);
        using JsonDocument document = JsonDocument.Parse(json);
        JsonElement written = Assert.Single(
            document.RootElement.GetProperty("diagnostics").EnumerateArray(),
            d => d.GetProperty("code").GetString() == DiagnosticCodes.CommentNotPosted);
        Assert.Equal(
            "The PR comment was not posted: Creating the GitHub comment returned HTTP 403; the token needs `pull-requests: write`.",
            written.GetProperty("message").GetString());
        Assert.Equal(ExitCodes.Blocked, document.RootElement.GetProperty("exitCode").GetInt32());
    }

    [Theory]
    [InlineData(SessionCiProvider.GitLab, VcsFailureKind.Unauthorized, "; XPING_GITLAB_TOKEN needs the `api` scope and the Reporter role or higher.")]
    [InlineData(SessionCiProvider.AzureDevOps, VcsFailureKind.Forbidden, "; the build service needs \"Contribute to pull requests\" on the repository.")]
    [InlineData(SessionCiProvider.GitHub, VcsFailureKind.NotFound, "; pull request or comment not found.")]
    [InlineData(SessionCiProvider.GitHub, VcsFailureKind.RateLimited, "; rate limited.")]
    [InlineData(SessionCiProvider.GitHub, VcsFailureKind.Transient, "; the provider didn't answer.")]
    [InlineData(SessionCiProvider.GitHub, VcsFailureKind.InvalidBody, "; the provider refused the comment.")]
    [InlineData(SessionCiProvider.GitHub, VcsFailureKind.Unexpected, "returned HTTP 418.")]
    public void TheMessageSaysWhy(SessionCiProvider provider, VcsFailureKind kind, string ending)
    {
        string message = PrCommentReporter.Message(provider, new VcsCallFailure(kind, "Creating the comment returned HTTP 418", 418, null));

        Assert.EndsWith(ending, message, StringComparison.Ordinal);
    }

    [Fact]
    public void ThePublisherMatchesTheMarkerTheBodyStartsWith() =>
        Assert.Equal(CommentReport.Marker, CommentPublisher.Marker);

    private async Task<IReadOnlyList<Diagnostic>> ReportAsync(CheckResult result, ProviderResolution? resolution = null, bool noComment = false)
    {
        resolution ??= Resolve(FakeEnvironment.Fixture("github", "pr-same-repo").With(("GITHUB_TOKEN", Token)));
        var reporter = new PrCommentReporter(
            resolution.Context!, resolution.Secrets, _client, new CommentPublisher(new FakeTimeProvider()), MessageScrubber.PatternsOnly, noComment);
        return await reporter.ReportAsync(result, TestContext.Current.CancellationToken);
    }

    private static ProviderResolution Resolve(FakeEnvironment environment)
    {
        using var source = new ProviderContextSource(
            environment, [new GitHubAdapter(), new GitLabAdapter(), new AzureDevOpsAdapter()], NullLogger<ProviderContextSource>.Instance);
        return source.Resolve(ProviderChoice.Auto);
    }

    private static async Task<(int ExitCode, string Json)> ReportJsonAsync(CheckResult result)
    {
        using var error = new StringWriter();
        using var output = new StringWriter();
        string root = Path.GetTempPath();
        using ServiceProvider services = new ServiceCollection()
            .AddLogging()
            .AddXpingCliServices(output, error, TextReader.Null, Terminals.All(false))
            .AddSingleton<IWorkspace>(new StubWorkspace(root))
            .BuildServiceProvider();
        var context = new CliContext(
            output,
            error,
            services.GetRequiredService<IWorkspace>(),
            services.GetRequiredService<IReporterFactory>(),
            TimeProvider.System,
            services.GetRequiredService<ProviderContextSource>());

        int exitCode = await ResultReporting.ReportAsync(
            context, ReportFormat.Json, null, result, MessageScrubber.PatternsOnly, writeStderr: true, TestContext.Current.CancellationToken);
        return (exitCode, output.ToString());
    }

    private static CheckResult Golden(string name)
    {
        using FileStream stream = File.OpenRead(RepositoryPaths.Combine("samples", "check-results", name + ".json"));
        return CheckResultReader.Read(stream).Result!;
    }

    // Nothing to show but the given diagnostics: a pass.
    private static CheckResult Clean(params Diagnostic[] diagnostics) => Golden("problem2-hollowed") with
    {
        Outcome = CheckOutcome.Pass,
        ExitCode = ExitCodes.Success,
        Findings = [],
        Suppressed = [],
        Diagnostics = diagnostics,
    };
}
