// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Security.Cryptography;
using System.Text;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.FailureTriage;
using Xping.Core.Rules.Inputs;
using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;
using Xping.Session.Serialization;
using Xping.Testing;

namespace Xping.Core.Tests.Rules.FailureTriage;

/// <summary>Builders for XP005's unit cases (Spec 032 §13.3) and the §13.1 fixtures.</summary>
internal static class Xp005
{
    public const string Env = "linux-x64/test";
    public const string Fqn = "Shop.Tests.CheckoutTests.Applies_Voucher";
    public const string CaptureProducer = "xping-capture";
    public const string Trx = SessionProducer.ImportTrx;
    public const string Sdk = SessionProducer.SdkDotnet;

    private static readonly DateTime Start = new(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc);

    public static FailureTriageRule Rule { get; } = new();

    public static string FixtureFolder { get; } = RepositoryPaths.Combine("samples", "triage");

    public static FailureSignature Signature(string hash = "0123456789abcdef", string exceptionType = "Xunit.Sdk.EqualException", FailureSite? site = FailureSite.TestBody) =>
        new() { Version = 1, Hash = hash, Dialect = SignatureDialect.DotNet, Quality = SignatureQuality.Full, ExceptionType = exceptionType, Site = site };

    /// <summary>One execution of a test, with a key built from its name.</summary>
    public static TestExecution Exec(
        TestOutcome outcome,
        AttemptOrigin origin = AttemptOrigin.Initial,
        int number = 1,
        string fqn = Fqn,
        string? assembly = "Shop.Tests",
        string? target = "net8.0",
        Failure? failure = null,
        string? file = null,
        string? concreteClass = null,
        bool indistinct = false) =>
        new()
        {
            Identity = new TestIdentity
            {
                Key = IdentityKeys.ForRunName(IdentityKeys.RunName(fqn, concreteClass), null),
                KeyKind = IdentityKeyKind.Fqn,
                FullyQualifiedName = fqn,
                ConcreteClass = concreteClass,
                Assembly = assembly,
                Source = file is null ? null : new SourceLocation { File = file, Line = 31 },
                Indistinct = indistinct ? true : null,
            },
            Target = target,
            Attempt = new Attempt { Number = number, Origin = origin },
            Outcome = outcome,
            Failure = failure ?? (outcome is TestOutcome.Failed or TestOutcome.Timeout ? new Failure() : null),
        };

    public static TestExecution Fail(AttemptOrigin origin = AttemptOrigin.Initial, int number = 1, FailureSignature? signature = null) =>
        Exec(TestOutcome.Failed, origin, number, failure: new Failure { Signature = signature });

    public static TestExecution Pass(AttemptOrigin origin = AttemptOrigin.Initial, int number = 1) =>
        Exec(TestOutcome.Passed, origin, number);

    /// <summary>
    /// A session of one job. <paramref name="minute"/> places it in time: sessions a minute apart are
    /// disjoint, so two of them in one run attempt are reruns, not a collision (Spec 023 §5.5).
    /// <paramref name="minute"/> null leaves the times out.
    /// </summary>
    public static TestSession Job(
        string producer,
        int? runAttempt,
        int? minute,
        params TestExecution[] executions) =>
        Job(producer, runAttempt, minute, Env, executions);

