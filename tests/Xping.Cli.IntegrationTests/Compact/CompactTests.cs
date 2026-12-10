// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using Xping.Cli.Compact;
using Xping.Cli.IntegrationTests.Check;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Rules.Inputs;
using Xping.Core.Runs;
using Xping.History;
using Xping.History.Git;
using Xping.History.Model;
using Xping.History.Projection;
using Xping.History.Serialization;
using Xping.History.Stores;
using Xping.History.Verification;
using Xping.Providers;
using Xping.Session.Models;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;
using Xping.Session.Serialization;
using Xping.Testing;

using static Xping.Cli.IntegrationTests.Compact.CompactHarness;

namespace Xping.Cli.IntegrationTests.Compact;

/// <summary><c>xping compact</c> end to end (Spec 041 §11.2), over a history branch in a local bare repository.</summary>
public sealed class CompactTests : IDisposable
{
    private static readonly string Fixture = RepositoryPaths.Combine("samples", "compact");

    private readonly TempGitRepo _repo;
    private readonly HistoryBranch _history;
    private readonly string _head;

    public CompactTests()
    {
        _repo = TempGitRepo.Init();
        _head = _repo.Commit("init", ("README.md", "# shop\n"));
        _history = HistoryBranch.Create();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _repo.Dispose();
        _history.Dispose();
    }

    private TestHistoryFactory Factory() => new(() => _history.Store(writable: true));

    private Task<CompactRun> CompactAsync(
        ProviderContext? context = null,
        CompactOptions? options = null,
        TestHistoryFactory? history = null,
        IHistoryVerifier? verifier = null,
        DateTimeOffset? now = null) =>
        RunAsync(_repo.Root, context ?? Scheduled(_head), options ?? Options(), history ?? Factory(), verifier, now, Ct);

    private string[] RunFiles() => [.. _history.Paths().Where(path => path.StartsWith(HistoryPaths.Runs, StringComparison.Ordinal))];

    private Task AppendAsync(params RunFile[] runs) => _history.AppendAsync(runs, Ct);

    // ---- Breakdown acceptance ----

    [Fact]
    public async Task AFixtureHistoryCompactsToTheExpectedStats()
    {
        Seed(_history, ReadTree(Path.Combine(Fixture, "before")));

        CompactRun run = await CompactAsync();

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Empty(run.Diagnostics);
        Assert.Equal(
            [
                "Folded 12 runs into 3 stats shards.",
                "Deleted 12 runs started before 2026-07-01T03:00:00Z (retainDays 90).",
                $"Dropped {RunFileNames.Path(LateRun())}: started before 2026-06-11T03:00:00Z, which retention already passed.",
            ],
            run.Lines);

        SortedDictionary<string, byte[]> expected = ReadTree(Path.Combine(Fixture, "after"));
        SortedDictionary<string, byte[]> actual = Normalized(TipTree(_history));
        Assert.Equal(expected.Keys, actual.Keys);
        foreach (string path in expected.Keys)
            Assert.True(expected[path].AsSpan().SequenceEqual(actual[path]), $"{path} differs from the fixture.");
    }

    [Fact]
    public async Task ASecondRunIsANoOp()
    {
        Seed(_history, ReadTree(Path.Combine(Fixture, "before")));
        Assert.Equal(ExitCodes.Success, (await CompactAsync()).ExitCode);
        int commits = _history.Commits();

        CompactRun again = await CompactAsync();

        Assert.Equal(ExitCodes.Success, again.ExitCode);
        Assert.Equal(["Nothing to compact."], again.Lines);
        Assert.Equal(commits, _history.Commits());
    }

    [Fact]
    public async Task ARecordDuringCompactLosesNothing()
    {
        await AppendAsync(Run(1, Linux, Now.AddDays(-2)));
        RunFile landed = Run(2, Linux, Now.AddDays(-1));
        TestHistoryFactory history = new(() => new ScriptedCompactStore(_history.Store(writable: true))
        {
            BeforeCommit = () => AppendAsync(landed),
        });

        CompactRun run = await CompactAsync(history: history);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(["Folded 1 run into 1 stats shard."], run.Lines);
        string path = RunFileNames.Path(landed);
        Assert.Contains(path, RunFiles());
        Assert.DoesNotContain(State(_history).Folded, folded => folded.Path == path);
    }

    // ---- The fold, end to end ----

