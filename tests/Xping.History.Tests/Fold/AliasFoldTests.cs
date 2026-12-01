// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.History.Fold;
using Xping.History.Model;
using Xping.History.Projection;
using Xping.History.Reading;
using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;
using Xping.Session.Serialization;
using Xping.Testing;
using static Xping.History.Tests.Fold.TestHistory;

namespace Xping.History.Tests.Fold;

public sealed class AliasFoldTests
{
    private const string A = "fqn:Acme.Shop.Tests.CartTests.A";
    private const string B = "fqn:Acme.Shop.Tests.CartTests.B";
    private const string Fp1 = "fp:11111111-1111-1111-1111-111111111111";
    private const string Fp2 = "fp:22222222-2222-2222-2222-222222222222";
    private const string Windows = "windows-x64/test";

    [Fact]
    public async Task TheIdentityFixtureCompactsIntoOneBaseline()
    {
        string[] files = [.. Directory.GetFiles(RepositoryPaths.Combine("samples", "identity", "history"), "*.json").Order(StringComparer.Ordinal)];
        Assert.Equal(6, files.Length);

        var history = new TestHistory();
        for (int i = 0; i < files.Length; i++)
        {
            // As record does through Spec 008: one commit and run id per file, a day apart, one environment.
            TestSession session = SessionDocument.Read(await File.ReadAllTextAsync(files[i], TestContext.Current.CancellationToken)).Session with
            {
                Run = new RunContext
                {
                    Provider = CiProvider.GitHub,
                    RunId = (1000 + i).ToString(System.Globalization.CultureInfo.InvariantCulture),
                    CommitSha = new string((char)('a' + i), 40),
                },
                Environment = new SessionEnvironment { Key = Env, KeySource = EnvironmentKeySource.Auto },
            };

            RunProjectionResult result = RunProjection.Project(
                [session],
                new RunProjectionOptions { Producer = HistoryModels.Producer, Job = new RunJob("1", Day(i), null), RecordedAt = Day(i) });
            history.Add(Assert.Single(result.Files));
        }

        await history.CompactAsync(After(Day(5)));

        StatsEntry fingerprinted = Assert.Single(history.Entries, e => e.Key.StartsWith("fp:", StringComparison.Ordinal));
        Assert.Equal("fp:3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93", fingerprinted.Key);
        Assert.Equal(6, fingerprinted.Runs);
        Assert.Equal(Day(0), fingerprinted.FirstSeen);
        Assert.Null(history.Entry("fqn:Acme.Shop.Tests.CartTests.AddsItem"));
        Assert.Equal(6, history.Entry("fqn:Acme.Shop.Tests.CartTests.RemovesItem")!.Runs);
        AliasRecord alias = Assert.Single(history.State!.Aliases);
        Assert.Equal(AliasStatus.Applied, alias.Status);
        Assert.Equal(Day(5), alias.FirstSeenAt);
    }

