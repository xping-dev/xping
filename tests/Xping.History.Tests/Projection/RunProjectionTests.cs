// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Config;
using Xping.Core.Rules.Inputs;
using Xping.History.Model;
using Xping.History.Projection;
using Xping.History.Serialization;
using Xping.Session.Models;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;

namespace Xping.History.Tests.Projection;

public sealed class RunProjectionTests
{
    [Fact]
    public void PlantedSecretsPathsAndMachineNamesNeverReachTheRunFile()
    {
        var identity = new TestIdentity
        {
            Key = "fqn:" + Jobs.Fqn,
            KeyKind = IdentityKeyKind.Fqn,
            FullyQualifiedName = Jobs.Fqn,
            DisplayName = "PlantedDisplayName",
            Assembly = "Planted.Assembly",
            Source = new SourceLocation { File = "/Users/planted-user/src/CartTests.cs", Line = 4242 },
        };
        TestExecution failed = Jobs.Execution(TestOutcome.Failed, identity: identity) with
        {
            Failure = new Failure
            {
                ExceptionType = "System.Exception",
                Message = "password=PlantedSecret at /home/planted-host/work",
                StackTrace = "   at Acme.Shop.PlantedFrame() in /home/planted-host/src/Cart.cs:line 12",
                Signature = HistoryModels.Signature,
            },
        };
        TestExecution passed = Jobs.Execution(TestOutcome.Passed, 2, AttemptOrigin.FrameworkRetry, identity: identity);
        TestSession session = Jobs.Session(failed, passed) with
        {
            Environment = Jobs.Environment() with { Runner = new RunnerInfo { Name = "planted-runner-07", Type = RunnerType.SelfHosted } },
        };

        RunFile run = Jobs.ProjectOne([session]);
        string text = Encoding.UTF8.GetString(HistoryJson.Write(run));

        Assert.Null(run.Environment.Runner!.Name);
        string[] planted =
        [
            "PlantedSecret", "planted-host", "PlantedFrame", "planted-runner-07", "PlantedDisplayName",
            "Planted.Assembly", "planted-user", "4242", session.SessionId.ToString(), "boom",
        ];
        foreach (string value in planted)
            Assert.DoesNotContain(value, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WithExcerptOnlyTheRedactedCutMessageAppears()
    {
        string message = "Expected 5 but was 7. password=hunter2 " + string.Concat(Enumerable.Repeat("more detail ", 40));
        TestExecution failed = Jobs.Execution(TestOutcome.Failed, message: message) with
        {
            Failure = new Failure { Message = message, StackTrace = "   at Acme.Frame() in /src/a/b.cs:line 3" },
        };

        RunFile run = Jobs.ProjectOne([Jobs.Session(failed, Jobs.Execution(TestOutcome.Passed, 2, AttemptOrigin.FrameworkRetry))], Jobs.Options(failureMessages: FailureMessages.Excerpt));
        RunAttempt[] attempts = [.. run.Tests.Single().Attempts];

        string excerpt = attempts[0].Excerpt!;
        Assert.StartsWith("expected <num> but was <num>. password=<secret> more detail", excerpt, StringComparison.Ordinal);
        Assert.Equal(FailureExcerpt.MaxLength, excerpt.Length);
        Assert.EndsWith("…", excerpt, StringComparison.Ordinal);
        Assert.Null(attempts[1].Excerpt);

        string text = Encoding.UTF8.GetString(HistoryJson.Write(run));
        Assert.DoesNotContain("hunter2", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Acme.Frame", text, StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutExcerptNoMessageIsWritten()
    {
        RunFile run = Jobs.ProjectOne(Jobs.Execution(TestOutcome.Failed, message: "expected five"));

        Assert.Null(Assert.Single(run.Tests.Single().Attempts).Excerpt);
    }

    [Fact]
    public void RetriesBecomeOneFlakyTest()
    {
        RunTest test = Jobs.ProjectOne(
            Jobs.Execution(TestOutcome.Failed, 1, ms: 5001),
            Jobs.Execution(TestOutcome.Failed, 2, AttemptOrigin.FrameworkRetry, ms: 30),
            Jobs.Execution(TestOutcome.Passed, 3, AttemptOrigin.FrameworkRetry, ms: 40.1)).Tests.Single();

        Assert.Equal(RunOutcome.Flaky, test.Outcome);
        Assert.Equal(40, test.DurationMs);
        Assert.Equal([AttemptOutcome.Fail, AttemptOutcome.Fail, AttemptOutcome.Pass], test.Attempts.Select(a => a.Outcome));
        Assert.Equal(HistoryModels.Signature, test.Attempts[0].Signature);
        Assert.Null(test.Attempts[2].Signature);
    }

    [Fact]
    public void AFinalFailureIsFail()
    {
        RunTest test = Jobs.ProjectOne(
            Jobs.Execution(TestOutcome.Passed, 1),
            Jobs.Execution(TestOutcome.Failed, 1, AttemptOrigin.XpingRerun)).Tests.Single();

        Assert.Equal(RunOutcome.Fail, test.Outcome);
        Assert.Equal(2, test.Attempts.Count);
    }

    [Fact]
    public void TimeoutCountsAsFailure()
    {
        RunTest failed = Jobs.ProjectOne(Jobs.Execution(TestOutcome.Timeout)).Tests.Single();
        RunTest flaky = Jobs.ProjectOne(
            Jobs.Execution(TestOutcome.Timeout),
            Jobs.Execution(TestOutcome.Passed, 2, AttemptOrigin.FrameworkRetry)).Tests.Single();

        Assert.Equal(RunOutcome.Fail, failed.Outcome);
        Assert.Equal(AttemptOutcome.Timeout, Assert.Single(failed.Attempts).Outcome);
        Assert.Equal(RunOutcome.Flaky, flaky.Outcome);
    }

    [Fact]
    public void RepeatedPassesArePass()
    {
        RunTest test = Jobs.ProjectOne(
            Jobs.Execution(TestOutcome.Passed, 1),
            Jobs.Execution(TestOutcome.Passed, 1, AttemptOrigin.XpingRerun, ms: 12)).Tests.Single();

        Assert.Equal(RunOutcome.Pass, test.Outcome);
        Assert.Equal(12, test.DurationMs);
        Assert.Equal(2, test.Attempts.Count);
    }

    [Fact]
    public void SkippedAndNotExecutedAreNotRecorded()
    {
        RunFile run = Jobs.ProjectOne(
            Jobs.Execution(TestOutcome.Skipped, identity: Jobs.Identity("A.B.Skipped")),
            Jobs.Execution(TestOutcome.NotExecuted, identity: Jobs.Identity("A.B.NotExecuted")),
            Jobs.Execution(TestOutcome.Inconclusive, identity: Jobs.Identity("A.B.Inconclusive")),
            Jobs.Execution(TestOutcome.Skipped, identity: Jobs.Identity("A.B.Ran")),
            Jobs.Execution(TestOutcome.Passed, 1, AttemptOrigin.XpingRerun, identity: Jobs.Identity("A.B.Ran")));

        RunTest test = Assert.Single(run.Tests);
        Assert.Equal("fqn:A.B.Ran", test.Key);
        Assert.Equal(AttemptOrigin.XpingRerun, Assert.Single(test.Attempts).Origin);
    }

    [Fact]
    public void IndistinctExecutionsAreNotRecorded()
    {
        TestIdentity indistinct = Jobs.Fingerprinted() with { Indistinct = true };

        RunFile run = Jobs.ProjectOne(
            Jobs.Execution(TestOutcome.Passed, identity: indistinct),
            Jobs.Execution(TestOutcome.Failed, identity: indistinct));

        Assert.Empty(run.Tests);
        Assert.Empty(run.Aliases);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DemotedCasesAreOneMethodLevelRun(bool failingFirst)
    {
        // One session, one slot, one key: a theory's cases Spec 002 §7 demoted to the method.
        TestExecution failing = Jobs.Execution(TestOutcome.Failed, ms: 30);
        TestExecution[] passing = [Jobs.Execution(TestOutcome.Passed, ms: 10), Jobs.Execution(TestOutcome.Passed, ms: 20)];

        RunTest test = Assert.Single(Jobs.ProjectOne(failingFirst ? [failing, .. passing] : [.. passing, failing]).Tests);

        Assert.Equal(RunOutcome.Fail, test.Outcome);
        Assert.Null(test.DurationMs);
        RunAttempt attempt = Assert.Single(test.Attempts);
        Assert.Equal((1, AttemptOrigin.Initial, AttemptOutcome.Fail, (double?)null), (attempt.Number, attempt.Origin, attempt.Outcome, attempt.DurationMs));
    }

    [Fact]
    public void PassingDemotedCasesAreOnePassWithoutADuration()
    {
        RunTest test = Assert.Single(Jobs.ProjectOne(Jobs.Execution(TestOutcome.Passed, ms: 10), Jobs.Execution(TestOutcome.Passed, ms: 20)).Tests);

        Assert.Equal(RunOutcome.Pass, test.Outcome);
        Assert.Null(test.DurationMs);
        Assert.Empty(test.Attempts);
    }

    [Fact]
    public void TargetsAreSeparateTests()
    {
        RunFile run = Jobs.ProjectOne(
            Jobs.Execution(TestOutcome.Failed, target: "net8.0"),
            Jobs.Execution(TestOutcome.Passed, target: null),
            Jobs.Execution(TestOutcome.Passed, target: "net10.0"));

        Assert.Equal([null, "net10.0", "net8.0"], run.Tests.Select(t => t.Target));
        Assert.Equal([RunOutcome.Pass, RunOutcome.Pass, RunOutcome.Fail], run.Tests.Select(t => t.Outcome));
    }

    [Fact]
    public void ASinglePassingAttemptHasNoAttemptsList()
    {
        TestExecution once = Jobs.Execution(TestOutcome.Passed, ms: 12.345) with { TimeoutBudget = TimeoutBudget.Declared(TimeSpan.FromSeconds(5)) };

        RunTest test = Jobs.ProjectOne(once).Tests.Single();
        RunTest rerun = Jobs.ProjectOne(Jobs.Execution(TestOutcome.Passed, 1, AttemptOrigin.XpingRerun)).Tests.Single();

        Assert.Empty(test.Attempts);
        Assert.Equal(12, test.DurationMs);
        Assert.Equal(TimeoutBudget.Declared(TimeSpan.FromSeconds(5)), test.TimeoutBudget);
        Assert.Single(rerun.Attempts);
    }

    [Fact]
    public void AFailedTestHasNoDuration()
    {
        RunTest test = Jobs.ProjectOne(Jobs.Execution(TestOutcome.Failed, ms: 50)).Tests.Single();

        Assert.Null(test.DurationMs);
        Assert.Equal(50, Assert.Single(test.Attempts).DurationMs);
    }

    [Fact]
    public void StartedAtIsTheJobStartThenRunStartThenSessionsNeverTheClock()
    {
        DateTimeOffset runStart = Jobs.JobStart.AddMinutes(-5);
        TestSession early = Jobs.Session(Jobs.Execution(TestOutcome.Passed)) with { StartedAt = Jobs.SessionStart.AddMinutes(-1) };
        TestSession late = Jobs.Session(Jobs.Execution(TestOutcome.Passed)) with { StartedAt = Jobs.SessionStart };
        TestSession[] sessions = [late, early];

        RunProjectionOptions options = Jobs.Options(runStartedAt: runStart);
        RunFile byJob = Jobs.ProjectOne(sessions, options);
        RunFile byRun = Jobs.ProjectOne(sessions, options with { Job = options.Job with { JobStartedAt = null } });
        RunFile bySessions = Jobs.ProjectOne(sessions, options with { Job = options.Job with { JobStartedAt = null, RunStartedAt = null } });

        Assert.Equal(Jobs.JobStart, byJob.Run.StartedAt);
        Assert.Equal(runStart, byRun.Run.StartedAt);
        Assert.Equal(new DateTimeOffset(Jobs.SessionStart.AddMinutes(-1)), bySessions.Run.StartedAt);
        Assert.Equal(options.RecordedAt, bySessions.Run.RecordedAt);
    }

    [Fact]
    public void ARetryThatPassesIsInOrderAfterTheFailedAttempt()
    {
        RunTest test = Jobs.ProjectOne(
            Jobs.Execution(TestOutcome.Passed, 1, AttemptOrigin.XpingRerun),
            Jobs.Execution(TestOutcome.Passed, 2, AttemptOrigin.FrameworkRetry),
            Jobs.Execution(TestOutcome.Failed, 1)).Tests.Single();

        Assert.Equal(RunOutcome.Flaky, test.Outcome);
        Assert.Equal(
            [(AttemptOrigin.Initial, 1), (AttemptOrigin.FrameworkRetry, 2), (AttemptOrigin.XpingRerun, 3)],
            test.Attempts.Select(a => (a.Origin, a.Number)));
    }

    [Fact]
    public void EachEnvironmentOfTheRunGetsItsOwnFile()
    {
        TestSession windows = Jobs.Session(Jobs.Execution(TestOutcome.Failed)) with { Environment = Jobs.Environment("windows-x64/test") };
        TestSession linux = Jobs.Session(Jobs.Execution(TestOutcome.Passed));

        RunFile[] files = [.. Jobs.Assemble([windows, linux]).Environments.Select(e => RunProjection.Project(e, Jobs.Options()).File!)];

        Assert.Equal(["linux-x64/test", "windows-x64/test"], files.Select(f => f.Environment.Key));
        Assert.Equal([RunOutcome.Pass, RunOutcome.Fail], files.Select(f => f.Tests.Single().Outcome));
    }

    [Fact]
    public void OnlyTheJobsRunAttemptIsProjected()
    {
        TestSession first = Jobs.Session(Jobs.Execution(TestOutcome.Failed));
        TestSession second = Jobs.Session(Jobs.Execution(TestOutcome.Passed)) with { Run = Jobs.Run() with { RunAttempt = 2 }, StartedAt = Jobs.SessionStart.AddHours(1) };

        RunFile run = Jobs.ProjectOne([first, second], Jobs.Options(runAttempt: 2) with { Job = new RunJob("2", null, null) });

        Assert.Equal(2, run.Run.RunAttempt);
        Assert.Equal(new DateTimeOffset(Jobs.SessionStart.AddHours(1)), run.Run.StartedAt);
        RunTest test = Assert.Single(run.Tests);
        Assert.Equal(RunOutcome.Pass, test.Outcome);
        Assert.Empty(test.Attempts);
    }

    [Fact]
    public void ATestTwoSessionsCannotTellApartIsNotRecorded()
    {
        // No end times: the two sessions can't be proven one after the other (Spec 023 §5.5).
        TestSession a = Jobs.Session(Jobs.Execution(TestOutcome.Failed, identity: Jobs.Fingerprinted()));
        TestSession b = Jobs.Session(Jobs.Execution(TestOutcome.Passed, identity: Jobs.Fingerprinted()));

        RunFile run = Jobs.ProjectOne([a, b]);

        Assert.Empty(run.Tests);
        Assert.Empty(run.Aliases);
    }

    [Fact]
    public void TwoFilesRunsOfOneTestAreNumberedInOrder()
    {
        TestIdentity identity = Jobs.Identity() with { Assembly = "Acme.Shop.Tests" };
        TestSession first = Jobs.Session(Jobs.Execution(TestOutcome.Failed, identity: identity, target: "net8.0")) with { EndedAt = Jobs.SessionStart.AddMinutes(1) };
        TestSession second = Jobs.Session(Jobs.Execution(TestOutcome.Passed, identity: identity, target: "net8.0")) with
        {
            StartedAt = Jobs.SessionStart.AddMinutes(2),
            EndedAt = Jobs.SessionStart.AddMinutes(3),
        };

        RunTest test = Jobs.ProjectOne([second, first]).Tests.Single();

        Assert.Equal(RunOutcome.Flaky, test.Outcome);
        Assert.Equal([(AttemptOrigin.Initial, 1, AttemptOutcome.Fail), (AttemptOrigin.Initial, 2, AttemptOutcome.Pass)], test.Attempts.Select(a => (a.Origin, a.Number, a.Outcome)));
    }

    [Fact]
    public void TwoAssembliesWithOneKeyWriteTheFirst()
    {
        TestExecution a = Jobs.Execution(TestOutcome.Failed, identity: Jobs.Identity() with { Assembly = "A.Tests" });
        TestExecution b = Jobs.Execution(TestOutcome.Passed, identity: Jobs.Identity() with { Assembly = "B.Tests" });

        RunTest test = Assert.Single(Jobs.ProjectOne(b, a).Tests);

        Assert.Equal(RunOutcome.Fail, test.Outcome);
    }

    [Fact]
    public void AnEnvironmentWithoutAnEnvironmentBlockKeysAsDefault()
    {
        TestSession session = Jobs.Session(Jobs.Execution(TestOutcome.Passed)) with { Environment = null };

        Assert.Equal(SessionEnvironment.DefaultKey, Jobs.ProjectOne([session]).Environment.Key);
    }

    [Fact]
    public void AliasesListFingerprintedTestsExceptStoredOnes()
    {
        TestIdentity other = Jobs.Fingerprinted("Acme.Shop.Tests.CartTests.RemovesItem", "other");
        RunFile all = Jobs.ProjectOne(
            Jobs.Execution(TestOutcome.Passed, identity: Jobs.Fingerprinted()),
            Jobs.Execution(TestOutcome.Failed, identity: other),
            Jobs.Execution(TestOutcome.Skipped, identity: Jobs.Fingerprinted("A.B.Skipped", "skipped")));

        RunProjectionOptions options = Jobs.Options() with { StoredAliases = [new RunAlias("fqn:" + Jobs.Fqn, "fp:" + Jobs.Fingerprint)] };
        RunFile unstored = Jobs.ProjectOne([Jobs.Session(Jobs.Execution(TestOutcome.Passed, identity: Jobs.Fingerprinted()), Jobs.Execution(TestOutcome.Failed, identity: other))], options);

        Assert.Equal(
            [new RunAlias("fqn:" + Jobs.Fqn, "fp:" + Jobs.Fingerprint), new RunAlias("fqn:Acme.Shop.Tests.CartTests.RemovesItem", "fp:other")],
            all.Aliases);
        Assert.Equal([new RunAlias("fqn:Acme.Shop.Tests.CartTests.RemovesItem", "fp:other")], unstored.Aliases);
    }

    [Fact]
    public void AProjectedRunFileReadsBackEqual()
    {
        RunFile run = Jobs.ProjectOne(
            [Jobs.Session(
                Jobs.Execution(TestOutcome.Timeout, ms: 5001, identity: Jobs.Fingerprinted()),
                Jobs.Execution(TestOutcome.Passed, 2, AttemptOrigin.FrameworkRetry, ms: 40.1, identity: Jobs.Fingerprinted()),
                Jobs.Execution(TestOutcome.Failed, identity: Jobs.Identity("A.B.C"), target: "net8.0", message: "token=abc expected 1"))],
            Jobs.Options(failureMessages: FailureMessages.Excerpt));

        byte[] written = HistoryJson.Write(run);
        RunFile read = HistorySchemaTests.Valid(HistoryJson.ReadRun(written, RunFileNames.Path(run)));

        Assert.Equal(written, HistoryJson.Write(read));
    }

    [Fact]
    public void RecordAndBackfillOfOneJobGetOneName()
    {
        TestSession recorded = Jobs.Session(Jobs.Execution(TestOutcome.Passed));
        TestSession backfilled = Jobs.Session(Jobs.Execution(TestOutcome.Failed)) with { StartedAt = Jobs.SessionStart.AddHours(1) };
        RunProjectionOptions backfill = Jobs.Options(jobStartedAt: Jobs.JobStart.AddSeconds(1)) with { Backfilled = true, RecordedAt = Jobs.JobStart.AddDays(30) };

        string first = RunFileNames.Path(Jobs.ProjectOne([recorded]));
        string second = RunFileNames.Path(Jobs.ProjectOne([backfilled], backfill));

        Assert.Equal(first, second);
        Assert.Matches(@"^runs/" + Jobs.Sha + @"-12345-1-[0-9a-f]{8}\.json$", first);
    }

    [Fact]
    public void TwoLegsWithoutLegIdentityCollide()
    {
        TestSession leg1 = Jobs.Session(Jobs.Execution(TestOutcome.Passed)) with { Environment = Jobs.Environment() with { RunnerClass = null } };
        TestSession leg2 = Jobs.Session(Jobs.Execution(TestOutcome.Passed));

        Assert.Equal(RunFileNames.Path(Jobs.ProjectOne([leg1])), RunFileNames.Path(Jobs.ProjectOne([leg2])));
    }

    [Fact]
    public void MatrixLegsWithLegIdentityGetTwoNames()
    {
        TestSession leg1 = Jobs.Session(Jobs.Execution(TestOutcome.Passed)) with { Environment = Jobs.Environment(leg: "net8") };
        TestSession leg2 = Jobs.Session(Jobs.Execution(TestOutcome.Passed)) with { Environment = Jobs.Environment(leg: "net10") };
        TestSession otherKey = Jobs.Session(Jobs.Execution(TestOutcome.Passed)) with { Environment = Jobs.Environment("linux-x64/test[net8]") };

        string[] paths = [.. new[] { leg1, leg2, otherKey }.Select(s => RunFileNames.Path(Jobs.ProjectOne([s])))];

        Assert.Equal(3, paths.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void ACiReRunGetsANewName()
    {
        TestSession session = Jobs.Session(Jobs.Execution(TestOutcome.Passed));

        string first = RunFileNames.Path(Jobs.ProjectOne([session], Jobs.Options(jobAttempt: "1")));
        string rerun = RunFileNames.Path(Jobs.ProjectOne([session with { Run = Jobs.Run() with { RunAttempt = 2 } }], Jobs.Options(jobAttempt: "2", runAttempt: 2)));

        Assert.NotEqual(first, rerun);
    }

    [Fact]
    public void AJobRetriedInsideOneRunGetsANewName()
    {
        // GitLab: a retried job gets a new CI_JOB_ID inside the same pipeline.
        TestSession session = Jobs.Session(Jobs.Execution(TestOutcome.Passed));

        string first = RunFileNames.Path(Jobs.ProjectOne([session], Jobs.Options(jobAttempt: "7001")));
        string retry = RunFileNames.Path(Jobs.ProjectOne([session], Jobs.Options(jobAttempt: "7002")));

        Assert.NotEqual(first, retry);
        Assert.Contains("-7002-", retry, StringComparison.Ordinal);
    }

    [Fact]
    public void UnsafeRunIdCharactersAreReplaced()
    {
        TestSession session = Jobs.Session(Jobs.Execution(TestOutcome.Passed)) with { Run = Jobs.Run("../a b/c:d" + new string('x', 80)) };

        string path = RunFileNames.Path(Jobs.ProjectOne([session], Jobs.Options(jobAttempt: "1/2")));

        string name = path[HistoryPaths.Runs.Length..];
        Assert.DoesNotContain("/", name, StringComparison.Ordinal);
        Assert.StartsWith(Jobs.Sha + "-.._a_b_c_d" + new string('x', 54) + "-1_2-", name, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1A2B3C4D5E6F708192A3B4C5D6E7F8091A2B3C4D")]
    [InlineData("1a2b3c4d")]
    [InlineData("../../../../../../../../../../../etc/pwd")]
    [InlineData("1a2b3c4d5e6f708192a3b4c5d6e7f8091a2b3c4g")]
    public void ACommitShaThatIsNotHexIsRefused(string? sha)
    {
        TestSession session = Jobs.Session(Jobs.Execution(TestOutcome.Passed)) with { Run = Jobs.Run(sha: sha) };

        RunProjectionResult result = Jobs.Project([session], Jobs.Options());

        Assert.Equal(RunProjectionRefusal.InvalidCommitSha, result.Refusal);
        Assert.Null(result.File);
    }

    [Fact]
    public void ASha256CommitIsAccepted()
    {
        TestSession session = Jobs.Session(Jobs.Execution(TestOutcome.Passed)) with { Run = Jobs.Run(sha: new string('a', 64)) };

        Assert.True(Jobs.Project([session], Jobs.Options()).Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void AnEmptyJobAttemptIsRefused(string jobAttempt)
    {
        RunProjectionResult result = Jobs.Project([Jobs.Session(Jobs.Execution(TestOutcome.Passed))], Jobs.Options(jobAttempt: jobAttempt));

        Assert.Equal(RunProjectionRefusal.InvalidJobAttempt, result.Refusal);
    }

    [Fact]
    public void NoStartTimeIsRefused()
    {
        TestSession session = Jobs.Session(Jobs.Execution(TestOutcome.Passed)) with { StartedAt = null };
        RunProjectionOptions options = Jobs.Options() with { Job = new RunJob("1", null, null) };

        RunProjectionResult result = Jobs.Project([session], options);

        Assert.Equal(RunProjectionRefusal.NoStartTime, result.Refusal);
    }

    [Fact]
    public void NoRunIdIsRefused()
    {
        TestSession noRun = Jobs.Session(Jobs.Execution(TestOutcome.Passed)) with { Run = null };
        TestSession noRunId = noRun with { Run = Jobs.Run(" ") };

        Assert.Equal(RunProjectionRefusal.NoRunId, Jobs.Project([noRun], Jobs.Options()).Refusal);
        Assert.Equal(RunProjectionRefusal.NoRunId, Jobs.Project([noRunId], Jobs.Options()).Refusal);
    }

    [Fact]
    public void TheRunBlockIsTheFirstWithARunId()
    {
        TestSession noRunId = Jobs.Session(Jobs.Execution(TestOutcome.Passed)) with { Run = Jobs.Run(" ", sha: null) };
        TestSession withRunId = Jobs.Session(Jobs.Execution(TestOutcome.Passed)) with { Run = Jobs.Run("67890") };

        RunFile run = Jobs.ProjectOne([noRunId, withRunId]);

        Assert.Equal("67890", run.Run.RunId);
        Assert.Equal(Jobs.Sha, run.Run.CommitSha);
    }
}
