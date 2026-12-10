// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.History;
using Xping.Testing;

namespace Xping.Cli.IntegrationTests.Check;

/// <summary><c>xping check</c>'s history stage (Spec 038 §4.5) over a history branch in a local bare repository.</summary>
public sealed class CheckHistoryTests : IDisposable
{
    private const string Environment = "linux-x64/test";
    private const string CartKey = "fqn:Acme.Tests.CartTests.AddCounts";
    private const string OtherKey = "fqn:Acme.Tests.OtherTests.Unrelated";

    private readonly List<IDisposable> _cleanup = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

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

    private (TempGitRepo Repo, string Base, string Head) Weakened(string config = CheckCiTests.BlockPolicy)
    {
        TempGitRepo repo = Own(TempGitRepo.Init());
        string baseSha = repo.Commit(
            "base", (".xping.yml", config), ("src/Cart.cs", CheckCiTests.Production), ("tests/CartTests.cs", CheckCiTests.Tests));
        repo.Run("checkout", "-q", "-b", "feature");
        string head = repo.Commit("weaken", ("tests/CartTests.cs", CheckCiTests.WeakenedTests));
        return (repo, baseSha, head);
    }

    /// <summary>Twelve default-branch runs of the cart test and an unrelated one.</summary>
    private async Task<HistoryBranch> HistoryAsync(bool compact = false)
    {
        HistoryBranch history = Own(HistoryBranch.Create());
        await history.AppendAsync(
            Enumerable.Range(0, 12).Select(i => history.NewRun(
                Environment, HistoryBranch.Pass(CartKey, 100 + i), HistoryBranch.Pass(OtherKey, 50))),
            Ct);
        if (compact)
            await history.CompactAsync(Ct);
        return history;
    }

    private CheckRun PullRequest(TempGitRepo repo, string baseSha, string head, TestHistoryFactory history) =>
        CheckHarness.Run(
            repo.Root,
            ["--format", "json"],
            [CheckHarness.Adapter(CheckHarness.PullRequest(baseSha, head), new Xping.Testing.Providers.FakeVcsProvider(), Path.Combine(Own(new TempDirectory()).Path, "summary.md"))],
            history);

    [Fact]
    public async Task HistoryIsReadForTheChangedTests()
    {
        (TempGitRepo repo, string baseSha, string head) = Weakened();
        HistoryBranch history = await HistoryAsync();

        CheckRun run = PullRequest(repo, baseSha, head, new TestHistoryFactory(() => history.Store()));

        Assert.Equal(ExitCodes.Blocked, run.ExitCode);
        Assert.Equal(new HistoryInput(HistoryState.Available, CheckHarness.HistoryRef, 12), run.Result.Inputs.History);
        Assert.DoesNotContain(DiagnosticCodes.HistoryUnavailable, CheckHarness.Codes(run.Result));
        Assert.Contains(CheckStages.History, run.Result.Timing!.Stages.Select(stage => stage.Name));
    }

    [Fact]
    public void NoHistoryRefGivesDiffOnlyVerdicts()
    {
        (TempGitRepo repo, string baseSha, string head) = Weakened();
        HistoryBranch empty = Own(HistoryBranch.Create());

        CheckRun run = PullRequest(repo, baseSha, head, new TestHistoryFactory(() => empty.Store()));

        // Before the first record: "missing", no diagnostic (Spec 026 §9); the diff rules still block.
        Assert.Equal(ExitCodes.Blocked, run.ExitCode);
        Assert.Equal(new HistoryInput(HistoryState.Missing, CheckHarness.HistoryRef), run.Result.Inputs.History);
        Assert.DoesNotContain(DiagnosticCodes.HistoryUnavailable, CheckHarness.Codes(run.Result));
        Assert.Contains(run.Result.Findings, finding => finding.RuleId == "XP001");
    }

    [Fact]
    public void AFailedHistoryFetchIsAWarning()
    {
        (TempGitRepo repo, string baseSha, string head) = Weakened();
        HistoryBranch gone = Own(HistoryBranch.Create());
        Directory.Delete(gone.Root, recursive: true);

        CheckRun run = PullRequest(repo, baseSha, head, new TestHistoryFactory(() => gone.Store()));

        Assert.Equal(ExitCodes.Blocked, run.ExitCode);
        Assert.Equal(new HistoryInput(HistoryState.Unreadable, CheckHarness.HistoryRef), run.Result.Inputs.History);
        Diagnostic unavailable = Assert.Single(run.Result.Diagnostics, d => d.Code == DiagnosticCodes.HistoryUnavailable);
        Assert.Equal(DiagnosticSeverity.Warning, unavailable.Severity);
    }