    [Fact]
    public async Task AnAmbiguousAliasIsNotApplied()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(A));

        // Two fingerprints claim A's history in one change.
        history.Add(Day(1), Env, [Alias(A, Fp1), Alias(A, Fp2)], Pass(Fp1), Pass(Fp2));
        await history.CompactAsync(After(Day(1)));

        Assert.Equal(1, history.Entry(A)!.Runs);
        Assert.Equal(1, history.Entry(Fp1)!.Runs);
        Assert.Equal(1, history.Entry(Fp2)!.Runs);
        Assert.All(history.State!.Aliases, a => Assert.Equal(AliasStatus.Ambiguous, a.Status));
    }

    [Fact]
    public async Task ConflictingPairsFirstSeenTogetherAreAmbiguous()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(A), Pass(B));

        // A fingerprint copied in the change that adds it.
        history.Add(Day(1), Env, [Alias(A, Fp1), Alias(B, Fp1)], Pass(Fp1));
        await history.CompactAsync(After(Day(1)));

        Assert.Equal(1, history.Entry(A)!.Runs);
        Assert.Equal(1, history.Entry(B)!.Runs);
        Assert.Equal(1, history.Entry(Fp1)!.Runs);
        Assert.Equal([AliasStatus.Ambiguous, AliasStatus.Ambiguous], history.State!.Aliases.Select(a => a.Status));
    }

    [Fact]
    public async Task AnAliasCoversOnlyEarlierRuns()
    {
        var history = new TestHistory();
        history.Add(Day(0), Fail(A));
        history.Add(Day(1), Env, [Alias(A, Fp1)], Pass(Fp1));

        // A new test took the old name.
        history.Add(Day(2), Pass(A));
        await history.CompactAsync(After(Day(2)));

        StatsEntry fingerprinted = history.Entry(Fp1)!;
        Assert.Equal(2, fingerprinted.Runs);
        Assert.Equal(1, fingerprinted.FinalFailures);
        Assert.Equal(1, fingerprinted.RunsSinceLastFailure);
        Assert.Equal(Day(0), fingerprinted.FirstSeen);
        Assert.Equal(1, history.Entry(A)!.Runs);
        Assert.Equal(Day(2), history.Entry(A)!.FirstSeen);
    }

    [Fact]
    public async Task AnAppliedAliasStaysApplied()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(A));
        history.Add(Day(1), Env, [Alias(A, Fp1)], Pass(Fp1));
        await history.CompactAsync(After(Day(1)));

        // record couldn't read the history, so it lists the pair again.
        history.Add(Day(2), Env, [Alias(A, Fp1)], Pass(Fp1));
        history.Add(Day(3), Pass(A));
        await history.CompactAsync(After(Day(3)));

        AliasRecord alias = Assert.Single(history.State!.Aliases);
        Assert.Equal(AliasStatus.Applied, alias.Status);
        Assert.Equal(Day(1), alias.FirstSeenAt);
        Assert.Equal(3, history.Entry(Fp1)!.Runs);
        Assert.Equal(1, history.Entry(A)!.Runs);
    }

    [Fact]
    public async Task RenamingAFingerprintedTestSupersedesTheNewPair()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(A));
        history.Add(Day(1), Env, [Alias(A, Fp1)], Pass(Fp1));

        // Renamed from A to B: its history is already under the fingerprint; B has none.
        history.Add(Day(2), Env, [Alias(B, Fp1)], Pass(Fp1));
        await history.CompactAsync(After(Day(2)));

        Assert.Equal(3, history.Entry(Fp1)!.Runs);
        Assert.Null(history.Entry(A));
        Assert.Null(history.Entry(B));
        Assert.Equal(
            [(A, AliasStatus.Applied), (B, AliasStatus.Superseded)],
            history.State!.Aliases.Select(a => (a.From, a.Status)));
    }

    [Fact]
    public async Task ACopyAfterAdoptionIsSuperseded()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(A), Fail(B));
        history.Add(Day(1), Env, [Alias(A, Fp1)], Pass(Fp1), Pass(B));

        // B got A's fingerprint copied onto it: the copy's runs already share fp:1.
        history.Add(Day(2), Env, [Alias(A, Fp1), Alias(B, Fp1)], Pass(Fp1));
        await history.CompactAsync(After(Day(2)));

        Assert.Equal(2, history.Entry(B)!.Runs);
        Assert.Equal(1, history.Entry(B)!.FinalFailures);
        Assert.Equal(3, history.Entry(Fp1)!.Runs);
        Assert.Equal(
            [(A, AliasStatus.Applied), (B, AliasStatus.Superseded)],
            history.State!.Aliases.Select(a => (a.From, a.Status)));
    }

    [Fact]
    public async Task ASupersededPairMakesNoOtherPairAmbiguous()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(A), Pass(B));
        history.Add(Day(1), Env, [Alias(A, Fp1)], Pass(Fp1), Pass(B));
        history.Add(Day(2), Env, [Alias(A, Fp2), Alias(B, Fp2)], Pass(Fp2));
        await history.CompactAsync(After(Day(2)));

        Assert.Equal(
            [(A, Fp1, AliasStatus.Applied), (A, Fp2, AliasStatus.Superseded), (B, Fp2, AliasStatus.Applied)],
            history.State!.Aliases.Select(a => (a.From, a.To, a.Status)));
        Assert.Equal(3, history.Entry(Fp2)!.Runs);
        Assert.Null(history.Entry(B));
    }

    [Fact]
    public async Task OneLateEnvironmentMakesThePairLateEverywhere()
    {
        var history = new TestHistory();
        history.Add(Day(0), Env, [], Pass(A));
        history.Add(Day(3), Windows, [], Pass(A));
        await history.CompactAsync(After(Day(3)));

        // Lands after compaction passed it: the Windows entry already holds a later run.
        history.Add(Day(2), Env, [Alias(A, Fp1)], Pass(Fp1));
        await history.CompactAsync(After(Day(3)).AddMinutes(1));

        Assert.Equal(AliasStatus.Late, Assert.Single(history.State!.Aliases).Status);
        Assert.Equal(1, history.Entry(A, Env)!.Runs);
        Assert.Equal(1, history.Entry(A, Windows)!.Runs);
        Assert.Equal(1, history.Entry(Fp1, Env)!.Runs);
    }

    [Fact]
    public async Task ALateFqnRunBeforeAnAppliedAliasFoldsIntoTheFingerprint()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(A));
        history.Add(Day(3), Env, [Alias(A, Fp1)], Pass(Fp1));
        await history.CompactAsync(After(Day(3)));

        history.Add(Day(2), Fail(A));
        await history.CompactAsync(After(Day(3)).AddMinutes(1));

        Assert.Null(history.Entry(A));
        StatsEntry fingerprinted = history.Entry(Fp1)!;
        Assert.Equal(3, fingerprinted.Runs);
        Assert.Equal(1, fingerprinted.FinalFailures);
        Assert.Equal(Day(2), fingerprinted.LastFailure);
        Assert.Equal(1, fingerprinted.RunsSinceLastFailure);
    }

    [Fact]
    public async Task AnAliasInALateRunIsNotApplied()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(A));
        history.Add(Day(3), Pass(A));
        await history.CompactAsync(After(Day(3)));

        history.Add(Day(2), Env, [Alias(A, Fp1)], Pass(Fp1));
        await history.CompactAsync(After(Day(3)).AddMinutes(1));

        Assert.Equal(AliasStatus.Late, Assert.Single(history.State!.Aliases).Status);
        Assert.Equal(2, history.Entry(A)!.Runs);
        Assert.Equal(1, history.Entry(Fp1)!.Runs);
    }

    [Fact]
    public async Task AliasStatusDoesNotDependOnWhenCompactRuns()
    {
        var once = new TestHistory();
        var each = new TestHistory();
        (DateTimeOffset, string, RunAlias[], RunTest[])[] runs =
        [
            (Day(0), Env, [], [Pass(A), Pass(B)]),
            (Day(0.5), Windows, [], [Fail(A)]),
            (Day(1), Env, [Alias(A, Fp1)], [Pass(Fp1), Pass(B)]),
            (Day(2), Windows, [Alias(A, Fp1)], [Pass(Fp1)]),
            (Day(3), Env, [Alias(A, Fp2), Alias(B, Fp2)], [Pass(Fp2)]),
            (Day(4), Env, [Alias("fqn:N.C", "fp:x"), Alias("fqn:N.D", "fp:x")], [Pass("fp:x")]),
        ];

        foreach ((DateTimeOffset startedAt, string environment, RunAlias[] aliases, RunTest[] tests) in runs)
        {
            once.Add(startedAt, environment, aliases, tests);
            each.Add(startedAt, environment, aliases, tests);
            await each.CompactAsync(After(startedAt));
        }

        await once.CompactAsync(After(Day(4)));

        Assert.Equal(once.State!.Aliases, each.State!.Aliases);
        Assert.Equal(Texts(once.Entries), Texts(each.Entries));
    }

    [Fact]
    public async Task PendingPairsAreNotStored()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(A));
        history.Add(Day(2), Env, [Alias(A, Fp1)], Pass(Fp1));

        CompactionPlan plan = await history.CompactAsync(After(Day(0)));

        Assert.Single(plan.FoldedRuns);
        Assert.Empty(history.State!.Aliases);

        // The reader applies it already.
        HistoryView view = await history.ViewAsync();
        Assert.Null(view.Find(A, Env, null));
        Assert.Equal(2, view.Find(Fp1, Env, null)!.Runs);
    }

    [Fact]
    public async Task AStoredAliasKeepsItsOrderAfterRetention()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(A));
        string firstSeen = history.Add(Day(1), Env, [Alias(A, Fp1)], Pass(Fp1));
        history.Add(Day(40), Pass(Fp1));
        await history.CompactAsync(After(Day(40)), retainDays: 30);
        Assert.DoesNotContain(firstSeen, history.Runs);

        history.Add(Day(41), Env, [Alias(B, Fp1)], Pass(Fp1));
        await history.CompactAsync(After(Day(41)), retainDays: 30);

        AliasRecord stored = history.State!.Aliases.Single(a => a.From == A);
        Assert.Equal((firstSeen, Day(1), AliasStatus.Applied), (stored.FirstSeen, stored.FirstSeenAt, stored.Status));
        Assert.Equal(AliasStatus.Superseded, history.State.Aliases.Single(a => a.From == B).Status);
        Assert.Equal(4, history.Entry(Fp1)!.Runs);
    }

    [Fact]
    public async Task AnOlderCommitsJobInAnotherEnvironmentStartsAFreshEntry()
    {
        var history = new TestHistory();
        history.Add(Day(0), Env, [], Pass(A));
        history.Add(Day(0), Windows, [], Pass(A));
        history.Add(Day(3), Env, [Alias(A, Fp1)], Pass(Fp1));

        // Queued behind the first-seen run, an older commit's Windows job still uses the FQN key.
        history.Add(Day(4), Windows, [], Fail(A));
        await history.CompactAsync(After(Day(4)));

        Assert.Equal(1, history.Entry(Fp1, Windows)!.Runs);
        Assert.Equal(2, history.Entry(Fp1, Env)!.Runs);
        StatsEntry fresh = history.Entry(A, Windows)!;
        Assert.Equal(1, fresh.Runs);
        Assert.Equal(Day(4), fresh.FirstSeen);
        Assert.Null(history.Entry(A, Env));
    }

    [Fact]
    public async Task OneCompactionMatchesCollect()
    {
        string[][] runs =
        [
            ["Shop.T.A", "Shop.T.B", "Shop.T.C"],
            ["Shop.T.A@1", "Shop.T.B", "Shop.T.C"],
            ["Shop.T.A@1", "Shop.T.B@2", "Shop.T.B@5", "Shop.T.C"],
            ["Shop.T.D@1", "Shop.T.B@2", "Shop.T.C"],
            ["Shop.T.A@3", "Shop.T.E@6", "Shop.T.E@7"],
        ];

        var history = new TestHistory();
        var sessions = new List<IReadOnlyList<TestSession>>();
        for (int i = 0; i < runs.Length; i++)
        {
            TestSession session = new()
            {
                Producer = SessionProducer.ThisLibrary,
                SessionId = Guid.NewGuid(),
                State = TestSessionState.Complete,
                Run = new RunContext { Provider = CiProvider.GitHub, RunId = $"{i}", CommitSha = HistoryModels.Sha },
                Environment = new SessionEnvironment { Key = Env, KeySource = EnvironmentKeySource.Auto },
                Executions = [.. runs[i].Select(Execution)],
            };
            sessions.Add([session]);
            RunProjectionResult result = RunProjection.Project(
                [session],
                new RunProjectionOptions { Producer = HistoryModels.Producer, Job = new RunJob("1", Day(i), null), RecordedAt = Day(i) });
            history.Add(Assert.Single(result.Files));
        }

        await history.CompactAsync(After(Day(runs.Length)));

        IReadOnlyList<IdentityAlias> collected = IdentityAliases.Collect(sessions);
        Assert.Equal(
            collected.Select(a => (a.From, a.To)).Order(),
            history.State!.Aliases.Where(a => a.Status == AliasStatus.Applied).Select(a => (a.From, a.To)).Order());
        Assert.NotEmpty(collected);
        Assert.Contains(history.State.Aliases, a => a.Status == AliasStatus.Superseded);
        Assert.Contains(history.State.Aliases, a => a.Status == AliasStatus.Ambiguous);
    }

    [Fact]
    public async Task APairInsideTheSettleTimeIsSupersededByAnEligiblePair()
    {
        var history = new TestHistory();
        history.Add(Day(0), Pass(A));
        history.Add(Day(1), Env, [Alias(A, Fp1)], Pass(Fp1));
        history.Add(Day(3), Env, [Alias(A, Fp2)], Pass(Fp2));
        DateTimeOffset now = Day(3).AddHours(1);

        HistoryView before = await history.ViewAsync();
        await history.CompactAsync(now);
        HistoryView after = await history.ViewAsync();

        Assert.Equal(AliasStatus.Applied, Assert.Single(history.State!.Aliases).Status);
        Assert.Equal(2, before.Find(Fp1, Env, null)!.Runs);
        Assert.Equal(1, before.Find(Fp2, Env, null)!.Runs);
        Assert.Equal(Texts(before.Entries), Texts(after.Entries));
    }

    private static TestExecution Execution(string spec)
    {
        // "Namespace.Class.Method@fingerprint": fingerprinted when it has one.
        string[] parts = spec.Split('@');
        string fqn = parts[0];
        TestIdentity identity = parts.Length == 1
            ? new TestIdentity { Key = "fqn:" + fqn, KeyKind = IdentityKeyKind.Fqn, FullyQualifiedName = fqn }
            : new TestIdentity { Key = "fp:" + parts[1], KeyKind = IdentityKeyKind.Fingerprint, Fingerprint = parts[1], FullyQualifiedName = fqn };
        return new TestExecution
        {
            Identity = identity,
            Attempt = new Attempt { Number = 1, Origin = AttemptOrigin.Initial },
            Outcome = TestOutcome.Passed,
            Duration = TimeSpan.FromMilliseconds(5),
        };
    }
}
