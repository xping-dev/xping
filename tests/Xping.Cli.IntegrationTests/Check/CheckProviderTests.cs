// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Core.Runs;
using Xping.Providers;
using Xping.Providers.Comments;
using Xping.Testing;
using Xping.Testing.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.IntegrationTests.Check;

/// <summary>
/// <c>xping check</c> with a provider (Spec 038 phase 3): the provider stage, the capability notes,
/// posting, and the missing inputs of §5.1 that a provider decides.
/// </summary>
public sealed class CheckProviderTests : IDisposable
{
    private readonly List<IDisposable> _cleanup = [];

    public void Dispose()
    {
        foreach (IDisposable item in _cleanup)
            item.Dispose();
    }

    private T Own<T>(T item)
        where T : IDisposable
    {
        _cleanup.Add(item);
        return item;
    }

    /// <summary>main: the block policy, a test; feature: an assertion removed (XP001 block).</summary>
    private (TempGitRepo Repo, string Base, string Head) Weakened(string? baseConfig = null)
    {
        TempGitRepo repo = Own(TempGitRepo.Init());
        string baseSha = repo.Commit(
            "base",
            (".xping.yml", baseConfig ?? CheckCiTests.BlockPolicy),
            ("src/Cart.cs", CheckCiTests.Production),
            ("tests/CartTests.cs", CheckCiTests.Tests));
        repo.Run("checkout", "-q", "-b", "feature");
        string head = repo.Commit("weaken", ("tests/CartTests.cs", CheckCiTests.WeakenedTests));
        return (repo, baseSha, head);
    }

    // No history ref yet: "missing", no diagnostic, so the results below hold only what each test is about.
    private TestHistoryFactory NoHistory()
    {
        HistoryBranch history = Own(HistoryBranch.Create());
        return new TestHistoryFactory(() => history.Store());
    }

    private string SummaryPath() => Path.Combine(Own(new TempDirectory()).Path, "step-summary.md");

    private static Diagnostic[] Notes(CheckResult result) =>
        [.. result.Diagnostics.Where(d => d.Code == DiagnosticCodes.CapabilityUnavailable)];

    private static string[] Stages(CheckResult result) => [.. result.Timing!.Stages.Select(stage => stage.Name)];

    [Fact]
    public void APullRequestIsCommentedOnAndSummarized()
    {
        (TempGitRepo repo, string baseSha, string head) = Weakened();
        var comments = new FakeVcsProvider();
        string summary = SummaryPath();

        CheckRun run = CheckHarness.Run(
            repo.Root, ["--format", "json"], [CheckHarness.Adapter(CheckHarness.PullRequest(baseSha, head), comments, summary)], NoHistory());

        Assert.Equal(ExitCodes.Blocked, run.ExitCode);
        CheckResult result = run.Result;
        Assert.Equal(SessionCiProvider.GitHub, result.Inputs.Provider);
        Assert.Equal(new PullRequestInput(7, "main", "feature"), result.Inputs.PullRequest);
        Assert.Empty(Notes(result));
        Assert.Equal(1, comments.Count("create"));
        Assert.StartsWith(CommentPublisher.Marker, comments.Existing!.Body, StringComparison.Ordinal);
        Assert.Contains("XP001", File.ReadAllText(summary), StringComparison.Ordinal);
        Assert.Equal(CheckStages.Posting, Stages(result)[^1]);
    }

    [Fact]
    public void AForkPullRequestGetsASummaryAndANote()
    {
        (TempGitRepo repo, string baseSha, string head) = Weakened();
        ProviderContext pr = CheckHarness.PullRequest(baseSha, head);
        ProviderContext fork = pr with { PullRequest = pr.PullRequest! with { IsFork = true } };
        var comments = new FakeVcsProvider();
        string summary = SummaryPath();

        CheckRun run = CheckHarness.Run(repo.Root, ["--format", "json"], [CheckHarness.Adapter(fork, comments, summary)], NoHistory());

        Assert.Equal(ExitCodes.Blocked, run.ExitCode);
        Assert.Empty(comments.Calls);
        Diagnostic note = Assert.Single(Notes(run.Result));
        Assert.Equal(DiagnosticSeverity.Info, note.Severity);
        Assert.Equal(
            "No PR comment from this job: it doesn't comment on pull requests from forks; the CI summary has the report.", note.Message);
        Assert.Contains("XP001", File.ReadAllText(summary), StringComparison.Ordinal);
    }