    [Fact]
    public async Task TheIdentityFixtureCompactsIntoOneBaseline()
    {
        string[] files = [.. Directory.GetFiles(RepositoryPaths.Combine("samples", "identity", "history"), "*.json").Order(StringComparer.Ordinal)];
        Assert.Equal(6, files.Length);
        List<RunFile> runs = [];
        for (int i = 0; i < files.Length; i++)
        {
            // As record does: one commit and run id per file, a day apart, one environment.
            DateTimeOffset start = Now.AddDays(i - 10);
            TestSession session = SessionDocument.Read(await File.ReadAllTextAsync(files[i], Ct)).Session with
            {
                Run = new RunContext
                {
                    Provider = CiProvider.GitHub,
                    RunId = (1000 + i).ToString(CultureInfo.InvariantCulture),
                    CommitSha = new string((char)('a' + i), 40),
                },
                Environment = new SessionEnvironment { Key = Linux, KeySource = EnvironmentKeySource.Auto },
            };
            EnvironmentRun environment = Assert.Single(RunAssembler.Assemble([new RunInput(session, null)]).Run.Environments);
            RunProjectionResult projected = RunProjection.Project(
                environment, new RunProjectionOptions { Producer = Producer, Job = new RunJob("1", start, null), RecordedAt = start });
            Assert.True(projected.Succeeded);
            runs.Add(projected.File);
        }

        await AppendAsync([.. runs]);

        CompactRun run = await CompactAsync();

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        StatsEntry fingerprinted = Assert.Single(
            Shard(_history, "fp:3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93").Entries, e => e.Key.StartsWith("fp:", StringComparison.Ordinal));
        Assert.Equal(6, fingerprinted.Runs);
        Assert.Equal(AliasStatus.Applied, Assert.Single(State(_history).Aliases).Status);
    }

    [Fact]
    public async Task RunsInsideTheSettleTimeStayPending()
    {
        RunFile settled = Run(1, Linux, Now.AddHours(-7));
        RunFile fresh = Run(2, Linux, Now.AddHours(-5));
        await AppendAsync(settled, fresh);

        CompactRun run = await CompactAsync();

        Assert.Equal(["Folded 1 run into 1 stats shard."], run.Lines);
        Assert.Equal([RunFileNames.Path(settled)], State(_history).Folded.Select(folded => folded.Path));
        Assert.Contains(RunFileNames.Path(fresh), RunFiles());
    }

    [Fact]
    public async Task RetentionDeletesOnlyFoldedRuns()
    {
        RunFile old = Run(1, Linux, Now.AddDays(-40));
        await AppendAsync(old);
        await FoldAsync(_history, Now.AddDays(-35), retainDays: 90, Ct);

        // Pending and older than retention, but after prunedBefore: folded and deleted in one go.
        RunFile pendingOld = Run(2, Linux, Now.AddDays(-39));
        await AppendAsync(pendingOld);

        CompactRun run = await CompactAsync(options: Options(retainDays: 30));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(
            ["Folded 1 run into 1 stats shard.", "Deleted 2 runs started before 2026-08-30T03:00:00Z (retainDays 30)."],
            run.Lines);
        Assert.Empty(RunFiles());
        Assert.Equal(2, Shard(_history, AddsItem).Entries.Single(e => e.Key == AddsItem).Runs);
    }

    [Fact]
    public async Task ARunAlreadyPassedByRetentionIsDropped()
    {
        await AppendAsync(Run(1, Linux, Now.AddDays(-40)));
        await FoldAsync(_history, Now.AddDays(-5), retainDays: 30, Ct);
        RunFile late = Run(2, Linux, Now.AddDays(-50));
        await AppendAsync(late);

        CompactRun run = await CompactAsync(options: Options(retainDays: 30));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(
            [$"Dropped {RunFileNames.Path(late)}: started before 2026-08-25T03:00:00Z, which retention already passed."],
            run.Lines);
        Assert.Empty(RunFiles());
    }

    // ---- §4.7: races ----

