// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Rules.Inputs;
using Xping.Core.Statistics;
using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;
using static Xping.Core.Tests.Rules.RuleSamples;

namespace Xping.Core.Tests.Statistics;

public sealed class RunnerSlowdownTests
{
    private const string Env = "os:linux/arch:x64/job:test";
    private const string Net8 = "net8.0";
    private const string Net9 = "net9.0";

    [Fact]
    public void AUniformlySlowerRunGivesItsRatio()
    {
        Scenario run = new();
        TestSession session = run.Session(1);
        run.AddMany(40, session, ratio: 1.7);

        SlowdownFactor? factor = run.Compute().For(session);

        Assert.NotNull(factor);
        Assert.Equal(1.7, factor.Factor, 9);
        Assert.Equal(40, factor.Tests);
    }

    [Fact]
    public void FewerThan30EligibleTestsGiveNoFactor()
    {
        Scenario run = new();
        TestSession session = run.Session(1);
        run.AddMany(29, session, ratio: 1.5);

        Assert.Null(run.Compute().For(session));

        run.AddMany(1, session, ratio: 1.5, first: 29);
        Assert.Equal(30, run.Compute().For(session)?.Tests);
    }

    [Fact]
    public void ChangedTestsAreExcluded()
    {
        Scenario run = new();
        TestSession session = run.Session(1);
        run.AddMany(30, session, ratio: 1.2);

        // An unchanged test counts too: a helper beside it in its file may have changed.
        TestFacts test = Test(Name(0));
        FileFacts file = File("tests/CartTests.cs", old: [test], @new: [test]);
        SlowdownExclusions exclusions = SlowdownExclusions.From([], [Paired(TestChangeKind.Unchanged, file, test, test)])!;

        Assert.Contains(IdentityKeys.ForRunName(Name(0), null), exclusions.DeclarationKeys);
        Assert.Null(run.Compute(exclusions).For(session));
    }

    [Fact]
    public void ADeletedTestExcludesNothing()
    {
        Scenario run = new();
        TestSession session = run.Session(1);
        run.AddMany(30, session, ratio: 1.2);

        TestFacts test = Test(Name(0));
        FileFacts file = File("tests/CartTests.cs", old: [test], @new: []);
        SlowdownExclusions exclusions = SlowdownExclusions.From([], [Deleted(file, test)])!;

        Assert.Empty(exclusions.DeclarationKeys);
        Assert.Equal(30, run.Compute(exclusions).For(session)?.Tests);
    }

    [Fact]
    public void TestsInChangedFilesAreExcluded()
    {
        Scenario run = new();
        TestSession session = run.Session(1);
        run.AddMany(29, session, ratio: 1.2);
        run.Add(Name(29), session, ratio: 1.2, file: "tests/Old.cs");
        run.Add(Name(30), session, ratio: 1.2, file: "tests/New.cs");

        Assert.Equal(31, run.Compute().For(session)?.Tests);

        SlowdownExclusions renamed = SlowdownExclusions.From([Changed("tests/New.cs", oldPath: "tests/Old.cs")], [])!;
        Assert.Null(run.Compute(renamed).For(session));
        Assert.Contains("tests/New.cs", renamed.Paths);
        Assert.Contains("tests/Old.cs", renamed.Paths);
    }

    [Fact]
    public void ProductionChangesExcludeNothing()
    {
        Scenario run = new();
        TestSession session = run.Session(1);
        run.AddMany(30, session, ratio: 1.3);

        SlowdownExclusions exclusions = SlowdownExclusions.From([Changed("src/Cart.cs", role: FileRole.Production)], [])!;

        SlowdownFactor? factor = run.Compute(exclusions).For(session);
        Assert.Equal(30, factor?.Tests);
        Assert.Equal(1.3, factor!.Factor, 9);
    }

