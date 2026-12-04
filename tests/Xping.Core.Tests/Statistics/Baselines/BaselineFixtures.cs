// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.Inputs;
using Xping.Session.Models.Executions;

namespace Xping.Core.Tests.Statistics.Baselines;

/// <summary>In-memory baselines (Spec 025 §11): <see cref="TestBaseline"/> is an input, no file is involved.</summary>
internal static class BaselineFixtures
{
    public const string Env = "os:linux/arch:x64/job:test";

    public static readonly DateTimeOffset FirstSeen = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static readonly FailureSignature SignatureA = Signature("a1b2c3d4e5f60718");

    public static TestBaseline Baseline(
        IReadOnlyList<BaselineSample> window,
        int? runs = null,
        int flakyRuns = 0,
        int finalFailures = 0,
        int? runsSinceLastFailure = null,
        DateTimeOffset? lastFailure = null,
        string key = "Tests.Calc.Add",
        string environment = Env,
        string? target = null)
    {
        int total = runs ?? window.Count;
        return new TestBaseline(
            key, environment, target,
            total, flakyRuns, finalFailures,
            runsSinceLastFailure ?? total,
            FirstSeen, lastFailure, window);
    }

    public static BaselineSample Pass(double? ms = 10) => new(RunOutcome.Pass, ms, 1, null);

    public static BaselineSample Flaky(double? ms = 10, FailureSignature? signature = null) =>
        new(RunOutcome.Flaky, ms, 2, signature);

    public static BaselineSample Fail(FailureSignature? signature = null) => new(RunOutcome.Fail, null, 3, signature);

    public static BaselineSample[] Passes(int count, double ms = 10) => [.. Enumerable.Repeat(Pass(ms), count)];

    public static BaselineSample[] PassesOf(params double[] durations) => [.. durations.Select(d => Pass(d))];

    public static FailureSignature Signature(
        string hash,
        int version = 1,
        SignatureDialect dialect = SignatureDialect.DotNet,
        SignatureQuality quality = SignatureQuality.Full) =>
        new() { Hash = hash, Version = version, Dialect = dialect, Quality = quality };
}
