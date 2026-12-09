// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Cli.IntegrationTests.Check;
using Xping.Cli.Record;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Findings;
using Xping.Core.Git;
using Xping.Core.Rules;
using Xping.Core.Runs;
using Xping.History;
using Xping.History.Model;
using Xping.History.Serialization;
using Xping.History.Stores;
using Xping.Providers;
using Xping.Testing;

using static Xping.Cli.IntegrationTests.Record.RecordHarness;

namespace Xping.Cli.IntegrationTests.Record;

/// <summary><c>record</c>'s change stage (Spec 083 §5.2, §12.3), over Spec 040 §11.2's setup.</summary>
public sealed class RecordChangeTests : IDisposable
{
    private const string Before = """
        using Xunit;

        namespace Acme.Cart.Tests;

        public class CartTests
        {
            // xping:fp cart-adds-item
            [Fact]
            public void AddsItem()
            {
                var cart = new Cart();

                cart.Add(new Item("SKU-1", 2, 9.99m));

                Assert.Single(cart.Lines);
                Assert.Equal(19.98m, cart.Total);
            }

            // xping:fp cart-starts-empty
            [Fact]
            public void StartsEmpty()
            {
                var cart = new Cart();

                Assert.Empty(cart.Lines);
                Assert.Equal(0m, cart.Total);
            }
        }
        """;

    // An assertion removed (XP001) and a suppressed skip (XP003).
    private const string After = """
        using Xunit;

        namespace Acme.Cart.Tests;

        public class CartTests
        {
            // xping:fp cart-adds-item
            [Fact]
            public void AddsItem()
            {
                var cart = new Cart();

                cart.Add(new Item("SKU-1", 2, 9.99m));

                Assert.Single(cart.Lines);
            }

            // xping:fp cart-starts-empty
            // xping:ignore XP003: tracked in the cart epic
            [Fact(Skip = "flaky")]
            public void StartsEmpty()
            {
                var cart = new Cart();

                Assert.Empty(cart.Lines);
                Assert.Equal(0m, cart.Total);
            }
        }
        """;

    private readonly TempGitRepo _repo;
    private readonly HistoryBranch _history;
    private readonly string _parent;
    private readonly List<TempGitRepo> _clones = [];

    public RecordChangeTests()
    {
        _repo = TempGitRepo.Init();
        _repo.Commit("init", ("README.md", "# shop\n"));
        _parent = _repo.Commit("tests", ("tests/CartTests.cs", Before));
        _history = HistoryBranch.Create();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        foreach (TempGitRepo clone in _clones)
            clone.Dispose();
        _repo.Dispose();
        _history.Dispose();
    }

    [Fact]
    public async Task RecordWritesAChangeFileWithTheRunFiles()
    {
        string head = Weaken();
        Place(_repo, tests: [("AddsItem", "passed")]);

        RecordRun run = await RecordAsync(_repo, Push(head));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(1, _history.Commits());
        Assert.Single(RunFiles());
        ChangeFile change = Change(head);
        Assert.Equal(_parent, change.ParentSha);
        Assert.Equal([new ChangeFindingCount("XP001", 1, 0), new ChangeFindingCount("XP003", 0, 1)], change.Findings);
        Assert.Equal($"Counted change {head[..7]}: 1 finding, 1 suppressed.", run.Lines[^1]);
        Assert.StartsWith("Recorded runs/", run.Lines[0], StringComparison.Ordinal);
        Assert.DoesNotContain(DiagnosticCodes.ChangeNotAnalyzed, run.Codes);
    }

