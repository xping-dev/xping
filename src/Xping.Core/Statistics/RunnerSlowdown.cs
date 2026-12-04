// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.Inputs;
using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Core.Statistics;

/// <summary>
/// How much slower this run's runners were than usual, from the run's own passing tests (Spec 024
/// §9). Pure: no IO, no clock.
/// </summary>
public static class RunnerSlowdown
{
    /// <summary>Fewer eligible tests than this in a runner group give it no factor (§9.1 step 5).</summary>
    public const int MinTests = 30;

    /// <summary>Fewer passing window samples than this make a test not eligible (§9.1 step 3).</summary>
    public const int MinSamples = 10;

    /// <summary>A window median below this makes a test not eligible: timer noise and JIT dominate (§9.1 step 3).</summary>
    public const double MinMedianMs = 5;

    /// <summary>
    /// The factor of each runner group of <paramref name="environment"/>'s newest run attempt (§9.1).
    /// </summary>
    /// <param name="environment">One environment of the assembled run (Spec 023).</param>
    /// <param name="baselines">History of the default branch.</param>
    /// <param name="exclusions">The tests the diff touches; null when the diff is unknown, which gives no factor (§9.2).</param>
    /// <returns>One entry per runner group with enough eligible tests.</returns>
    public static RunnerSlowdowns Compute(EnvironmentRun environment, IBaselineSource baselines, SlowdownExclusions? exclusions)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(baselines);
        if (exclusions is null || environment.Sessions.Count == 0)
            return RunnerSlowdowns.Empty;

        // Absent is oldest: a null run attempt is newest only when every session has none.
        int? newest = environment.Sessions.Max(s => s.Run?.RunAttempt);
        TestSession[] current = [.. environment.Sessions.Where(s => s.Run?.RunAttempt == newest)];

        Dictionary<string, List<double>> ratios = new(StringComparer.Ordinal);
        foreach (AssembledTest test in environment.Tests)
        {
            AssembledAttempt[] attempts = [.. test.Attempts.Where(a => a.RunAttempt == newest)];
            if (attempts.Length != 1)
                continue;

            AssembledAttempt attempt = attempts[0];
            if (attempt.Indistinct
                || attempt.Execution.Outcome != TestOutcome.Passed
                || attempt.Execution.Duration is not { } duration
                || duration < TimeSpan.Zero
                || IsExcluded(test, exclusions))
            {
                continue;
            }

            if (WindowMedian(baselines.Find(test.Key, environment.Key, test.Target)) is not { } median)
                continue;

            string group = Group(attempt.Session);
            if (!ratios.TryGetValue(group, out List<double>? list))
                ratios[group] = list = [];
            list.Add(duration.TotalMilliseconds / median);
        }

        Dictionary<string, SlowdownFactor> factors = new(StringComparer.Ordinal);
        foreach ((string group, List<double> list) in ratios)
        {
            if (list.Count >= MinTests)
                factors[group] = new SlowdownFactor(Median(list), list.Count);
        }

        Dictionary<Guid, SlowdownFactor> bySession = new();
        foreach (TestSession session in current)
        {
            if (factors.TryGetValue(Group(session), out SlowdownFactor? factor))
                bySession[session.SessionId] = factor;
        }

        return new RunnerSlowdowns(bySession);
    }

    // The runner name is sensitive (Spec 001): compared here, never written. Sessions without one
    // form one group, an empty name counting as none; the prefix keeps that group apart from every name.
    private static string Group(TestSession session) =>
        session.Environment?.Runner?.Name is { Length: > 0 } name ? "r:" + name : "-";

    private static bool IsExcluded(AssembledTest test, SlowdownExclusions exclusions) =>
        exclusions.DeclarationKeys.Contains(IdentityKeys.DeclarationKey(test.Key))
        || (test.Attempts[0].Execution.Identity.Source?.File is { } file && exclusions.Paths.Contains(file));

    // Spec 025 §5.3's selection: flaky samples are left out, their duration is a retry's.
    private static double? WindowMedian(TestBaseline? baseline)
    {
        if (baseline is null)
            return null;

        List<double> samples =
        [
            .. baseline.Window
                .Where(s => s.Outcome == RunOutcome.Pass)
                .Select(s => s.DurationMs)
                .OfType<double>()
                .Where(d => double.IsFinite(d) && d >= 0),
        ];
        if (samples.Count < MinSamples)
            return null;

        double median = Median(samples);
        return median < MinMedianMs ? null : median;
    }

    // The middle value; for an even count, the mean of the two middle values.
    private static double Median(List<double> values)
    {
        values.Sort();
        int middle = values.Count / 2;
        return values.Count % 2 == 1 ? values[middle] : (values[middle - 1] + values[middle]) / 2;
    }
}

/// <summary>The factors of one environment's runner groups (Spec 024 §9.1).</summary>
public sealed class RunnerSlowdowns
{
    private readonly Dictionary<Guid, SlowdownFactor> _bySession;

    internal RunnerSlowdowns(Dictionary<Guid, SlowdownFactor> bySession) => _bySession = bySession;

    /// <summary>No factor for any session.</summary>
    public static RunnerSlowdowns Empty { get; } = new(new Dictionary<Guid, SlowdownFactor>());

    /// <summary>
    /// The factor of the runner that ran <paramref name="session"/>; null when its group had too few
    /// eligible tests, the session is from an earlier run attempt or another environment, or the diff
    /// is unknown.
    /// </summary>
    /// <param name="session">A session of the environment.</param>
    /// <returns>The factor, or null.</returns>
    public SlowdownFactor? For(TestSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return _bySession.GetValueOrDefault(session.SessionId);
    }
}

/// <summary>One runner group's slowdown (Spec 024 §9.1).</summary>
/// <param name="Factor">The median ratio of the group's eligible tests' durations to their window medians; not rounded.</param>
/// <param name="Tests">How many eligible tests it is the median of.</param>
public sealed record SlowdownFactor(double Factor, int Tests);

/// <summary>The tests the diff touches, left out of the factor (Spec 024 §9.2).</summary>
/// <param name="DeclarationKeys">Every declaration key of every test with a head version.</param>
/// <param name="Paths">Both paths of every changed file, repo-relative with <c>/</c>.</param>
public sealed record SlowdownExclusions(IReadOnlySet<string> DeclarationKeys, IReadOnlySet<string> Paths)
{
    /// <summary>Nothing excluded: for callers that know there is no diff.</summary>
    public static SlowdownExclusions None { get; } =
        new(new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));

    /// <summary>The exclusions of one diff.</summary>
    /// <param name="files">The changed files (Spec 011); null when unknown.</param>
    /// <param name="tests">The test changes (Spec 017); null when unknown.</param>
    /// <returns>The exclusions, or null when either input is null: the diff is unknown, so no factor.</returns>
    public static SlowdownExclusions? From(IReadOnlyList<ChangedFile>? files, IReadOnlyList<TestChange>? tests)
    {
        if (files is null || tests is null)
            return null;

        // Every kind with a head side, unchanged included: a helper beside it in the file may have changed.
        HashSet<string> keys = new(
            tests.Where(t => t.New is not null).SelectMany(t => Rules.DeclarationKeys.Of(t.New!.Test)),
            StringComparer.Ordinal);

        HashSet<string> paths = new(StringComparer.Ordinal);
        foreach (ChangedFile file in files)
        {
            paths.Add(file.File.Path);
            if (file.File.OldPath is { } old)
                paths.Add(old);
        }

        return new SlowdownExclusions(keys, paths);
    }
}
