// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Core.Tests.Statistics.Baselines;
using Xping.Session.Identity;

namespace Xping.Core.Tests.Rules.TestSkipped;

/// <summary>Baselines in memory for XP003's history cases (Spec 030 §12.2), from Spec 025's fixtures.</summary>
internal sealed class Xp003History : IBaselineSource
{
    public const string Env = BaselineFixtures.Env;
    public const string Windows = "os:windows/arch:x64/job:test";

    private readonly List<TestBaseline> _baselines = [];

    public string Branch => "main";

    /// <summary>The single declaration key of a test without a fingerprint or concrete classes.</summary>
    public static string Key(TestFacts test) => Assert.Single(DeclarationKeys.Of(test));

    /// <summary>
    /// A baseline of <paramref name="runs"/> runs for <paramref name="key"/>, with a window of up to
    /// 100 passes (the lifetime counters are what XP003 reads).
    /// </summary>
    public Xp003History Add(
        string key,
        int runs,
        int flaky = 0,
        int final = 0,
        string environment = Env,
        string? target = null)
    {
        bool failed = flaky + final > 0;
        _baselines.Add(BaselineFixtures.Baseline(
            BaselineFixtures.Passes(Math.Min(runs, 100)),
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

    public Xp003History Add(TestFacts test, int runs, int flaky = 0, int final = 0, string environment = Env, string? target = null) =>
        Add(Key(test), runs, flaky, final, environment, target);

    public TestBaseline? Find(string testKey, string environmentKey, string? target) =>
        _baselines.FirstOrDefault(b =>
            string.Equals(b.TestKey, testKey, StringComparison.Ordinal)
            && string.Equals(b.EnvironmentKey, environmentKey, StringComparison.Ordinal)
            && string.Equals(b.Target, target, StringComparison.Ordinal));

    public IReadOnlyList<TestBaseline> ForDeclaration(IReadOnlyList<string> declarationKeys) =>
        [.. _baselines.Where(b => declarationKeys.Contains(IdentityKeys.DeclarationKey(b.TestKey), StringComparer.Ordinal))];
}
