// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.Inputs;
using Xping.Core.Tests.Statistics.Baselines;
using Xping.Session.Identity;
using Xping.Session.Models.Executions;

namespace Xping.Core.Tests.Rules.FailureTriage;

/// <summary>Baselines in memory for XP005's history cases (Spec 032 §13.2), from Spec 025's fixtures.</summary>
internal sealed class Xp005History(string branch = "main") : IBaselineSource
{
    /// <summary>A CI environment key: never equal to a laptop's (Spec 024 §4.3).</summary>
    public const string Ci = BaselineFixtures.Env;

    private readonly List<TestBaseline> _baselines = [];

    public string Branch { get; } = branch;

    /// <summary>The execution key of a test named <paramref name="fqn"/>, as <see cref="Xp005.Exec"/> builds it.</summary>
    public static string Key(string fqn) => IdentityKeys.ForRunName(IdentityKeys.RunName(fqn, null), null);

    /// <summary><paramref name="passes"/> passes, then <paramref name="tail"/>, oldest first.</summary>
    public static BaselineSample[] Window(int passes, params BaselineSample[] tail) =>
        [.. BaselineFixtures.Passes(passes), .. tail];

    /// <summary><paramref name="count"/> samples of one kind.</summary>
    public static BaselineSample[] Repeat(int count, BaselineSample sample) => [.. Enumerable.Repeat(sample, count)];

    /// <summary>
    /// A baseline of <paramref name="runs"/> runs for the test <paramref name="fqn"/>. Without a
    /// window: up to 100 passes.
    /// </summary>
    public Xp005History Add(
        string fqn,
        int runs,
        int flaky = 0,
        int final = 0,
        IReadOnlyList<BaselineSample>? window = null,
        string environment = Ci,
        string? target = "net8.0") =>
        AddKey(Key(fqn), runs, flaky, final, window, environment, target);

    /// <summary>As <see cref="Add"/>, for an execution key.</summary>
    public Xp005History AddKey(
        string key,
        int runs,
        int flaky = 0,
        int final = 0,
        IReadOnlyList<BaselineSample>? window = null,
        string environment = Ci,
        string? target = "net8.0")
    {
        bool failed = flaky + final > 0;
        _baselines.Add(BaselineFixtures.Baseline(
            window ?? BaselineFixtures.Passes(Math.Min(runs, 100)),
            runs,
            flaky,
            final,
            runsSinceLastFailure: failed ? 0 : runs,
            lastFailure: failed ? BaselineFixtures.FirstSeen.AddDays(10) : null,
            key: key,
            environment: environment,
            target: target));
        return this;
    }

    public TestBaseline? Find(string testKey, string environmentKey, string? target) =>
        _baselines.FirstOrDefault(b =>
            string.Equals(b.TestKey, testKey, StringComparison.Ordinal)
            && string.Equals(b.EnvironmentKey, environmentKey, StringComparison.Ordinal)
            && string.Equals(b.Target, target, StringComparison.Ordinal));

    public IReadOnlyList<TestBaseline> ForDeclaration(IReadOnlyList<string> declarationKeys) =>
    [
        .. _baselines
            .Where(b => declarationKeys.Contains(IdentityKeys.DeclarationKey(b.TestKey), StringComparer.Ordinal))
            .OrderBy(b => b.TestKey, StringComparer.Ordinal)
            .ThenBy(b => b.EnvironmentKey, StringComparer.Ordinal)
            .ThenBy(b => b.Target is not null)
            .ThenBy(b => b.Target, StringComparer.Ordinal),
    ];

    /// <summary>A flaky sample with <paramref name="signature"/>.</summary>
    public static BaselineSample FlakySample(FailureSignature? signature = null) => BaselineFixtures.Flaky(signature: signature);

    /// <summary>A final failure with <paramref name="signature"/>.</summary>
    public static BaselineSample FailSample(FailureSignature? signature = null) => BaselineFixtures.Fail(signature);
}