    [Fact]
    public void AMissingTokenIsANoteNeverAnError()
    {
        (TempGitRepo repo, string baseSha, string head) = Weakened();
        ProviderContext context = CheckHarness.PullRequest(baseSha, head) with { Tokens = TokenPresence.None };
        var comments = new FakeVcsProvider();

        CheckRun run = CheckHarness.Run(
            repo.Root, ["--format", "json"], [CheckHarness.Adapter(context, comments, SummaryPath(), ProviderSecrets.None)], NoHistory());

        // The exit code is the outcome's: the note changes nothing.
        Assert.Equal(ExitCodes.Blocked, run.ExitCode);
        Assert.Equal(CheckOutcome.Block, run.Result.Outcome);
        Assert.Empty(comments.Calls);
        Diagnostic note = Assert.Single(Notes(run.Result));
        Assert.Equal(DiagnosticSeverity.Info, note.Severity);
        Assert.Equal("No PR comment: GITHUB_TOKEN is not set; the CI summary has the report.", note.Message);
    }

    [Fact]
    public void NoCommentSkipsTheCommentAndItsNote()
    {
        (TempGitRepo repo, string baseSha, string head) = Weakened();
        var comments = new FakeVcsProvider();
        string summary = SummaryPath();
        ProviderContext noToken = CheckHarness.PullRequest(baseSha, head) with { Tokens = TokenPresence.None };

        CheckRun withToken = CheckHarness.Run(
            repo.Root, ["--format", "json", "--no-comment"], [CheckHarness.Adapter(CheckHarness.PullRequest(baseSha, head), comments, summary)], NoHistory());
        CheckRun withoutToken = CheckHarness.Run(
            repo.Root, ["--format", "json", "--no-comment"], [CheckHarness.Adapter(noToken, comments, SummaryPath(), ProviderSecrets.None)], NoHistory());

        Assert.Empty(comments.Calls);
        Assert.Empty(Notes(withToken.Result));
        Assert.Empty(Notes(withoutToken.Result));
        Assert.True(File.Exists(summary));
    }

    [Fact]
    public void APushRunHasNoDiff()
    {
        (TempGitRepo repo, _, string head) = Weakened();
        ProviderContext push = new()
        {
            Provider = SessionCiProvider.GitHub,
            Event = RunEvent.Push,
            ServerUrl = new Uri("https://github.com"),
            ApiUrl = new Uri("https://api.github.com"),
            Repository = "acme/shop",
            RunId = "77",
            CommitSha = head,
            Branch = "feature",
            DefaultBranch = "main",
            Tokens = new TokenPresence(Api: true, HistoryWriter: false),
        };
        var comments = new FakeVcsProvider();
        string summary = SummaryPath();

        CheckRun run = CheckHarness.Run(repo.Root, ["--format", "json"], [CheckHarness.Adapter(push, comments, summary)], NoHistory());

        // No range: no diff rules, so the removed assertion isn't seen; XP005 would run on results.
        Assert.Equal(ExitCodes.Success, run.ExitCode);
        CheckResult result = run.Result;
        Assert.Null(result.Inputs.Base);
        Assert.Null(result.Inputs.Changes);
        Assert.Equal(new HeadInput(head, "feature"), result.Inputs.Head);
        Assert.Equal(RunEvent.Push, result.Inputs.Event);
        Assert.Contains(DiagnosticCodes.RuleSkipped, CheckHarness.Codes(result));
        Assert.Empty(result.Findings);

        // Nothing to comment on, and no note saying so (§5.2); the summary is still written.
        Assert.Empty(Notes(result));
        Assert.Empty(comments.Calls);
        Assert.True(File.Exists(summary));
    }