    [Fact]
    public async Task TwoCompactsRaceAndOneConflicts()
    {
        await AppendAsync(Run(1, Linux, Now.AddDays(-2)), Run(2, Windows, Now.AddDays(-2)));
        int commits = _history.Commits();

        // Both open their snapshots before either plans.
        var both = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int opened = 0;
        FakeVerifier Barrier() => new(async upTo =>
        {
            if (Interlocked.Increment(ref opened) == 2)
                both.SetResult();
            await both.Task.WaitAsync(Ct);
            return FakeVerifier.Passed(upTo.Version);
        });

        // Different clocks: two byte-identical compactions would let the store take the winner's commit for
        // its own push that may have landed (Spec 026 §6.4), and both would print the fold.
        CompactRun[] runs = await Task.WhenAll(
            CompactAsync(verifier: Barrier()), CompactAsync(verifier: Barrier(), now: Now.AddSeconds(1)));

        Assert.All(runs, run => Assert.Equal(ExitCodes.Success, run.ExitCode));
        Assert.Single(runs, run => run.Lines.SequenceEqual(["Another compaction landed first; nothing written."]));
        Assert.Single(runs, run => run.Lines.SequenceEqual(["Folded 2 runs into 1 stats shard."]));
        Assert.Equal(commits + 1, _history.Commits());
    }

    [Fact]
    public async Task ADryRunWritesNothing()
    {
        Seed(_history, ReadTree(Path.Combine(Fixture, "before")));
        string? tip = Tip(_history);

        CompactRun run = await CompactAsync(options: Options(dryRun: true));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(
            [
                "Would fold 12 runs into 3 stats shards.",
                "Would delete 12 runs started before 2026-07-01T03:00:00Z (retainDays 90).",
                $"Would drop {RunFileNames.Path(LateRun())}: started before 2026-06-11T03:00:00Z, which retention already passed.",
                "Dry run: nothing written.",
            ],
            run.Lines);
        Assert.Equal(tip, Tip(_history));
    }

    // ---- §4.4: open ----

    [Fact]
    public async Task NoRefIsNothingToCompact()
    {
        FakeVerifier verifier = new();

        CompactRun run = await CompactAsync(verifier: verifier);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(["No history on `xping-history` yet; nothing to compact."], run.Lines);
        Assert.Empty(verifier.Calls);
    }