    [Fact]
    public void RetriedFailedAndIndistinctTestsAreNotEligible()
    {
        Scenario run = new();
        TestSession session = run.Session(1);
        run.AddMany(30, session, ratio: 1.0);

        run.Add(new AssembledTest("fqn:X.Retried", Net8, "Shop.Tests",
        [
            Attempt(session, Execution("fqn:X.Retried", TestOutcome.Failed, 1000), 1),
            Attempt(session, Execution("fqn:X.Retried", TestOutcome.Passed, 1000), 2),
        ]));
        run.Add(new AssembledTest("fqn:X.Failed", Net8, "Shop.Tests", [Attempt(session, Execution("fqn:X.Failed", TestOutcome.Failed, 1000), 1)]));
        run.Add(new AssembledTest("fqn:X.Skipped", Net8, "Shop.Tests", [Attempt(session, Execution("fqn:X.Skipped", TestOutcome.Skipped, 1000), 1)]));
        run.Add(new AssembledTest("fqn:X.Indistinct", Net8, "Shop.Tests", [Attempt(session, Execution("fqn:X.Indistinct", TestOutcome.Passed, 1000), 1, indistinct: true)]));
        run.Add(new AssembledTest("fqn:X.NoDuration", Net8, "Shop.Tests", [Attempt(session, Execution("fqn:X.NoDuration", TestOutcome.Passed, null), 1)]));
        foreach (string key in new[] { "fqn:X.Retried", "fqn:X.Failed", "fqn:X.Skipped", "fqn:X.Indistinct", "fqn:X.NoDuration" })
            run.Baseline(key, Net8, Window(100));

        SlowdownFactor? factor = run.Compute().For(session);
        Assert.Equal(30, factor?.Tests);
        Assert.Equal(1.0, factor!.Factor, 9);
    }

    [Fact]
    public void FlakySamplesAreNotPartOfTheBaseline()
    {
        Scenario run = new();
        TestSession session = run.Session(1);
        run.AddMany(29, session, ratio: 1.0);

        // Nine passing samples and many slow flaky ones: too few samples once flaky ones are left out.
        run.Add("fqn:X.Flaky", session, ratio: 1.0, window: [.. Window(100, count: 9), .. Samples(RunOutcome.Flaky, 5000, 10)]);
        Assert.Null(run.Compute().For(session));

        // Ten passing samples: the flaky ones still don't raise the median.
        run.Baseline("fqn:X.Flaky", Net8, [.. Window(100, count: 10), .. Samples(RunOutcome.Flaky, 5000, 10)]);
        SlowdownFactor? factor = run.Compute().For(session);
        Assert.Equal(30, factor?.Tests);
        Assert.Equal(1.0, factor!.Factor, 9);
    }

    [Fact]
    public void TooFewSamplesOrATinyMedianAreNotEligible()
    {
        Scenario run = new();
        TestSession session = run.Session(1);
        run.AddMany(29, session, ratio: 1.0);

        run.Add("fqn:X.Few", session, ratio: 1.0, window: Window(100, count: 9));
        run.Add("fqn:X.Tiny", session, ratio: 1.0, window: Window(4.9));
        run.Add("fqn:X.Unknown", session, ratio: 1.0, window: [.. Window(100, count: 9), new BaselineSample(RunOutcome.Pass, null, 1, null), new BaselineSample(RunOutcome.Pass, double.NaN, 1, null)]);
        run.Add("fqn:X.Fail", session, ratio: 1.0, window: [.. Window(100, count: 9), new BaselineSample(RunOutcome.Fail, null, 1, null)]);
        run.Add(new AssembledTest("fqn:X.NoHistory", Net8, "Shop.Tests", [Attempt(session, Execution("fqn:X.NoHistory", TestOutcome.Passed, 100), 1)]));
        Assert.Null(run.Compute().For(session));

        run.Add("fqn:X.Five", session, ratio: 1.0, window: [.. Samples(RunOutcome.Pass, 5, 10)]);
        Assert.Equal(30, run.Compute().For(session)?.Tests);
    }

    [Fact]
    public void TheWindowMedianOfAnEvenCountIsTheMeanOfTheMiddleTwo()
    {
        Scenario run = new();
        TestSession session = run.Session(1);
        BaselineSample[] window = [.. Samples(RunOutcome.Pass, 80, 5), .. Samples(RunOutcome.Pass, 120, 5)];
        for (int i = 0; i < 30; i++)
            run.Add(Name(i), session, ratio: 1.0, window: window, medianMs: 100);

        // Every test ran 100 ms: the ratio is 1 only when the window median is (80 + 120) / 2.
        Assert.Equal(1.0, run.Compute().For(session)!.Factor, 9);
    }

    [Fact]
    public void OnlyTheNewestRunAttemptCounts()
    {
        Scenario run = new();
        TestSession first = run.Session(1, runner: "vm-a", runAttempt: 1);
        TestSession second = run.Session(2, runner: "vm-b", runAttempt: 2);
        TestSession unnumbered = run.Session(3, runner: "vm-c", runAttempt: null);
        for (int i = 0; i < 30; i++)
        {
            string key = Name(i);
            run.Add(new AssembledTest(key, Net8, "Shop.Tests",
            [
                Attempt(unnumbered, Execution(key, TestOutcome.Passed, 900), 1),
                Attempt(first, Execution(key, TestOutcome.Failed, 900), 1),
                Attempt(second, Execution(key, TestOutcome.Passed, 150), 1),
            ]));
            run.Baseline(key, Net8, Window(100));
        }

        RunnerSlowdowns slowdowns = run.Compute();

        Assert.Equal(1.5, slowdowns.For(second)!.Factor, 9);
        Assert.Null(slowdowns.For(first));
        Assert.Null(slowdowns.For(unnumbered));
    }