    [Fact]
    public void AnInvalidBaseConfigUsesTheDefaults()
    {
        (TempGitRepo repo, _, _) = Weakened(baseConfig: CheckCiTests.InvalidConfig);
        repo.Commit("fix config", (".xping.yml", CheckCiTests.BlockPolicy));

        CheckRun run = CheckHarness.Run(repo.Root, ["--base", "main", "--format", "json"]);

        // A broken base file never blocks the PR that fixes it (Spec 005 §8): XPD012, not exit 2.
        Assert.NotEqual(ExitCodes.InputError, run.ExitCode);
        Assert.NotEqual(CheckOutcome.Error, run.Result.Outcome);
        Assert.Contains(DiagnosticCodes.BaseConfigUnusable, CheckHarness.Codes(run.Result));
    }

    [Fact]
    public void TwoProvidersExit2()
    {
        (TempGitRepo repo, _, _) = Weakened();
        FakeProviderAdapter github = new(SessionCiProvider.GitHub) { Active = true };
        FakeProviderAdapter gitlab = new(SessionCiProvider.GitLab) { Active = true };

        CheckRun run = CheckHarness.Run(repo.Root, ["--format", "json"], [github, gitlab]);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal([DiagnosticCodes.ProviderAmbiguous], CheckHarness.Codes(run.Result));
        Assert.Equal(["startup", "provider"], Stages(run.Result));
        Assert.Contains("pass --provider", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void AnErrorResultIsStillPosted()
    {
        (TempGitRepo repo, string baseSha, _) = Weakened();
        string head = repo.Commit("break config", (".xping.yml", CheckCiTests.InvalidConfig));
        const string old = CommentPublisher.Marker + "\nAn earlier report.";
        var comments = new FakeVcsProvider { Existing = new VcsComment(new VcsCommentRef("{\"id\":1}"), old) };
        string summary = SummaryPath();

        CheckRun run = CheckHarness.Run(
            repo.Root, ["--format", "json"], [CheckHarness.Adapter(CheckHarness.PullRequest(baseSha, head), comments, summary)], NoHistory());

        // §4.8: the old comment would read as current, so it gets the error body.
        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(CheckOutcome.Error, run.Result.Outcome);
        Assert.Equal(1, comments.Count("update"));
        Assert.NotEqual(old, comments.Existing!.Body);
        Assert.Contains("polcy", comments.Existing.Body, StringComparison.Ordinal);
        Assert.Contains("polcy", File.ReadAllText(summary), StringComparison.Ordinal);
        Assert.Contains(CheckStages.Posting, Stages(run.Result));
    }

    [Fact]
    public void ACommentClientThatThrowsIsXPD050()
    {
        (TempGitRepo repo, string baseSha, string head) = Weakened();
        string summary = SummaryPath();

        CheckRun run = CheckHarness.Run(
            repo.Root,
            ["--format", "json"],
            [CheckHarness.Adapter(CheckHarness.PullRequest(baseSha, head), new ThrowingVcsProvider(), summary)],
            NoHistory());

        Assert.Equal(ExitCodes.Blocked, run.ExitCode);
        Diagnostic notPosted = Assert.Single(run.Result.Diagnostics, d => d.Code == DiagnosticCodes.CommentNotPosted);
        Assert.Equal("The PR comment was not posted: System.InvalidOperationException.", notPosted.Message);
        Assert.DoesNotContain("comment client broke", run.Output, StringComparison.Ordinal);

        // The summary ran after the comment, with its diagnostic (§4.8).
        Assert.Contains("The PR comment was not posted", File.ReadAllText(summary), StringComparison.Ordinal);
    }

    [Fact]
    public void TheTokenNeverReachesTheOutput()
    {
        (TempGitRepo repo, string baseSha, string head) = Weakened();

        CheckRun run = CheckHarness.Run(
            repo.Root,
            ["--format", "json", "--verbose"],
            [CheckHarness.Adapter(CheckHarness.PullRequest(baseSha, head), new ThrowingVcsProvider(), SummaryPath())],
            NoHistory());

        Assert.DoesNotContain(CheckHarness.Token, run.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(CheckHarness.Token, run.Error, StringComparison.Ordinal);
    }
}