    [Fact]
    public async Task ASecondJobOfTheSameCommitDoesNotAnalyzeAgain()
    {
        string head = Weaken();
        Place(_repo, "a", job: "unit", tests: [("AddsItem", "passed")]);
        Place(_repo, "b", job: "integration", tests: [("Checkout", "passed")]);
        await RecordAsync(_repo, Push(head, job: "unit"), Options("a/*"));
        CountingRule counting = new();

        RecordRun second = await RecordAsync(_repo, Push(head, job: "integration"), Options("b/*"), rules: [counting]);

        Assert.Equal(ExitCodes.Success, second.ExitCode);
        Assert.Equal(0, counting.Reads);
        Assert.Single(ChangeFiles());
        Assert.Equal(2, RunFiles().Length);
        Assert.DoesNotContain(second.Lines, line => line.StartsWith("Counted change", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TwoLegsRacingWriteOneChangeFile()
    {
        string head = Weaken();
        Place(_repo, "a", job: "unit", tests: [("AddsItem", "passed")]);
        Place(_repo, "b", job: "integration", tests: [("Checkout", "passed")]);
        await RecordAsync(_repo, Push(head, job: "unit"), Options("a/*"));

        // The loser opened the history before the winner's append landed.
        TestHistoryFactory stale = new(() => new StaleChangesStore(_history.Store(writable: true)));
        RecordRun loser = await RecordAsync(_repo, Push(head, job: "integration"), Options("b/*"), stale);

        Assert.Equal(ExitCodes.Success, loser.ExitCode);
        Assert.DoesNotContain(DiagnosticCodes.RunAlreadyRecorded, loser.Codes);
        Assert.DoesNotContain(DiagnosticCodes.ChangeNotAnalyzed, loser.Codes);
        Assert.Single(ChangeFiles());
        Assert.Equal(2, RunFiles().Length);
        Assert.DoesNotContain(loser.Lines, line => line.StartsWith("Counted change", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AParentThatCannotBeFetchedIsXPD072AndTheRunIsRecorded()
    {
        string head = Weaken();
        TempGitRepo clone = Shallow(head);
        clone.Run("remote", "set-url", "origin", Path.Combine(Path.GetTempPath(), "xping-no-such-origin-" + Guid.NewGuid().ToString("N")));
        Place(clone, tests: [("AddsItem", "passed")]);

        RecordRun run = await RecordAsync(clone, Push(head));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.StartsWith(
            $"Change {head[..7]} not analyzed: ", run.Single(DiagnosticCodes.ChangeNotAnalyzed).Message, StringComparison.Ordinal);
        Assert.EndsWith(
            ". Its run is recorded; its findings are not counted.", run.Single(DiagnosticCodes.ChangeNotAnalyzed).Message, StringComparison.Ordinal);
        Assert.Single(RunFiles());
        Assert.Empty(ChangeFiles());
    }

    [Fact]
    public async Task AShallowCheckoutNeverDeepens()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("The recording git is a shell script.");
            return;
        }

        string head = Weaken();
        TempGitRepo clone = Shallow(head);
        Place(clone, tests: [("AddsItem", "passed")]);
        string log = Path.Combine(clone.Root, ".git", "xping-calls.log");

        RecordRun run = await RecordAsync(clone, Push(head), git: new GitRunner(RecordingGit(log)));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.DoesNotContain(DiagnosticCodes.ChangeNotAnalyzed, run.Codes);
        Assert.Equal(_parent, Change(head).ParentSha);
        string[] calls = await File.ReadAllLinesAsync(log, Ct);
        string fetch = Assert.Single(calls, call => call.Split(' ').Contains("fetch"));
        Assert.Contains("--depth=1", fetch, StringComparison.Ordinal);
        Assert.Contains(_parent, fetch, StringComparison.Ordinal);
        Assert.DoesNotContain(calls, call => call.Contains("--deepen", StringComparison.Ordinal));
        // Only §8's local ancestry check of the commit walk, never a merge-base search that would deepen.
        Assert.DoesNotContain(calls, call => call.Split(' ').Contains("merge-base") && !call.Contains("--is-ancestor", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AnExceptionInTheChangeStageIsXPD072AndTheRunIsRecorded()
    {
        string head = Weaken();
        Place(_repo, tests: [("AddsItem", "passed")]);

        RecordRun run = await RecordAsync(_repo, Push(head), rules: [new ThrowingRule()]);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Contains(
            "System.InvalidOperationException: a broken rule", run.Single(DiagnosticCodes.ChangeNotAnalyzed).Message, StringComparison.Ordinal);
        Assert.Single(RunFiles());
        Assert.Empty(ChangeFiles());
    }

    [Fact]
    public async Task AScheduledRunWritesNoChangeFile()
    {
        string head = Weaken();
        Place(_repo, tests: [("AddsItem", "passed")]);

        RecordRun run = await RecordAsync(_repo, Push(head) with { Event = RunEvent.Scheduled });

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Single(RunFiles());
        Assert.Empty(ChangeFiles());
        Assert.DoesNotContain(DiagnosticCodes.ChangeNotAnalyzed, run.Codes);
    }

    [Fact]
    public async Task ARootCommitWritesNoChangeFile()
    {
        using TempGitRepo root = TempGitRepo.Init();
        string head = root.Commit("init", ("tests/CartTests.cs", Before));
        Place(root, tests: [("AddsItem", "passed")]);

        RecordRun run = await RecordAsync(root, Push(head));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Single(RunFiles());
        Assert.Empty(ChangeFiles());
        Assert.DoesNotContain(DiagnosticCodes.ChangeNotAnalyzed, run.Codes);
    }

    [Fact]
    public async Task HeadDifferentFromTheRunCommitIsXPD072()
    {
        Weaken();
        Place(_repo, tests: [("AddsItem", "passed")]);

        RecordRun run = await RecordAsync(_repo, Push(_parent));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.StartsWith("HEAD is not the run's commit", run.Single(DiagnosticCodes.ChangeNotAnalyzed).Message, StringComparison.Ordinal);
        Assert.Single(RunFiles());
        Assert.Empty(ChangeFiles());
    }

    [Fact]
    public async Task AChangeWithNoFindingsWritesAnEmptyList()
    {
        string head = _repo.Commit("docs", ("README.md", "# shop\n\nNow with a cart.\n"));
        Place(_repo, tests: [("AddsItem", "passed")]);

        RecordRun run = await RecordAsync(_repo, Push(head));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Empty(Change(head).Findings);
        Assert.Contains("\"findings\":[]", _history.Show(HistoryPaths.Change(head)), StringComparison.Ordinal);
        Assert.Equal($"Counted change {head[..7]}: 0 findings.", run.Lines[^1]);
    }

    [Fact]
    public async Task NothingRecordedMeansNoChangeFile()
    {
        string head = Weaken();
        CountingRule counting = new();

        RecordRun run = await RecordAsync(_repo, Push(head), rules: [counting]);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Contains(DiagnosticCodes.NothingRecorded, run.Codes);
        Assert.Equal(0, counting.Reads);
        Assert.Empty(ChangeFiles());
    }

    private string Weaken() => _repo.Commit("weaken", ("tests/CartTests.cs", After));

    private TempGitRepo Shallow(string head)
    {
        TempGitRepo clone = TempGitRepo.ShallowCloneOf(_repo, head);
        _clones.Add(clone);
        Assert.False(clone.Has(_parent));
        return clone;
    }

    private Task<RecordRun> RecordAsync(
        TempGitRepo repo,
        ProviderContext context,
        RecordOptions? options = null,
        TestHistoryFactory? history = null,
        GitRunner? git = null,
        IReadOnlyList<IRule>? rules = null) =>
        RunAsync(
            repo.Root,
            context,
            options ?? Options("out/*"),
            history ?? new TestHistoryFactory(() => _history.Store(writable: true)),
            git: git,
            rules: rules,
            cancellationToken: Ct);

    private static void Place(TempGitRepo repo, string folder = "out", string job = "test", params (string Name, string Outcome)[] tests) =>
        RecordHarness.Place(repo.Root, folder + "/session.json", SessionJson(job: job, tests: tests));

    private string[] RunFiles() => [.. _history.Paths().Where(path => path.StartsWith(HistoryPaths.Runs, StringComparison.Ordinal))];

    private string[] ChangeFiles() => [.. _history.Paths().Where(path => path.StartsWith(HistoryPaths.Changes, StringComparison.Ordinal))];

    private ChangeFile Change(string head)
    {
        string path = HistoryPaths.Change(head);
        Assert.Equal([path], ChangeFiles());
        return HistoryJson.ReadChange(Encoding.UTF8.GetBytes(_history.Show(path)), path).Value
            ?? throw new InvalidOperationException("Not a change file: " + path);
    }

    // A git that logs its arguments, then runs the real git.
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private static string RecordingGit(string log)
    {
        string script = Path.Combine(Path.GetDirectoryName(log)!, "recording-git");
        File.WriteAllText(script, $"#!/bin/sh\nprintf '%s\\n' \"$*\" >> '{log}'\nexec git \"$@\"\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return script;
    }

    /// <summary>Counts how often the rule engine reads its descriptor: zero means no evaluation ran.</summary>
    private sealed class CountingRule : IRule
    {
        public int Reads { get; private set; }

        public RuleDescriptor Descriptor
        {
            get
            {
                Reads++;
                return RuleCatalog.All[0];
            }
        }

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken) => [];
    }

    /// <summary>A rule whose descriptor throws, so the engine itself fails (a caught rule failure would be XPD030).</summary>
    private sealed class ThrowingRule : IRule
    {
        public RuleDescriptor Descriptor => throw new InvalidOperationException("a broken rule");

        public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken) => [];
    }

    /// <summary>A store whose snapshot predates a sibling's change file: the append then finds it there.</summary>
    private sealed class StaleChangesStore(IHistoryStore inner) : IHistoryStore, IAsyncDisposable
    {
        public async Task<IHistorySnapshot?> OpenAsync(CancellationToken cancellationToken) =>
            await inner.OpenAsync(cancellationToken) is { } snapshot ? new StaleSnapshot(snapshot) : null;

        public Task<AppendResult> AppendRunAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken) =>
            inner.AppendRunAsync(path, content, cancellationToken);

        public Task<IReadOnlyList<AppendResult>> AppendRunsAsync(
            IReadOnlyList<KeyValuePair<string, ReadOnlyMemory<byte>>> files, CancellationToken cancellationToken) =>
            inner.AppendRunsAsync(files, cancellationToken);

        public Task<CompactResult> CommitCompactionAsync(
            IHistorySnapshot basedOn, IReadOnlyDictionary<string, ReadOnlyMemory<byte>?> changes, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("record never compacts.");

        public ValueTask DisposeAsync() => inner is IAsyncDisposable disposable ? disposable.DisposeAsync() : ValueTask.CompletedTask;

        private sealed class StaleSnapshot(IHistorySnapshot inner) : IHistorySnapshot
        {
            public string Version => inner.Version;

            public IReadOnlyList<string> List(string prefix) =>
                [.. inner.List(prefix).Where(path => !path.StartsWith(HistoryPaths.Changes, StringComparison.Ordinal))];

            public Task<ReadOnlyMemory<byte>?> ReadAsync(string path, CancellationToken cancellationToken) =>
                inner.ReadAsync(path, cancellationToken);

            public Task<IReadOnlyDictionary<string, ReadOnlyMemory<byte>>> ReadManyAsync(
                IReadOnlyList<string> paths, CancellationToken cancellationToken) =>
                inner.ReadManyAsync(paths, cancellationToken);
        }
    }
}