    [Fact]
    public void BaselinesAreLookedUpPerTarget()
    {
        Scenario run = new();
        TestSession session = run.Session(1);
        for (int i = 0; i < 15; i++)
        {
            run.Add(Name(i), session, ratio: 2.0, target: Net8, medianMs: 100);
            run.Add(Name(i), session, ratio: 2.0, target: Net9, medianMs: 300);
        }

        SlowdownFactor? factor = run.Compute().For(session);
        Assert.Equal(30, factor?.Tests);
        Assert.Equal(2.0, factor!.Factor, 9);
    }

    [Fact]
    public void EachRunnerGetsItsOwnFactor()
    {
        Scenario run = new();
        TestSession a = run.Session(1, runner: "vm-a");
        TestSession b = run.Session(2, runner: "vm-b");
        TestSession c = run.Session(3, runner: "vm-c");
        run.AddMany(30, a, ratio: 1.0, first: 0);
        run.AddMany(30, b, ratio: 1.0, first: 30);
        run.AddMany(30, c, ratio: 2.0, first: 60);

        RunnerSlowdowns slowdowns = run.Compute();

        Assert.Equal(1.0, slowdowns.For(a)!.Factor, 9);
        Assert.Equal(1.0, slowdowns.For(b)!.Factor, 9);
        Assert.Equal(2.0, slowdowns.For(c)!.Factor, 9);
        Assert.Equal(30, slowdowns.For(c)!.Tests);
    }

    [Fact]
    public void SessionsWithoutARunnerNameAreOneGroup()
    {
        Scenario run = new();
        TestSession a = run.Session(1);
        TestSession b = run.Session(2);
        TestSession named = run.Session(3, runner: "vm-a");
        run.AddMany(15, a, ratio: 1.4, first: 0);
        run.AddMany(15, b, ratio: 1.4, first: 15);
        run.AddMany(15, named, ratio: 1.4, first: 30);

        RunnerSlowdowns slowdowns = run.Compute();

        Assert.Equal(30, slowdowns.For(a)?.Tests);
        Assert.Same(slowdowns.For(a), slowdowns.For(b));
        Assert.Null(slowdowns.For(named));
    }

    [Fact]
    public void ChangedInheritedTestsAreExcluded()
    {
        Scenario run = new();
        TestSession session = run.Session(1);
        run.AddMany(29, session, ratio: 1.0);

        // The test is declared on a base class and runs under its concrete class's name.
        string executed = IdentityKeys.ForRunName(IdentityKeys.RunName("Shop.Tests.CartBase.Adds", "Shop.Tests.SqlCart"), null);
        run.Add(executed, session, ratio: 1.0);
        Assert.Equal(30, run.Compute().For(session)?.Tests);

        TestFacts test = Test("Shop.Tests.CartBase.Adds", concreteClasses: ["Shop.Tests.SqlCart"]);
        FileFacts file = File("tests/CartBase.cs", old: [test], @new: [test]);
        SlowdownExclusions exclusions = SlowdownExclusions.From([], [Paired(TestChangeKind.Modified, file, test, test)])!;

        Assert.Null(run.Compute(exclusions).For(session));
    }

    [Fact]
    public void AnUnknownDiffGivesNoFactor()
    {
        Scenario run = new();
        TestSession session = run.Session(1);
        run.AddMany(40, session, ratio: 1.5);

        Assert.Null(SlowdownExclusions.From(null, []));
        Assert.Null(SlowdownExclusions.From([], null));
        Assert.Null(run.Compute(null).For(session));
        Assert.NotNull(run.Compute(SlowdownExclusions.From([], [])).For(session));
    }

    [Fact]
    public void AFewMuchSlowerTestsDontMoveTheFactor()
    {
        Scenario run = new();
        TestSession session = run.Session(1);
        run.AddMany(40, session, ratio: 1.0);
        run.AddMany(5, session, ratio: 20.0, first: 40);

        SlowdownFactor? factor = run.Compute().For(session);
        Assert.Equal(45, factor?.Tests);
        Assert.Equal(1.0, factor!.Factor, 9);
    }

    [Fact]
    public void ASessionOfAnotherEnvironmentGetsNoFactor()
    {
        Scenario run = new();
        TestSession session = run.Session(1);
        run.AddMany(30, session, ratio: 1.0);

        Assert.Null(run.Compute().For(session with { SessionId = Guid.NewGuid() }));
    }