    [Fact]
    public void AnExceptionInHistoryIsAWarning()
    {
        (TempGitRepo repo, string baseSha, string head) = Weakened();

        CheckRun run = PullRequest(repo, baseSha, head, new TestHistoryFactory(() => throw new InvalidOperationException("history broke")));

        // §6.2: XPD042 naming the type only; the check goes on without history.
        Assert.Equal(ExitCodes.Blocked, run.ExitCode);
        Diagnostic unavailable = Assert.Single(run.Result.Diagnostics, d => d.Code == DiagnosticCodes.HistoryUnavailable);
        Assert.Equal("History is unavailable: System.InvalidOperationException.", unavailable.Message);
        Assert.Equal(HistoryState.Unreadable, run.Result.Inputs.History!.State);
    }

    [Fact]
    public void AHistoryRefOnTheDefaultBranchExits2()
    {
        const string config = """
            schemaVersion: "1.0"
            history:
              ref: main
            """;
        (TempGitRepo repo, string baseSha, string head) = Weakened(config);
        var history = new TestHistoryFactory(() => throw new InvalidOperationException("never opened"));

        CheckRun run = PullRequest(repo, baseSha, head, history);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(CheckOutcome.Error, run.Result.Outcome);
        Assert.Contains(DiagnosticCodes.HistoryRefRefused, CheckHarness.Codes(run.Result));
        Assert.Equal(0, history.Opens);
    }

    [Fact]
    public void AHistoryRefOnTheDefaultBranchExits2EvenWithNothingToLookUp()
    {
        const string config = """
            schemaVersion: "1.0"
            history:
              ref: main
            """;
        TempGitRepo repo = Own(TempGitRepo.Init());
        string baseSha = repo.Commit("base", (".xping.yml", config), ("tests/CartTests.cs", CheckCiTests.Tests));
        repo.Run("checkout", "-q", "-b", "feature");
        string head = repo.Commit("docs", ("README.md", "# Acme\n"));

        CheckRun run = PullRequest(repo, baseSha, head, new TestHistoryFactory(() => null));

        // §4.5: the ref check runs before the skip, so the exit code doesn't depend on what the PR touches.
        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Contains(DiagnosticCodes.HistoryRefRefused, CheckHarness.Codes(run.Result));
    }

    [Fact]
    public void NothingToLookUpSkipsTheRead()
    {
        TempGitRepo repo = Own(TempGitRepo.Init());
        string baseSha = repo.Commit("base", ("tests/CartTests.cs", CheckCiTests.Tests));
        repo.Run("checkout", "-q", "-b", "feature");
        string head = repo.Commit("docs", ("README.md", "# Acme\n"));
        var history = new TestHistoryFactory(() => throw new InvalidOperationException("never opened"));

        CheckRun run = PullRequest(repo, baseSha, head, history);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(0, history.Opens);
        Assert.Null(run.Result.Inputs.History);
    }

    [Fact]
    public async Task OnlyTheNeededShardsAreRead()
    {
        (TempGitRepo repo, string baseSha, string head) = Weakened();
        HistoryBranch history = await HistoryAsync(compact: true);
        RecordingHistoryStore? store = null;
        Assert.NotEqual(HistoryPaths.Shard(CartKey), HistoryPaths.Shard(OtherKey));

        CheckRun run = PullRequest(repo, baseSha, head, new TestHistoryFactory(() => store = new RecordingHistoryStore(history.Store())));

        Assert.Equal(HistoryState.Available, run.Result.Inputs.History!.State);
        Assert.Contains(HistoryPaths.Shard(CartKey), store!.Read);
        Assert.DoesNotContain(HistoryPaths.Shard(OtherKey), store.Read);
    }

    [Fact]
    public async Task NoContextReadsTheLocalHistoryRef()
    {
        (TempGitRepo repo, _, _) = Weakened();
        HistoryBranch history = await HistoryAsync();
        history.FetchInto(repo);

        // No provider and the production store factory: the local ref, never a fetch (§3).
        CheckRun run = CheckHarness.Run(repo.Root, ["--base", "main", "--format", "json"]);

        Assert.Equal(ExitCodes.Blocked, run.ExitCode);
        Assert.Equal(new HistoryInput(HistoryState.Available, CheckHarness.HistoryRef, 12), run.Result.Inputs.History);
    }

    [Fact]
    public void NoContextWithoutTheLocalRefIsMissing()
    {
        (TempGitRepo repo, _, _) = Weakened();

        CheckRun run = CheckHarness.Run(repo.Root, ["--base", "main", "--format", "json"]);

        Assert.Equal(new HistoryInput(HistoryState.Missing, CheckHarness.HistoryRef), run.Result.Inputs.History);
        Assert.DoesNotContain(DiagnosticCodes.HistoryUnavailable, CheckHarness.Codes(run.Result));
    }
}
