// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Rules.Inputs;
using Xping.Core.Runs;
using Xping.Core.Tests.Rules;
using Xping.Session.Models;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;
using Xping.Session.Serialization;

namespace Xping.Core.Tests.Runs;

public sealed class RunAssemblerTests
{
    private const string Key = "fqn:Shop.Tests.CartTests.Adds";
    private const string Other = "fqn:Shop.Tests.CartTests.Clears";
    private const string Fingerprint = "fp:cart-adds";
    private const string Net8 = "net8.0";
    private const string Shop = "Shop.Tests";
    private const string Env = "linux-x64/test";

    private static readonly DateTime T0 = new(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc);

    public static TheoryData<string> Cases() => [.. RunCases.Names()];

    [Theory]
    [MemberData(nameof(Cases))]
    public void EveryRunCaseAssemblesAsExpected(string name)
    {
        RunAssembly assembly = RunAssembler.Assemble(RunCases.Inputs(name));

        Assert.Equal(RunCases.Text(RunCases.Expected(name)), RunCases.Text(RunCases.Compact(assembly)));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void TheSameSessionsInAnyOrderAssembleTheSame(string name)
    {
        IReadOnlyList<RunInput> inputs = RunCases.Inputs(name);
        RunAssembly expected = RunAssembler.Assemble(inputs);

        foreach (ulong seed in new ulong[] { 1, 2, 3 })
        {
            RunAssembly shuffled = RunAssembler.Assemble(new SplitMix64(seed).Shuffle(inputs));

            Assert.Equal(RunCases.Text(RunCases.Compact(expected)), RunCases.Text(RunCases.Compact(shuffled)));
            Assert.Equal(expected.Diagnostics, shuffled.Diagnostics);
        }
    }

    [Fact]
    public void ASessionGivenTwiceIsReadOnce()
    {
        TestSession session = Session(1, SessionProducer.SdkDotnet, Execution(TestOutcome.Passed));

        RunAssembly assembly = RunAssembler.Assemble([new RunInput(session, "b.json"), new RunInput(session, "a.json")]);

        Assert.Single(assembly.Run.Sessions);
        Assert.Single(Single(assembly).Attempts);
        Assert.Empty(assembly.Diagnostics);
    }

    [Fact]
    public void ARepeatedSessionIdKeepsTheSmallestPath()
    {
        TestSession original = Session(1, SessionProducer.SdkDotnet, Execution(TestOutcome.Passed));
        TestSession edited = original with { Executions = [Execution(TestOutcome.Failed)] };

        foreach (RunInput[] inputs in new[]
        {
            new[] { new RunInput(edited, "results/b.json"), new RunInput(original, "results/a.json") },
            [new RunInput(original, "results/a.json"), new RunInput(edited, "results/b.json")],
            [new RunInput(edited, null), new RunInput(original, "results/a.json")],
        })
        {
            RunAssembly assembly = RunAssembler.Assemble(inputs);

            Assert.Same(original, Assert.Single(assembly.Run.Sessions));
        }
    }

    [Fact]
    public void ASessionIdOnTwoRunnersIsKeptTwice()
    {
        TestSession leg = Session(1, SessionProducer.ImportJunit, Execution(TestOutcome.Passed));

        RunAssembly assembly = RunAssembler.Assemble(
        [
            new RunInput(OnRunner(leg, "runner-1"), "a.xml"),
            new RunInput(OnRunner(leg, "runner-2"), "b.xml"),
        ]);

        Assert.Equal(2, assembly.Run.Sessions.Count);
        Assert.All(Single(assembly).Attempts, a => Assert.True(a.Indistinct));
        Assert.Equal([DiagnosticCodes.ResultsIndistinct], assembly.Diagnostics.Select(d => d.Code));
    }

    [Fact]
    public void ATrxAndAJUnitReportOfOneRunAreOneAttempt()
    {
        RunAssembly assembly = Assemble(
            Session(1, SessionProducer.ImportTrx, Execution(TestOutcome.Failed)),
            Session(2, SessionProducer.ImportJunit, Execution(TestOutcome.Failed)));

        AssembledAttempt attempt = Assert.Single(Single(assembly).Attempts);
        Assert.Equal(SessionProducer.ImportTrx, attempt.Session.Producer.Name);
        Diagnostic diagnostic = Assert.Single(assembly.Diagnostics);
        Assert.Equal(DiagnosticCodes.ResultsReportedTwice, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Info, diagnostic.Severity);
        Assert.Equal(
            "1 execution reported by more than one file was read once in environment linux-x64/test: 1.json, 2.json. Passing one format per run is enough.",
            diagnostic.Message);
    }

    [Theory]
    [InlineData(SessionProducer.ImportJunit, SessionProducer.ImportTrx, SessionProducer.ImportTrx)]
    [InlineData(SessionProducer.ImportTrx, SessionProducer.SdkDotnet, SessionProducer.SdkDotnet)]
    [InlineData(SessionProducer.ImportJunit, "xping-capture", "xping-capture")]
    public void TheMoreSpecificProducerIsKept(string first, string second, string kept)
    {
        RunAssembly assembly = Assemble(
            Session(1, first, Execution(TestOutcome.Passed)),
            Session(2, second, Execution(TestOutcome.Passed)));

        Assert.Equal(kept, Assert.Single(Single(assembly).Attempts).Session.Producer.Name);
    }

    [Fact]
    public void ATimeoutAndAFailureAreTheSameOutcomeClass()
    {
        RunAssembly assembly = Assemble(
            Session(1, SessionProducer.ImportJunit, Execution(TestOutcome.Failed)),
            Session(2, SessionProducer.ImportTrx, Execution(TestOutcome.Timeout)));

        Assert.Equal(TestOutcome.Timeout, Assert.Single(Single(assembly).Attempts).Execution.Outcome);
    }

    [Fact]
    public void ADifferentOutcomeClassIsNotADuplicate()
    {
        RunAssembly assembly = Assemble(
            Session(1, SessionProducer.ImportJunit, Execution(TestOutcome.Passed)),
            Session(2, SessionProducer.ImportTrx, Execution(TestOutcome.Failed)));

        Assert.Equal(2, Single(assembly).Attempts.Count);
    }

    [Fact]
    public void ATargetlessReportJoinsTheTestWithATarget()
    {
        RunAssembly assembly = Assemble(
            Session(1, SessionProducer.ImportJunit, Execution(TestOutcome.Passed, target: null)),
            Session(2, SessionProducer.ImportTrx, Execution(TestOutcome.Passed)));

        AssembledTest test = Single(assembly);
        Assert.Equal(Net8, test.Target);
        Assert.Equal(SessionProducer.ImportTrx, Assert.Single(test.Attempts).Session.Producer.Name);
    }

    [Fact]
    public void TheTargetBearingDuplicateIsKept()
    {
        // The SDK is the more specific producer, but only the TRX recorded the target.
        RunAssembly assembly = Assemble(
            Session(1, SessionProducer.SdkDotnet, Execution(TestOutcome.Passed, target: null)),
            Session(2, SessionProducer.ImportTrx, Execution(TestOutcome.Passed)));

        AssembledTest test = Single(assembly);
        Assert.Equal(Net8, test.Target);
        Assert.Equal(SessionProducer.ImportTrx, Assert.Single(test.Attempts).Session.Producer.Name);
    }

    [Fact]
    public void ATargetlessReportThatIsNoDuplicateStaysItsOwnTest()
    {
        RunAssembly assembly = Assemble(
            Session(1, SessionProducer.ImportJunit, Execution(TestOutcome.Failed, target: null)),
            Session(2, SessionProducer.ImportTrx, Execution(TestOutcome.Passed)));

        Assert.Equal([null, Net8], Single(assembly.Run).Tests.Select(t => t.Target));
    }

    [Fact]
    public void TwoWritersWithDisjointTimesAreNotDuplicates()
    {
        RunAssembly assembly = Assemble(
            At(Session(1, SessionProducer.ImportTrx, Execution(TestOutcome.Passed)), 0, 1),
            At(Session(2, SessionProducer.ImportJunit, Execution(TestOutcome.Passed)), 2, 3));

        AssembledTest test = Single(assembly);
        Assert.Equal(2, test.Attempts.Count);
        Assert.All(test.Attempts, a => Assert.False(a.Indistinct));
    }

    [Fact]
    public void TwoRunnersAreNeverDuplicates()
    {
        RunAssembly assembly = Assemble(
            OnRunner(Session(1, SessionProducer.ImportTrx, Execution(TestOutcome.Passed)), "runner-1"),
            OnRunner(Session(2, SessionProducer.ImportJunit, Execution(TestOutcome.Passed)), "runner-2"));

        Assert.Equal(2, Single(assembly).Attempts.Count);
        Assert.DoesNotContain(assembly.Diagnostics, d => d.Code == DiagnosticCodes.ResultsReportedTwice);
    }

    [Fact]
    public void OneWritersReportGivenTwiceIsOneAttempt()
    {
        RunAssembly assembly = Assemble(
            At(Session(1, SessionProducer.ImportJunit, Execution(TestOutcome.Passed, target: null, ms: 12)), 0, 3),
            At(Session(2, SessionProducer.ImportJunit, Execution(TestOutcome.Passed, target: null, ms: 12)), 0, 1));

        Assert.Equal(1, Assert.Single(Single(assembly).Attempts).Session.SessionId.ToByteArray()[^1]);
    }

    [Fact]
    public void OneWritersTwoRunsWithDifferentTimesAreTwoAttempts()
    {
        RunAssembly assembly = Assemble(
            At(Session(1, SessionProducer.ImportTrx, Execution(TestOutcome.Passed, ms: 12)), 0, 1),
            At(Session(2, SessionProducer.ImportTrx, Execution(TestOutcome.Passed, ms: 14)), 2, 3));

        AssembledTest test = Single(assembly);
        Assert.Equal([1, 2], test.Attempts.Select(a => a.Number));
        Assert.All(test.Attempts, a => Assert.False(a.Indistinct));
    }

    [Fact]
    public void SameNamedTestsWithoutAnAssemblyAreIndistinct()
    {
        RunAssembly assembly = Assemble(
            At(Session(1, SessionProducer.ImportJunit, Execution(TestOutcome.Failed, target: null, assembly: null)), 0, 1),
            At(Session(2, SessionProducer.ImportJunit, Execution(TestOutcome.Passed, target: null, assembly: null)), 2, 3));

        AssertIndistinct(assembly);
    }

    [Fact]
    public void TwoRunnersWithOneKeyAreIndistinct()
    {
        RunAssembly assembly = Assemble(
            OnRunner(At(Session(1, SessionProducer.ImportTrx, Execution(TestOutcome.Failed)), 0, 1), "runner-1"),
            OnRunner(At(Session(2, SessionProducer.ImportTrx, Execution(TestOutcome.Passed)), 2, 3), "runner-2"));

        AssertIndistinct(assembly);
    }

    [Fact]
    public void OverlappingSessionsAreIndistinct()
    {
        RunAssembly assembly = Assemble(
            At(Session(1, SessionProducer.ImportTrx, Execution(TestOutcome.Failed)), 0, 2),
            At(Session(2, SessionProducer.ImportTrx, Execution(TestOutcome.Passed)), 1, 3));

        AssertIndistinct(assembly);
    }

    [Fact]
    public void UndatedSessionsAreIndistinct()
    {
        RunAssembly assembly = Assemble(
            Session(1, SessionProducer.ImportTrx, Execution(TestOutcome.Failed)) with { StartedAt = null, EndedAt = null },
            Session(2, SessionProducer.ImportTrx, Execution(TestOutcome.Passed)) with { EndedAt = null });

        AssertIndistinct(assembly);
    }

    [Fact]
    public void AnAssemblyWithoutATargetProvesNothing()
    {
        RunAssembly fqn = Assemble(
            At(Session(1, SessionProducer.ImportJunit, Execution(TestOutcome.Failed, target: null)), 0, 1),
            At(Session(2, SessionProducer.ImportJunit, Execution(TestOutcome.Passed, target: null)), 2, 3));
        RunAssembly fingerprinted = Assemble(
            At(Session(1, SessionProducer.ImportJunit, Execution(TestOutcome.Failed, key: Fingerprint, target: null)), 0, 1),
            At(Session(2, SessionProducer.ImportJunit, Execution(TestOutcome.Passed, key: Fingerprint, target: null)), 2, 3));

        AssertIndistinct(fqn);
        AssertIndistinct(fingerprinted);
    }

    [Fact]
    public void ZeroMsTestsWithoutAnAssemblyAreNotMerged()
    {
        RunAssembly assembly = Assemble(
            Session(1, SessionProducer.ImportJunit, Execution(TestOutcome.Passed, target: null, assembly: null, ms: 0)),
            Session(2, SessionProducer.ImportJunit, Execution(TestOutcome.Passed, target: null, assembly: null, ms: 0)));

        AssertIndistinct(assembly);
        Assert.Equal(2, Single(assembly).Attempts.Count);
    }

    [Fact]
    public void AFingerprintProvesOneTest()
    {
        RunAssembly withoutAssembly = Assemble(
            At(Session(1, SessionProducer.ImportJunit, Execution(TestOutcome.Failed, key: Fingerprint, target: null, assembly: null)), 0, 1),
            At(Session(2, SessionProducer.ImportJunit, Execution(TestOutcome.Passed, key: Fingerprint, target: null, assembly: null)), 2, 3));
        RunAssembly withTarget = Assemble(
            At(Session(1, SessionProducer.ImportTrx, Execution(TestOutcome.Failed, key: Fingerprint, assembly: null)), 0, 1),
            At(Session(2, SessionProducer.ImportTrx, Execution(TestOutcome.Passed, key: Fingerprint, assembly: null)), 2, 3));

        foreach (RunAssembly assembly in new[] { withoutAssembly, withTarget })
        {
            AssembledTest test = Single(assembly);
            Assert.Equal([(1, false), (2, false)], test.Attempts.Select(a => (a.Number, a.Indistinct)));
            Assert.Empty(assembly.Diagnostics);
        }
    }

    [Fact]
    public void AnIndistinctExecutionMakesItsRunAttemptIndistinct()
    {
        TestExecution indistinct = Execution(TestOutcome.Passed) with { Identity = Identity(Key, Shop) with { Indistinct = true } };
        RunAssembly assembly = Assemble(
            At(Session(1, SessionProducer.SdkDotnet, Execution(TestOutcome.Failed)), 0, 1),
            At(Session(2, SessionProducer.SdkDotnet, indistinct), 2, 3),
            At(InRunAttempt(Session(3, SessionProducer.SdkDotnet, Execution(TestOutcome.Passed)), 2), 4, 5));

        Assert.Equal([true, true, false], Single(assembly).Attempts.Select(a => a.Indistinct));
        Assert.Empty(assembly.Diagnostics);
    }

    [Fact]
    public void DemotedCasesOfOneSessionShareTheirKey()
    {
        RunAssembly assembly = Assemble(
            At(Session(1, SessionProducer.SdkDotnet, Execution(TestOutcome.Passed), Execution(TestOutcome.Passed), Execution(TestOutcome.Failed)), 0, 1),
            At(InRunAttempt(Session(2, SessionProducer.SdkDotnet, Execution(TestOutcome.Passed)), 2), 4, 5));

        Assert.Equal(
            [(1, false, true), (1, false, true), (1, false, true), (2, false, false)],
            Single(assembly).Attempts.Select(a => (a.RunAttempt ?? 0, a.Indistinct, a.SharedKey)));
        Assert.Empty(assembly.Diagnostics);
    }

    [Fact]
    public void RetriesInOneSessionDoNotShareTheirKey()
    {
        TestExecution retry = Execution(TestOutcome.Passed) with { Attempt = new Attempt { Number = 2, Origin = AttemptOrigin.FrameworkRetry } };
        RunAssembly assembly = Assemble(At(Session(1, SessionProducer.SdkDotnet, Execution(TestOutcome.Failed), retry), 0, 1));

        Assert.All(Single(assembly).Attempts, a => Assert.False(a.SharedKey));
    }

    [Fact]
    public void ACollisionInAnEarlierRunAttemptLeavesTheLaterOneClean()
    {
        RunAssembly assembly = Assemble(
            OnRunner(At(Session(1, SessionProducer.ImportTrx, Execution(TestOutcome.Failed)), 0, 1), "runner-1"),
            OnRunner(At(Session(2, SessionProducer.ImportTrx, Execution(TestOutcome.Passed)), 0, 1), "runner-2"),
            OnRunner(At(InRunAttempt(Session(3, SessionProducer.ImportTrx, Execution(TestOutcome.Passed)), 2), 5, 6), "runner-1"));

        Assert.Equal([(1, 1, true), (1, 2, true), (2, 1, false)], Single(assembly).Attempts.Select(a => (a.RunAttempt ?? 0, a.Number, a.Indistinct)));
    }

    [Fact]
    public void ADuplicateCheckComesBeforeACollisionCheck()
    {
        // Without an assembly a JUnit-only pair would collide; here the JUnit report is the TRX's copy.
        RunAssembly assembly = Assemble(
            Session(1, SessionProducer.ImportTrx, Execution(TestOutcome.Passed, assembly: null)),
            Session(2, SessionProducer.ImportJunit, Execution(TestOutcome.Passed, assembly: null)));

        AssembledAttempt attempt = Assert.Single(Single(assembly).Attempts);
        Assert.False(attempt.Indistinct);
        Assert.Equal([DiagnosticCodes.ResultsReportedTwice], assembly.Diagnostics.Select(d => d.Code));
    }

    [Fact]
    public void ALastAttemptOnlyReportJoinsTheOtherWritersLastAttempt()
    {
        TestSession sdk = Session(1, SessionProducer.SdkDotnet, Execution(TestOutcome.Failed), Execution(TestOutcome.Passed, number: 2, origin: AttemptOrigin.FrameworkRetry));
        TestSession junit = Session(2, SessionProducer.ImportJunit, Execution(TestOutcome.Passed, target: null));

        foreach (RunAssembly assembly in new[] { Assemble(sdk, junit), Assemble(junit, sdk) })
        {
            AssembledTest test = Single(assembly);
            Assert.Equal([TestOutcome.Failed, TestOutcome.Passed], test.Attempts.Select(a => a.Execution.Outcome));
            Assert.All(test.Attempts, a => Assert.Same(sdk, a.Session));
        }
    }

    [Fact]
    public void AttemptsFollowRunAttemptThenSessionThenOrigin()
    {
        TestSession first = At(Session(1, SessionProducer.SdkDotnet,
            Execution(TestOutcome.Failed, number: 1, origin: AttemptOrigin.XpingRerun),
            Execution(TestOutcome.Failed, number: 2, origin: AttemptOrigin.FrameworkRetry),
            Execution(TestOutcome.Failed)), 0, 1);
        TestSession second = At(Session(2, SessionProducer.SdkDotnet, Execution(TestOutcome.Passed, ms: 1)), 2, 3);
        TestSession rerun = At(InRunAttempt(Session(3, SessionProducer.SdkDotnet, Execution(TestOutcome.Passed, ms: 2)), 2), 0, 1);

        AssembledTest test = Single(Assemble(rerun, second, first));

        Assert.Equal(
            [(1, AttemptOrigin.Initial, 1), (1, AttemptOrigin.FrameworkRetry, 2), (1, AttemptOrigin.XpingRerun, 3), (1, AttemptOrigin.Initial, 4), (2, AttemptOrigin.Initial, 1)],
            test.Attempts.Select(a => (a.RunAttempt ?? 0, a.Execution.Attempt.Origin, a.Number)));
    }

    [Fact]
    public void ALaterStepsFailureIsTheLastAttempt()
    {
        TestSession step1 = At(Session(1, SessionProducer.SdkDotnet,
            Execution(TestOutcome.Failed, ms: 10),
            Execution(TestOutcome.Passed, number: 2, origin: AttemptOrigin.FrameworkRetry, ms: 11)), 0, 1);
        TestSession step2 = At(Session(2, SessionProducer.SdkDotnet, Execution(TestOutcome.Failed, ms: 12)), 2, 3);

        AssembledTest test = Single(Assemble(step2, step1));

        Assert.Equal(TestOutcome.Failed, test.Attempts[^1].Execution.Outcome);
        Assert.Same(step2, test.Attempts[^1].Session);
        Assert.Equal([1, 2, 3], test.Attempts.Select(a => a.Number));
    }

    [Fact]
    public void NumbersRestartForEachRunAttempt()
    {
        AssembledTest test = Single(Assemble(
            At(Session(1, SessionProducer.ImportTrx, Execution(TestOutcome.Failed)), 0, 1),
            At(InRunAttempt(Session(2, SessionProducer.ImportTrx, Execution(TestOutcome.Passed)), 2), 5, 6)));

        Assert.Equal([1, 1], test.Attempts.Select(a => a.Number));
    }

    [Fact]
    public void ASingleSessionKeepsItsProducersOrder()
    {
        // Gaps (an execution skipped) and repeats (a Spec 002 §7 collision) are renumbered, never reordered.
        TestSession session = Session(1, SessionProducer.SdkDotnet,
            Execution(TestOutcome.Passed, number: 4, origin: AttemptOrigin.FrameworkRetry),
            Execution(TestOutcome.Failed, number: 1),
            Execution(TestOutcome.Failed, number: 2, origin: AttemptOrigin.FrameworkRetry));

        AssembledTest test = Single(Assemble(session));

        Assert.Equal([(1, 1), (2, 2), (4, 3)], test.Attempts.Select(a => (a.Execution.Attempt.Number, a.Number)));
    }

    [Fact]
    public void TwoTargetsAreTwoTests()
    {
        EnvironmentRun environment = Single(Assemble(Session(1, SessionProducer.ImportTrx,
            Execution(TestOutcome.Passed), Execution(TestOutcome.Failed, target: "net10.0"))).Run);

        Assert.Equal(["net10.0", Net8], environment.Tests.Select(t => t.Target));
    }

    [Fact]
    public void TwoAssembliesAreTwoTests()
    {
        EnvironmentRun environment = Single(Assemble(
            Session(1, SessionProducer.ImportTrx, Execution(TestOutcome.Passed, assembly: "Shop.Tests")),
            Session(2, SessionProducer.ImportTrx, Execution(TestOutcome.Failed, assembly: "Orders.Tests"))).Run);

        Assert.Equal(["Orders.Tests", "Shop.Tests"], environment.Tests.Select(t => t.Assembly));
        Assert.All(environment.Tests, t => Assert.False(Assert.Single(t.Attempts).Indistinct));
    }

    [Fact]
    public void AssembliesCompareWithoutCase()
    {
        RunAssembly assembly = Assemble(
            At(Session(1, SessionProducer.ImportTrx, Execution(TestOutcome.Failed, assembly: "shop.tests")), 0, 1),
            At(Session(2, SessionProducer.ImportTrx, Execution(TestOutcome.Passed, assembly: "Shop.Tests")), 2, 3));

        AssembledTest test = Single(assembly);
        Assert.Equal("shop.tests", test.Assembly);
        Assert.Equal(2, test.Attempts.Count);
    }

    [Fact]
    public void MatrixLegsAreTwoEnvironments()
    {
        RunAssembly assembly = Assemble(
            InEnvironment(Session(1, SessionProducer.ImportTrx, Execution(TestOutcome.Failed)), "windows-x64/test"),
            Session(2, SessionProducer.ImportTrx, Execution(TestOutcome.Failed)));

        Assert.Equal([Env, "windows-x64/test"], assembly.Run.Environments.Select(e => e.Key));
        Assert.Empty(assembly.Diagnostics);
    }

    [Fact]
    public void ShardsOfOneKeyAreOneEnvironment()
    {
        RunAssembly assembly = Assemble(
            OnRunner(Session(1, SessionProducer.ImportTrx, Execution(TestOutcome.Passed)), "runner-1"),
            OnRunner(Session(2, SessionProducer.ImportTrx, Execution(TestOutcome.Passed, key: Other)), "runner-2"));

        EnvironmentRun environment = Single(assembly.Run);
        Assert.Equal(2, environment.Sessions.Count);
        Assert.Equal([Key, Other], environment.Tests.Select(t => t.Key));
    }

    [Fact]
    public void ASessionWithoutEnvironmentIsInTheEmptyEnvironment()
    {
        RunAssembly assembly = Assemble(Session(1, SessionProducer.SdkDotnet, Execution(TestOutcome.Passed)) with { Environment = null, Run = null });

        Assert.Equal(string.Empty, Single(assembly.Run).Key);
    }

    [Fact]
    public void ASessionWithNoExecutionsIsKept()
    {
        TestSession empty = Session(1, SessionProducer.ImportTrx);

        RunAssembly assembly = Assemble(empty);

        Assert.Same(empty, Assert.Single(Single(assembly.Run).Sessions));
        Assert.Empty(Single(assembly.Run).Tests);
    }

    [Fact]
    public void APartialSessionMakesItsEnvironmentPartial()
    {
        RunAssembly assembly = RunAssembler.Assemble(
        [
            new RunInput(Session(1, SessionProducer.ImportTrx, Execution(TestOutcome.Passed)) with { State = TestSessionState.Partial }, "shard-1.trx"),
            new RunInput(InEnvironment(Session(2, SessionProducer.ImportTrx, Execution(TestOutcome.Passed)), "windows-x64/test"), "shard-2.trx"),
        ]);

        Assert.Equal([true, false], assembly.Run.Environments.Select(e => e.Partial));
        Diagnostic diagnostic = Assert.Single(assembly.Diagnostics);
        Assert.Equal((DiagnosticCodes.RunPartial, DiagnosticSeverity.Warning, "shard-1.trx"), (diagnostic.Code, diagnostic.Severity, diagnostic.File));
    }

    [Fact]
    public void AMissingShardFileIsNotDetected()
    {
        RunAssembly assembly = Assemble(
            OnRunner(Session(1, SessionProducer.ImportTrx, Execution(TestOutcome.Passed)), "runner-1"),
            OnRunner(Session(3, SessionProducer.ImportTrx, Execution(TestOutcome.Passed, key: Other)), "runner-3"));

        Assert.False(Single(assembly.Run).Partial);
        Assert.Empty(assembly.Diagnostics);
    }

    [Fact]
    public void TheIndistinctDiagnosticNamesTheTestsAndTheirFiles()
    {
        RunAssembly assembly = Assemble(
            OnRunner(Session(1, SessionProducer.ImportTrx, Execution(TestOutcome.Failed)), "runner-1"),
            OnRunner(Session(2, SessionProducer.ImportTrx, Execution(TestOutcome.Passed)), "runner-2"));

        Diagnostic diagnostic = Assert.Single(assembly.Diagnostics);
        Assert.Equal((DiagnosticCodes.ResultsIndistinct, DiagnosticSeverity.Warning), (diagnostic.Code, diagnostic.Severity));
        Assert.Equal(
            "1 test in environment linux-x64/test was reported by two files in the same attempt and may be two tests or two jobs, so it keeps no history for this run: fqn:Shop.Tests.CartTests.Adds [net8.0] (1.json, 2.json). For matrix legs, give each leg its own --env.",
            diagnostic.Message);
    }

    [Fact]
    public void SessionsAreNeverChanged()
    {
        foreach (string name in RunCases.Names())
        {
            IReadOnlyList<RunInput> inputs = RunCases.Inputs(name);
            string[] before = [.. inputs.Select(i => SessionDocument.Write(i.Session))];

            RunAssembly assembly = RunAssembler.Assemble(inputs);

            Assert.Equal(before, inputs.Select(i => SessionDocument.Write(i.Session)));
            Assert.All(assembly.Run.Sessions, s => Assert.Contains(inputs, i => ReferenceEquals(i.Session, s)));
            Assert.All(
                assembly.Run.Environments.SelectMany(e => e.Tests).SelectMany(t => t.Attempts),
                a => Assert.Contains(a.Execution, a.Session.Executions));
        }
    }

    private static void AssertIndistinct(RunAssembly assembly)
    {
        Assert.All(Single(assembly).Attempts, a => Assert.True(a.Indistinct));
        Assert.Equal([DiagnosticCodes.ResultsIndistinct], assembly.Diagnostics.Select(d => d.Code));
    }

    private static AssembledTest Single(RunAssembly assembly) => Assert.Single(Single(assembly.Run).Tests);

    private static EnvironmentRun Single(TestRun run) => Assert.Single(run.Environments);

    private static RunAssembly Assemble(params TestSession[] sessions) =>
        RunAssembler.Assemble([.. sessions.Select(s => new RunInput(s, $"{s.SessionId.ToByteArray()[^1]}.json"))]);

    private static TestSession Session(int id, string producer, params TestExecution[] executions) => new()
    {
        Producer = new SessionProducer(producer, "1.0.0"),
        SessionId = new Guid($"00000000-0000-4000-8000-{id:x12}"),
        StartedAt = T0,
        EndedAt = T0.AddMinutes(1),
        State = TestSessionState.Complete,
        Run = new RunContext { Provider = CiProvider.GitHub, RunId = "100", RunAttempt = 1 },
        Environment = new SessionEnvironment { Key = Env, KeySource = EnvironmentKeySource.Auto },
        Executions = executions,
    };

    private static TestSession At(TestSession session, int fromMinute, int toMinute) =>
        session with { StartedAt = T0.AddMinutes(fromMinute), EndedAt = T0.AddMinutes(toMinute) };

    private static TestSession OnRunner(TestSession session, string runner) =>
        session with { Environment = session.Environment! with { Runner = new RunnerInfo { Name = runner } } };

    private static TestSession InEnvironment(TestSession session, string key) =>
        session with { Environment = session.Environment! with { Key = key } };

    private static TestSession InRunAttempt(TestSession session, int runAttempt) =>
        session with { Run = session.Run! with { RunAttempt = runAttempt } };

    private static TestIdentity Identity(string key, string? assembly) => new()
    {
        Key = key,
        KeyKind = key.StartsWith("fp:", StringComparison.Ordinal) ? IdentityKeyKind.Fingerprint : IdentityKeyKind.Fqn,
        Fingerprint = key.StartsWith("fp:", StringComparison.Ordinal) ? key[3..] : null,
        FullyQualifiedName = "Shop.Tests.CartTests.Adds",
        Assembly = assembly,
    };

    private static TestExecution Execution(
        TestOutcome outcome,
        string key = Key,
        string? target = Net8,
        string? assembly = Shop,
        int number = 1,
        AttemptOrigin origin = AttemptOrigin.Initial,
        double? ms = null) => new()
        {
            Identity = Identity(key, assembly),
            Target = target,
            Attempt = new Attempt { Number = number, Origin = origin },
            Outcome = outcome,
            Duration = ms is { } value ? TimeSpan.FromMilliseconds(value) : null,
        };
}
