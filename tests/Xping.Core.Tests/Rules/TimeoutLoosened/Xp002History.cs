// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Core.Tests.Rules.TimeoutLoosened;

/// <summary>
/// History for XP002's verdict cases (Spec 029 §12.2): baselines in memory and a run assembled from
/// sessions built in code, as Spec 024 §10's slowdown cases.
/// </summary>
internal sealed class Xp002History : IBaselineSource
{
    public const string Env = "os:linux/arch:x64/job:test";
    public const string Other = "os:windows/arch:x64/job:test";
    public const string Net8 = "net8.0";

    private readonly List<TestBaseline> _baselines = [];
    private readonly Dictionary<string, List<TestExecution>> _executions = new(StringComparer.Ordinal);

    public string Branch => "main";

    /// <summary>The assembled run; null when nothing ran.</summary>
    public TestRun? Results =>
        _executions.Count == 0
            ? null
            : TestRules.Run(_executions.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => TestRules.NewSession(e.Key, [.. e.Value])));

    /// <summary>The single declaration key of a test without a fingerprint or concrete classes.</summary>
    public static string Key(TestFacts test) => Assert.Single(DeclarationKeys.Of(test));

    /// <summary>100 passing samples whose R-7 p50, p95 and p99 are 181, 224 and the given p99 (Problem 1: 236).</summary>
    public static BaselineSample[] Problem1Window(double p99 = 236) =>
    [
        .. Enumerable.Repeat(170.0, 49)
            .Concat(Enumerable.Repeat(181.0, 45))
            .Concat(Enumerable.Repeat(224.0, 4))
            .Concat(Enumerable.Repeat(p99, 2))
            .Select(ms => new BaselineSample(RunOutcome.Pass, ms, 1, null)),
    ];

    /// <summary><paramref name="count"/> passing samples of <paramref name="ms"/>.</summary>
    public static BaselineSample[] Passes(int count, double ms) =>
        [.. Enumerable.Repeat(new BaselineSample(RunOutcome.Pass, ms, 1, null), count)];

    public Xp002History Baseline(string key, IReadOnlyList<BaselineSample> window, int? runs = null, string environment = Env, string? target = Net8)
    {
        int total = runs ?? window.Count;
        _baselines.Add(new TestBaseline(key, environment, target, total, 0, 0, total, DateTimeOffset.UnixEpoch, null, window));
        return this;
    }

    /// <summary>The test ran in <paramref name="environment"/>.</summary>
    public Xp002History Ran(string key, double ms = 400, string environment = Env, string? target = Net8, TestOutcome outcome = TestOutcome.Passed)
    {
        if (!_executions.TryGetValue(environment, out List<TestExecution>? list))
            _executions[environment] = list = [];
        list.Add(Execution(key, ms, target, outcome));
        return this;
    }

    /// <summary>
    /// <paramref name="count"/> other tests outside the diff, each with 10 passing samples around a
    /// 100 ms median, and each <paramref name="ratio"/> times its median in this run.
    /// </summary>
    public Xp002History Others(double ratio, int count = 120, string environment = Env)
    {
        for (int i = 0; i < count; i++)
        {
            string key = IdentityKeys.ForRunName($"Acme.Other.Tests.Suite.Test{i:D3}", null);
            Baseline(key, [.. Enumerable.Range(0, 10).Select(j => new BaselineSample(RunOutcome.Pass, 100 + ((j - 4.5) * 0.5), 1, null))], environment: environment);
            Ran(key, 100 * ratio, environment);
        }

        return this;
    }

    public TestBaseline? Find(string testKey, string environmentKey, string? target) =>
        _baselines.FirstOrDefault(b =>
            string.Equals(b.TestKey, testKey, StringComparison.Ordinal)
            && string.Equals(b.EnvironmentKey, environmentKey, StringComparison.Ordinal)
            && string.Equals(b.Target, target, StringComparison.Ordinal));

    public IReadOnlyList<TestBaseline> ForDeclaration(IReadOnlyList<string> declarationKeys) =>
        [.. _baselines.Where(b => declarationKeys.Contains(IdentityKeys.DeclarationKey(b.TestKey), StringComparer.Ordinal))];

    /// <summary>
    /// Evaluates XP002 with this history and runs Spec 004 §8's harness checks, with and without the run.
    /// </summary>
    public IReadOnlyList<Finding> Run(IReadOnlyList<TestChange> changes, IReadOnlyList<ChangedFile>? changedFiles)
    {
        RuleInputs inputs = new(TestChanges: changes, ChangedFiles: changedFiles, Results: Results, Baselines: this);
        foreach (RuleInputs checkedInputs in new[] { inputs, inputs with { Results = null } })
        {
            RuleHarness.AssertWellFormed(Xp002.Rule, checkedInputs);
            RuleHarness.AssertDeterministic(Xp002.Rule, checkedInputs);
            RuleHarness.AssertHistoryInvariant(Xp002.Rule, checkedInputs);
        }

        return RuleHarness.Evaluate(Xp002.Rule, inputs);
    }

    public static ChangedFile Changed(string path, FileRole role = FileRole.Test) =>
        new(new SourceFilePair(path, null, FileChangeStatus.Modified, "csharp", null, null), role);

    private static TestExecution Execution(string key, double ms, string? target, TestOutcome outcome) => new()
    {
        Identity = new TestIdentity
        {
            Key = key,
            KeyKind = IdentityKeyKind.Fqn,
            FullyQualifiedName = key["fqn:".Length..],
            Assembly = "Acme.Tests",
        },
        Target = target,
        Attempt = Attempt.Initial,
        Outcome = outcome,
        Duration = TimeSpan.FromMilliseconds(ms),
    };
}