    public static TestSession Job(
        string producer,
        int? runAttempt,
        int? minute,
        string? environment,
        params TestExecution[] executions)
    {
        DateTime? start = minute is { } m ? Start.AddMinutes(m) : null;
        TestSession session = new()
        {
            Producer = new SessionProducer(producer, "1.0.0"),
            SessionId = Guid.Empty,
            StartedAt = start,
            EndedAt = start?.AddSeconds(30),
            State = TestSessionState.Complete,
            Run = runAttempt is null ? null : new RunContext { Provider = CiProvider.GitHub, RunId = "100", RunAttempt = runAttempt },
            Environment = environment is null ? null : new SessionEnvironment { Key = environment, KeySource = EnvironmentKeySource.Auto },

            // Timed executions: two sessions of one producer are never one report given twice (§5.4).
            Executions = [.. executions.Select(e => e with { StartedAt = e.StartedAt ?? start })],
        };
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(SessionDocument.Write(session)));
        return session with { SessionId = new Guid(hash.AsSpan(0, 16)) };
    }

    /// <summary>One <c>initial</c> session of run attempt 1 at minute 0.</summary>
    public static TestSession Initial(params TestExecution[] executions) => Job(CaptureProducer, 1, 0, executions);

    /// <summary>A <c>capture</c> re-run session of run attempt 1.</summary>
    public static TestSession CaptureRerun(int minute, params TestExecution[] executions) => Job(CaptureProducer, 1, minute, executions);

    public static RuleInputs Inputs(
        IEnumerable<TestSession> sessions,
        IReadOnlyList<TestChange>? changes = null,
        IReadOnlyList<ChangedFile>? files = null,
        IBaselineSource? baselines = null) =>
        new(TestChanges: changes, ChangedFiles: files, Results: TestRules.Run(sessions), Baselines: baselines);

    /// <summary>Evaluates XP005 and runs Spec 004 §8's three harness checks on the same inputs.</summary>
    public static IReadOnlyList<Finding> Run(RuleInputs inputs)
    {
        RuleHarness.AssertWellFormed(Rule, inputs);
        RuleHarness.AssertDeterministic(Rule, inputs);
        RuleHarness.AssertHistoryInvariant(Rule, inputs);
        return RuleHarness.Evaluate(Rule, inputs);
    }

    public static IReadOnlyList<Finding> Run(params TestSession[] sessions) => Run(Inputs(sessions));

    public static Finding One(params TestSession[] sessions) => Assert.Single(Run(sessions));

    public static Finding One(RuleInputs inputs) => Assert.Single(Run(inputs));

    public static Evidence Item(Finding finding, string kind) => Assert.Single(finding.Evidence, e => e.Kind == kind);

    public static Evidence[] Items(Finding finding, string kind) => [.. finding.Evidence.Where(e => e.Kind == kind)];

    public static string[] Kinds(Finding finding) => [.. finding.Evidence.Select(e => e.Kind)];

    /// <summary>The verdict as <c>verdict/reason/source</c>.</summary>
    public static string Verdict(Finding finding)
    {
        Evidence verdict = Item(finding, "triageVerdict");
        return $"{verdict.Data["verdict"].TextValue}/{verdict.Data["reason"].TextValue}/{verdict.Data["source"].TextValue}";
    }

    public static string Name(Finding finding) => ((TestSubject)finding.Subject).Name;

    /// <summary>A test file with one test named <paramref name="name"/>.</summary>
    public static FileFacts TestFile(string name = Fqn, string path = "tests/Shop.Tests/CheckoutTests.cs") =>
        RuleSamples.File(path, old: [RuleSamples.Test(name)], @new: [RuleSamples.Test(name)]);

    /// <summary>A change of the test <paramref name="name"/> in <paramref name="path"/>.</summary>
    public static TestChange Change(
        TestChangeKind kind,
        string name = Fqn,
        string path = "tests/Shop.Tests/CheckoutTests.cs",
        ClassUnderTestChange? classUnderTest = null)
    {
        FileFacts file = kind == TestChangeKind.Added
            ? RuleSamples.File(path, FileChangeStatus.Added, @new: [RuleSamples.Test(name)])
            : TestFile(name, path);
        TestChange change = kind switch
        {
            TestChangeKind.Added => RuleSamples.Added(file, RuleSamples.Test(name)),
            TestChangeKind.Unchanged or TestChangeKind.Modified or TestChangeKind.Renamed =>
                RuleSamples.Paired(kind, file, RuleSamples.Test(name), RuleSamples.Test(name)),
            _ => new TestChange(kind, RuleSamples.Base(file, RuleSamples.Test(name)), RuleSamples.Head(file, RuleSamples.Test(name)), TestPairing.Containment, 0.9),
        };
        return classUnderTest is null ? change : change with { ClassUnderTest = classUnderTest };
    }

    public static ChangedFile Production(string path) =>
        new(new SourceFilePair(path, null, FileChangeStatus.Modified, "csharp", null, null), FileRole.Production);

    public static ChangedFile TestSource(string path) =>
        new(new SourceFilePair(path, null, FileChangeStatus.Modified, "csharp", null, null), FileRole.Test);

    /// <summary>The §13.1 fixture cases: each folder under <c>samples/triage/</c> that holds sessions.</summary>
    public static IEnumerable<string> Fixtures() =>
        Directory.EnumerateFiles(FixtureFolder, "*.session.json", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(FixtureFolder, Path.GetDirectoryName(f)!).Replace('\\', '/'))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);

    /// <summary>
    /// A fixture's sessions: every <c>*.session.json</c> in its folder. A TRX or JUnit report's is the
    /// one <c>Xping.Evidence.Tests</c> checks the real importer gives (Spec 032 §13.1).
    /// </summary>
    public static IReadOnlyList<TestSession> FixtureSessions(string fixture) =>
    [
        .. Directory.EnumerateFiles(Path.Combine(FixtureFolder, fixture), "*.session.json")
            .Order(StringComparer.Ordinal)
            .Select(file =>
            {
                SessionReadResult read = SessionDocument.Read(File.ReadAllText(file));
                Assert.True(read.IsLossless, $"{file} doesn't read losslessly.");
                return read.Session;
            }),
    ];
}