    [Fact]
    public async Task ABranchWithoutMetaIsRefused()
    {
        _history.Seed(("runs/x.json", "{}"));
        FakeVerifier verifier = new();

        CompactRun run = await CompactAsync(verifier: verifier);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(
            "Branch `xping-history` exists and isn't Xping history (no meta.json); compact never writes into it. "
                + "If meta.json was deleted, `xping history verify` reports it and `xping history repair` restores it.",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
        Assert.Empty(verifier.Calls);
    }

    [Fact]
    public async Task ANewerHistorySaysUpgrade()
    {
        _history.Seed((HistoryPaths.Meta, """{"schemaVersion":"9.0","kind":"meta","createdAt":"2026-01-01T00:00:00.000Z","producer":{"name":"xping","version":"9.0.0"}}"""));
        FakeVerifier verifier = new();

        CompactRun run = await CompactAsync(verifier: verifier);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal([DiagnosticCodes.HistoryVersionUnsupported, DiagnosticCodes.HistoryWriteRefused], run.Codes);
        Assert.Equal(
            "History on `xping-history` was written by a newer Xping; upgrade to compact.",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
        Assert.Empty(verifier.Calls);
    }

    // ---- §4.5: verification ----

    [Fact]
    public async Task VerificationStopsAtTheSnapshot()
    {
        await AppendAsync(Run(1, Linux, Now.AddDays(-2)));
        RunFile later = Run(2, Linux, Now.AddDays(-1));

        // A run lands while verification runs: it is after the snapshot the verifier was given.
        FakeVerifier verifier = new(async upTo =>
        {
            await AppendAsync(later);
            return FakeVerifier.Passed(upTo.Version);
        });

        CompactRun run = await CompactAsync(verifier: verifier);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        IHistorySnapshot snapshot = Assert.Single(verifier.Calls);
        Assert.DoesNotContain(RunFileNames.Path(later), snapshot.List(HistoryPaths.Runs));
        Assert.Contains(RunFileNames.Path(later), RunFiles());
        Assert.DoesNotContain(State(_history).Folded, folded => folded.Path == RunFileNames.Path(later));
    }

    [Fact]
    public async Task VerificationRunsWhenThePlanIsEmpty()
    {
        await AppendAsync(Run(1, Linux, Now.AddHours(-1)));
        FakeVerifier verifier = new();

        CompactRun run = await CompactAsync(verifier: verifier);

        Assert.Equal(["Nothing to compact."], run.Lines);
        Assert.Single(verifier.Calls);
    }

    [Fact]
    public async Task AFailedVerificationIsXPD061AndExit4()
    {
        await AppendAsync(Run(1, Linux, Now.AddDays(-2)));
        string? tip = Tip(_history);
        FakeVerifier verifier = new(upTo => Task.FromResult<HistoryVerification?>(FakeVerifier.Passed(upTo.Version) with
        {
            Passed = false,
            Mismatches = [new HistoryMismatch(upTo.Version, HistoryMismatchKind.Edited, "runs/x.json", "edited runs/x.json")],
        }));

        CompactRun run = await CompactAsync(verifier: verifier);

        Assert.Equal(ExitCodes.HistoryVerificationFailed, run.ExitCode);
        Assert.Equal([DiagnosticCodes.HistoryMismatch, DiagnosticCodes.HistoryNotVerified], run.Codes);
        Assert.Equal(
            "History on `xping-history` failed verification; compact writes nothing until it is repaired "
                + "(see docs/reference/history.md#repairing-history).",
            run.Single(DiagnosticCodes.HistoryNotVerified).Message);
        Assert.Equal(tip, Tip(_history));
    }

    [Fact]
    public async Task AnUnexpectedFailureIsAnInternalError()
    {
        await AppendAsync(Run(1, Linux, Now.AddDays(-2)));
        string? tip = Tip(_history);

        CompactRun run = await CompactAsync(verifier: new FakeVerifier(_ => throw new InvalidOperationException("the verifier broke")));

        Assert.Equal(ExitCodes.InternalError, run.ExitCode);
        Assert.Equal(
            "System.InvalidOperationException: the verifier broke", run.Single(DiagnosticCodes.InternalError).Message);
        Assert.Equal(tip, Tip(_history));
    }

    [Fact]
    public async Task ARefDeletedDuringTheRunIsXPD061()
    {
        await AppendAsync(Run(1, Linux, Now.AddDays(-2)));

        CompactRun run = await CompactAsync(verifier: new FakeVerifier(_ => Task.FromResult<HistoryVerification?>(null)));

        Assert.Equal(ExitCodes.HistoryVerificationFailed, run.ExitCode);
        Assert.Equal(
            "History on `xping-history` was deleted while compact ran.", run.Single(DiagnosticCodes.HistoryNotVerified).Message);
    }

    [Fact]
    public async Task AFailedFullFetchIsXPD061AndExit2()
    {
        await AppendAsync(Run(1, Linux, Now.AddDays(-2)));
        string? tip = Tip(_history);

        CompactRun run = await CompactAsync(verifier: new FakeVerifier(
            _ => throw new HistoryStoreException(HistoryStoreFailure.Timeout, "the fetch timed out after 1800 s.")));

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(
            "History on `xping-history` couldn't be verified: the fetch timed out after 1800 s; compact writes nothing.",
            run.Single(DiagnosticCodes.HistoryNotVerified).Message);
        Assert.DoesNotContain(DiagnosticCodes.HistoryNotWritten, run.Codes);
        Assert.Equal(tip, Tip(_history));
    }

    [Fact]
    public async Task ANewerFileFoundByVerificationSaysUpgrade()
    {
        await AppendAsync(Run(1, Linux, Now.AddDays(-2)));
        Diagnostic newer = DiagnosticCodes.Create(DiagnosticCodes.HistoryVersionUnsupported, "runs/x.json is of a newer major.");
        FakeVerifier verifier = new(upTo => Task.FromResult<HistoryVerification?>(FakeVerifier.Passed(upTo.Version) with
        {
            Passed = false,
            NewerMajor = true,
            Diagnostics = [newer],
        }));

        CompactRun run = await CompactAsync(verifier: verifier);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal([DiagnosticCodes.HistoryVersionUnsupported, DiagnosticCodes.HistoryWriteRefused], run.Codes);
    }

    // ---- §4.5 with Spec 084's verifier ----

    [Fact]
    public async Task AnEditedRunFileBlocksTheCompaction()
    {
        await AppendAsync(Run(1, Linux, Now.AddDays(-3)), Run(2, Linux, Now.AddDays(-2)));
        string path = RunFiles()[0];
        RunFile edited = HistoryJson.ReadRun(Blob(_history, path)!, path).Value! with { Tests = [HistoryBranch.Pass(AddsItem, 999)] };
        string edit = _history.PushEdits((path, Encoding.UTF8.GetString(HistoryJson.Write(edited))));

        CompactRun run = await CompactAsync(verifier: RealVerifier());

        AssertBlocked(run, edit);
        Assert.Equal($"Commit {edit[..7]} changed {path}; run and change files are never edited.", run.Diagnostics[0].Message);
    }

    [Fact]
    public async Task AHandEditedShardBlocksTheCompaction()
    {
        await AppendAsync(Run(1, Linux, Now.AddDays(-3)));
        await FoldAsync(_history, Now.AddDays(-2), retainDays: 90, Ct);
        await AppendAsync(Run(2, Linux, Now.AddDays(-1)));
        string shard = _history.Paths().First(p => p.StartsWith(HistoryPaths.Stats, StringComparison.Ordinal) && p != HistoryPaths.State);

        // Still valid JSON: only the edit is wrong.
        string edit = _history.PushEdits((shard, _history.Show(shard) + "\n"));

        CompactRun run = await CompactAsync(verifier: RealVerifier());

        AssertBlocked(run, edit);
    }

    [Fact]
    public async Task AnInvalidRunFileBlocksTheCompaction()
    {
        await AppendAsync(Run(1, Linux, Now.AddDays(-2)));
        await using (GitHistoryStore store = _history.Store(writable: true))
            await store.AppendRunsAsync([KeyValuePair.Create("runs/broken.json", (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes("{"))], Ct);

        CompactRun run = await CompactAsync(verifier: RealVerifier());

        AssertBlocked(run, Tip(_history)!);
        Assert.Equal("runs/broken.json", run.Diagnostics[0].File);
    }

    [Fact]
    public async Task AnInvalidMetaFailsVerification()
    {
        RunFile file = Run(1, Linux, Now.AddDays(-2));
        _history.Seed((HistoryPaths.Meta, "{}"), (RunFileNames.Path(file), Encoding.UTF8.GetString(HistoryJson.Write(file))));

        CompactRun run = await CompactAsync(verifier: RealVerifier());

        AssertBlocked(run, Tip(_history)!);
    }

    [Fact]
    public async Task ANewerRunFileSaysUpgrade()
    {
        await AppendAsync(Run(1, Linux, Now.AddDays(-2)));
        await using (GitHistoryStore store = _history.Store(writable: true))
        {
            await store.AppendRunsAsync(
                [KeyValuePair.Create("runs/newer.json", (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes("""{"schemaVersion":"2.0","kind":"run"}"""))], Ct);
        }

        string? tip = Tip(_history);
        RecordingVerifier verifier = new(RealVerifier());

        CompactRun run = await CompactAsync(verifier: verifier);

        // The plan's guard (§4.6) refuses a newer run file with the same codes; only the verifier's
        // report shows §4.5's path ran.
        HistoryVerification report = Assert.Single(verifier.Reports)!;
        Assert.True(report.NewerMajor);
        Assert.False(report.Passed);
        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal([DiagnosticCodes.HistoryVersionUnsupported, DiagnosticCodes.HistoryWriteRefused], run.Codes);
        Assert.Equal(
            "History on `xping-history` was written by a newer Xping; upgrade to compact.",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
        Assert.Equal(tip, Tip(_history));
    }

    [Fact]
    public async Task AVerifiedHistoryCompacts()
    {
        await AppendAsync(Run(1, Linux, Now.AddDays(-3)));
        await FoldAsync(_history, Now.AddDays(-2), retainDays: 90, Ct);
        await AppendAsync(Run(2, Linux, Now.AddDays(-1)));

        CompactRun run = await CompactAsync(verifier: RealVerifier());

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Empty(run.Diagnostics);
        Assert.Equal(["Folded 1 run into 1 stats shard."], run.Lines);
    }

    private static FullFetchHistoryVerifier RealVerifier() => new(new Xping.Core.Git.GitRunner());

    // XPD073 for each mismatch, then XPD061; Spec 084's exit code; nothing written.
    private void AssertBlocked(CompactRun run, string tip)
    {
        Assert.Equal(ExitCodes.HistoryVerificationFailed, run.ExitCode);
        Assert.Equal([DiagnosticCodes.HistoryMismatch, DiagnosticCodes.HistoryNotVerified], run.Codes);
        Assert.Equal(
            "History on `xping-history` failed verification; compact writes nothing until it is repaired "
                + "(see docs/reference/history.md#repairing-history).",
            run.Single(DiagnosticCodes.HistoryNotVerified).Message);
        Assert.Contains(run.Diagnostics[0].Message, run.Error, StringComparison.Ordinal);
        Assert.Empty(run.Output);
        Assert.Equal(tip, Tip(_history));
    }

    // ---- §4.6: the plan's guards ----

    [Fact]
    public async Task ThePlanGuardsAnInvalidRunFile()
    {
        RunFile good = Run(1, Linux, Now.AddDays(-2));
        await AppendAsync(good);
        await using (GitHistoryStore store = _history.Store(writable: true))
            await store.AppendRunsAsync([KeyValuePair.Create("runs/broken.json", (ReadOnlyMemory<byte>)Encoding.UTF8.GetBytes("{"))], Ct);

        CompactRun run = await CompactAsync();

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(DiagnosticSeverity.Warning, run.Single(DiagnosticCodes.HistoryFileInvalid).Severity);
        Assert.Equal(["Folded 1 run into 1 stats shard."], run.Lines);
        Assert.Contains("runs/broken.json", RunFiles());
    }

    [Fact]
    public async Task ThePlanGuardsADamagedState()
    {
        await AppendAsync(Run(1, Linux, Now.AddDays(-2)));
        await FoldAsync(_history, Now.AddDays(-1), retainDays: 90, Ct);
        await AppendAsync(Run(2, Linux, Now.AddDays(-1)));
        SortedDictionary<string, byte[]> tree = TipTree(_history);
        tree[HistoryPaths.State] = Encoding.UTF8.GetBytes("{\"schemaVersion\":\"1.0\"}");
        Seed(_history, tree);
        string? tip = Tip(_history);

        CompactRun run = await CompactAsync();

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.StartsWith(
            "History on `xping-history` is damaged (stats/state.json is invalid)",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message,
            StringComparison.Ordinal);
        Assert.Equal(tip, Tip(_history));
    }

    [Fact]
    public async Task ThePlanGuardsShardsWithoutAState()
    {
        await AppendAsync(Run(1, Linux, Now.AddDays(-2)));
        await FoldAsync(_history, Now.AddDays(-1), retainDays: 90, Ct);
        await AppendAsync(Run(2, Linux, Now.AddDays(-1)));
        SortedDictionary<string, byte[]> tree = TipTree(_history);
        Assert.True(tree.Remove(HistoryPaths.State));
        Seed(_history, tree);
        string? tip = Tip(_history);

        CompactRun run = await CompactAsync();

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.StartsWith(
            "History on `xping-history` is damaged (shards without stats/state.json)",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message,
            StringComparison.Ordinal);
        Assert.Equal(tip, Tip(_history));
    }

    // ---- §4.3, §5: the gate and the config ----

    [Fact]
    public async Task APullRequestRefusesBeforeReadingConfig()
    {
        string head = _repo.Commit("bad config", (".xping.yml", "history: [unclosed\n"));
        TestHistoryFactory history = Factory();

        CompactRun run = await CompactAsync(
            Scheduled(head) with
            {
                Event = RunEvent.PullRequest,
                Branch = "feature",
                PullRequest = new PullRequestRef { Number = 7, BaseBranch = "main", HeadBranch = "feature", HeadSha = head, IsFork = false },
            },
            history: history);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal([DiagnosticCodes.HistoryWriteRefused], run.Codes);
        Assert.Equal(
            "History is written only from default-branch runs; this is a pullRequest run.",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
        Assert.Equal(0, history.Opens);
    }

    [Fact]
    public async Task NoWriterTokenRefuses()
    {
        CompactRun run = await CompactAsync(Scheduled(_head) with { Tokens = new TokenPresence(Api: true, HistoryWriter: false) });

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal(
            "XPING_HISTORY_TOKEN is not set. compact writes history only with the writer credential, never the job token.",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
    }

    [Fact]
    public async Task NoContextRefuses()
    {
        CompactRun run = await RunAsync(_repo.Root, null, Options(), Factory(), cancellationToken: Ct);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.Equal("compact runs only in CI: no CI provider detected.", run.Single(DiagnosticCodes.HistoryWriteRefused).Message);
    }

    [Fact]
    public async Task ConfigComesFromHead()
    {
        string head = _repo.Commit("config", (".xping.yml", "schemaVersion: \"1.0\"\nhistory:\n  ref: from-head\n"));
        _repo.Write(".xping.yml", "schemaVersion: \"1.0\"\nhistory:\n  ref: from-tree\n");

        CompactRun run = await CompactAsync(Scheduled(head));

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(["No history on `from-head` yet; nothing to compact."], run.Lines);
    }

    // ---- §6: store failures ----

    [Fact]
    public async Task ATransientPushFailureIsXPD059AndExit0()
    {
        await AppendAsync(Run(1, Linux, Now.AddDays(-2)));
        TestHistoryFactory history = new(() => new ScriptedCompactStore(_history.Store(writable: true))
        {
            CommitFailure = HistoryStoreFailure.PushRetriesExhausted,
        });

        CompactRun run = await CompactAsync(history: history);

        Assert.Equal(ExitCodes.Success, run.ExitCode);
        Assert.Equal(
            "Compaction not written: 10 pushes lost the race; the next compact retries.",
            run.Single(DiagnosticCodes.HistoryNotWritten).Message);
        Assert.Empty(run.Output);
    }

    [Fact]
    public async Task ARejectedTokenIsXPD056AndExit2()
    {
        TestHistoryFactory history = new(() => new ScriptedCompactStore(_history.Store(writable: true))
        {
            OpenFailure = HistoryStoreFailure.AuthenticationFailed,
        });

        CompactRun run = await CompactAsync(history: history);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.StartsWith(
            "The writer credential was rejected: scripted open failure",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task AProtectedRefIsXPD056AndExit2()
    {
        await AppendAsync(Run(1, Linux, Now.AddDays(-2)));
        TestHistoryFactory history = new(() => new ScriptedCompactStore(_history.Store(writable: true))
        {
            CommitFailure = HistoryStoreFailure.RefProtected,
        });

        CompactRun run = await CompactAsync(history: history);

        Assert.Equal(ExitCodes.InputError, run.ExitCode);
        Assert.StartsWith(
            "The server refused the push to `xping-history`",
            run.Single(DiagnosticCodes.HistoryWriteRefused).Message,
            StringComparison.Ordinal);
    }

    // ---- The fixture ----

    /// <summary>
    /// Writes <c>samples/compact/before/</c> and <c>after/</c> (§11.2): two environments, a run every 3
    /// days over 120 days, an earlier compaction at day 100, a late run retention already passed, and
    /// one inside the settle time. Run it after a change to the fold, and review the diff.
    /// </summary>
    [Fact(Explicit = true)]
    public async Task RegenerateCompactFixture()
    {
        // A fixed clock for the branch's first write, so meta.json's createdAt doesn't change on every regeneration.
        await _history.AppendAsync(FixtureRuns(0, 34), Ct, new FakeTimeProvider(Day0));
        await FoldAsync(_history, Day0.AddDays(100), retainDays: 90, Ct);
        await AppendAsync([.. FixtureRuns(34, 40), LateRun(), Run(501, Linux, Now.AddHours(-2), FixtureTests(501))]);
        Write(Path.Combine(Fixture, "before"), TipTree(_history));

        Assert.Equal(ExitCodes.Success, (await CompactAsync()).ExitCode);
        Write(Path.Combine(Fixture, "after"), Normalized(TipTree(_history)));
    }

    private static IEnumerable<RunFile> FixtureRuns(int from, int to)
    {
        for (int i = from; i < to; i++)
        {
            DateTimeOffset start = Day0.AddDays(3 * i);
            yield return Run((2 * i) + 1, Linux, start, FixtureTests(i));
            yield return Run((2 * i) + 2, Windows, start.AddHours(1), FixtureTests(i + 1));
        }
    }

    // A run started on day 5, recorded after the day-100 compaction pruned up to day 10.
    private static RunFile LateRun() => Run(500, Linux, Day0.AddDays(5).AddHours(2), FixtureTests(500));

    private static void Write(string folder, SortedDictionary<string, byte[]> files)
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        foreach (KeyValuePair<string, byte[]> file in files)
        {
            string path = Path.Combine(folder, file.Key);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, file.Value);
        }
    }
}