    private static string Name(int i) => $"Shop.Tests.CartTests.Test{i:D3}";

    private static ChangedFile Changed(string path, string? oldPath = null, FileRole role = FileRole.Test) =>
        new(new SourceFilePair(path, oldPath, oldPath is null ? FileChangeStatus.Modified : FileChangeStatus.Renamed, "csharp", null, null), role);

    // Ten passing samples around the median, so the median is exactly it.
    private static BaselineSample[] Window(double medianMs, int count = 10) =>
        [.. Enumerable.Range(0, count).Select(i => new BaselineSample(RunOutcome.Pass, medianMs + (i - ((count - 1) / 2.0)) * 0.01 * medianMs, 1, null))];

    private static IEnumerable<BaselineSample> Samples(RunOutcome outcome, double ms, int count) =>
        Enumerable.Repeat(new BaselineSample(outcome, ms, outcome == RunOutcome.Flaky ? 2 : 1, null), count);

    private static AssembledAttempt Attempt(TestSession session, TestExecution execution, int number, bool indistinct = false) =>
        new(session, execution, number, indistinct, SharedKey: false);

    private static TestExecution Execution(string key, TestOutcome outcome, double? ms, string? target = Net8, string? file = null) => new()
    {
        Identity = new TestIdentity
        {
            Key = key,
            KeyKind = IdentityKeyKind.Fqn,
            FullyQualifiedName = "Shop.Tests.CartTests.Adds",
            Assembly = "Shop.Tests",
            Source = file is null ? null : new SourceLocation { File = file },
        },
        Target = target,
        Attempt = Xping.Session.Models.Executions.Attempt.Initial,
        Outcome = outcome,
        Duration = ms is { } value ? TimeSpan.FromMilliseconds(value) : null,
    };

    /// <summary>One environment built test by test, with its baselines.</summary>
    private sealed class Scenario : IBaselineSource
    {
        private readonly List<TestSession> _sessions = [];
        private readonly List<AssembledTest> _tests = [];
        private readonly Dictionary<(string Key, string? Target), IReadOnlyList<BaselineSample>> _windows = new();

        public string Branch => "main";

        public TestSession Session(int id, string? runner = null, int? runAttempt = 1)
        {
            TestSession session = new()
            {
                Producer = new SessionProducer(SessionProducer.SdkDotnet, "1.0.0"),
                SessionId = new Guid($"00000000-0000-4000-8000-{id:x12}"),
                State = TestSessionState.Complete,
                Run = new RunContext { Provider = CiProvider.GitHub, RunId = "100", RunAttempt = runAttempt },
                Environment = new SessionEnvironment
                {
                    Key = Env,
                    KeySource = EnvironmentKeySource.Auto,
                    Runner = runner is null ? null : new RunnerInfo { Name = runner },
                },
                Executions = [],
            };
            _sessions.Add(session);
            return session;
        }

        public void AddMany(int count, TestSession session, double ratio, int first = 0)
        {
            for (int i = first; i < first + count; i++)
                Add(Name(i), session, ratio);
        }

        public void Add(
            string key,
            TestSession session,
            double ratio,
            string? target = Net8,
            double medianMs = 100,
            string? file = null,
            IReadOnlyList<BaselineSample>? window = null)
        {
            string executionKey = key.Contains(':', StringComparison.Ordinal) ? key : IdentityKeys.ForRunName(key, null);
            Add(new AssembledTest(executionKey, target, "Shop.Tests",
                [Attempt(session, Execution(executionKey, TestOutcome.Passed, medianMs * ratio, target, file), 1)]));
            Baseline(executionKey, target, window ?? Window(medianMs));
        }

        public void Add(AssembledTest test) => _tests.Add(test);

        public void Baseline(string key, string? target, IReadOnlyList<BaselineSample> window) => _windows[(key, target)] = window;

        public RunnerSlowdowns Compute() => Compute(SlowdownExclusions.None);

        public RunnerSlowdowns Compute(SlowdownExclusions? exclusions) =>
            RunnerSlowdown.Compute(new EnvironmentRun(Env, _sessions, _tests, Partial: false), this, exclusions);

        public TestBaseline? Find(string testKey, string environmentKey, string? target)
        {
            Assert.Equal(Env, environmentKey);
            return _windows.TryGetValue((testKey, target), out IReadOnlyList<BaselineSample>? window)
                ? new TestBaseline(testKey, environmentKey, target, window.Count, 0, 0, window.Count, DateTimeOffset.UnixEpoch, null, window)
                : null;
        }

        public IReadOnlyList<TestBaseline> ForDeclaration(IReadOnlyList<string> declarationKeys) => throw new NotSupportedException();
    }
}
