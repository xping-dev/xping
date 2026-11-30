// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Session.Models.Executions;

namespace Xping.Core.Tests.Rules;

/// <summary>
/// In-memory baseline sources that answer any query (Spec 004 §8), so the history check needs no
/// list of keys and doesn't wait for Spec 006's file format.
/// </summary>
internal static class AdversarialBaselines
{
    public const string UnrelatedEnvironment = "unrelated-env";
    public const string Target = "net8.0";

    private static readonly DateTimeOffset FirstSeen = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Every source the history check runs, named for its failure messages.</summary>
    public static IReadOnlyList<IBaselineSource> All(RuleInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        IReadOnlyList<string> environments = Environments(inputs.Results);
        FailureSignature? signature = FirstFailureSignature(inputs.Results);

        return
        [
            new Source("Empty", environments, (_, _, _) => null),
            new Source("NeverFails", environments, NeverFails),
            new Source("AlwaysFails", environments, (k, e, t) => AlwaysFails(k, e, t, signature)),
            new Source("HalfFlaky", environments, (k, e, t) => HalfFlaky(k, e, t, signature)),
            new Source("Extreme", environments, (k, e, t) => Extreme(k, e, t, signature)),
            .. new ulong[] { 1, 2, 3 }.Select(seed =>
                new Source($"Random({seed})", environments, (k, e, t) => Random(seed, k, e, t, signature))),
        ];
    }

    private static TestBaseline NeverFails(string key, string environment, string? target) =>
        new(key, environment, target,
            Runs: 100_000, FirstAttemptFailures: 0, FlakyRuns: 0, FinalFailures: 0, RunsSinceLastFailure: 100_000,
            FirstSeen, LastFailure: null,
            Window: [.. Enumerable.Repeat(new BaselineSample(RunOutcome.Pass, 1, 1, null), 100)]);

    private static TestBaseline AlwaysFails(string key, string environment, string? target, FailureSignature? signature) =>
        new(key, environment, target,
            Runs: 100, FirstAttemptFailures: 100, FlakyRuns: 0, FinalFailures: 100, RunsSinceLastFailure: 0,
            FirstSeen, LastFailure: FirstSeen.AddDays(30),
            Window: [.. Enumerable.Repeat(new BaselineSample(RunOutcome.Fail, 50, 1, signature), 100)]);

    private static TestBaseline HalfFlaky(string key, string environment, string? target, FailureSignature? signature) =>
        new(key, environment, target,
            Runs: 100, FirstAttemptFailures: 50, FlakyRuns: 50, FinalFailures: 0, RunsSinceLastFailure: 100,
            FirstSeen, LastFailure: null,
            Window:
            [
                .. Enumerable.Range(0, 100).Select(i => i % 2 == 0
                    ? new BaselineSample(RunOutcome.Pass, 20, 1, null)
                    : new BaselineSample(RunOutcome.Flaky, 40, 2, signature)),
            ]);

    // Nonsense on purpose: a rule must survive any numbers history gives it.
    private static TestBaseline Extreme(string key, string environment, string? target, FailureSignature? signature) =>
        new(key, environment, target,
            Runs: 3, FirstAttemptFailures: int.MaxValue, FlakyRuns: int.MaxValue, FinalFailures: int.MaxValue,
            RunsSinceLastFailure: int.MaxValue,
            FirstSeen, LastFailure: FirstSeen.AddYears(-10),
            Window:
            [
                .. Enumerable.Range(0, 10).Select(i => new BaselineSample(
                    (RunOutcome)(i % 3), double.MaxValue, int.MaxValue, i % 3 == 0 ? null : signature)),
            ]);

    private static TestBaseline Random(ulong seed, string key, string environment, string? target, FailureSignature? signature)
    {
        SplitMix64 random = new(SplitMix64.Mix(seed, key, environment, target));
        int runs = random.Next(1001);
        int windowLength = random.Next(51);
        return new TestBaseline(
            key, environment, target,
            runs,
            FirstAttemptFailures: random.Next(runs + 1),
            FlakyRuns: random.Next(runs + 1),
            FinalFailures: random.Next(runs + 1),
            RunsSinceLastFailure: random.Next(runs + 1),
            FirstSeen.AddMinutes(random.Next(500_000)),
            LastFailure: random.Next(2) == 0 ? null : FirstSeen.AddMinutes(random.Next(500_000)),
            Window:
            [
                .. Enumerable.Range(0, windowLength).Select(_ =>
                {
                    RunOutcome outcome = (RunOutcome)random.Next(3);
                    return new BaselineSample(
                        outcome,
                        random.NextDouble() * 10_000,
                        1 + random.Next(3),
                        outcome == RunOutcome.Pass ? null : signature);
                }),
            ]);
    }

    private static IReadOnlyList<string> Environments(TestRun? results) =>
    [
        .. (results?.Sessions ?? [])
            // §5: an execution without an environment uses the empty string as its environment key.
            .Select(session => session.Environment?.Key ?? string.Empty)
            .Append(UnrelatedEnvironment)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal),
    ];

    private static FailureSignature? FirstFailureSignature(TestRun? results) =>
        (results?.Sessions ?? [])
            .SelectMany(session => session.Executions)
            .Select(execution => execution.Failure?.Signature)
            .OfType<FailureSignature>()
            .FirstOrDefault();

    private sealed class Source(
        string name,
        IReadOnlyList<string> environments,
        Func<string, string, string?, TestBaseline?> make) : IBaselineSource
    {
        private static readonly string?[] Targets = [null, Target];

        public string Branch => "main";

        public TestBaseline? Find(string testKey, string environmentKey, string? target) =>
            make(testKey, environmentKey, target);

        public IReadOnlyList<TestBaseline> ForDeclaration(IReadOnlyList<string> declarationKeys) =>
        [
            .. declarationKeys
                .Distinct(StringComparer.Ordinal)
                .SelectMany(d => new[] { d, d + "#c1", d + "#c2" })
                .Order(StringComparer.Ordinal)
                .SelectMany(key => environments.SelectMany(environment => Targets.Select(target => make(key, environment, target))))
                .OfType<TestBaseline>(),
        ];

        public override string ToString() => name;
    }
}
