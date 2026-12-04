// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.Inputs;
using Xping.Session.Models.Executions;

namespace Xping.Core.Statistics.Baselines;

/// <summary>
/// Pure functions over <see cref="TestBaseline"/> (Spec 025): failure counts and rates, the
/// failure-free streak, durations, and how sure each is. History is untrusted (§9): any baseline gives
/// a finite result; only programming errors throw.
/// </summary>
public static class BaselineStatistics
{
    /// <summary>The statistics of one baseline. Equals <see cref="Combine"/> of that one baseline.</summary>
    /// <param name="baseline">The baseline.</param>
    /// <returns>Its statistics.</returns>
    public static BaselineStats Of(TestBaseline baseline)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        return Combine([baseline]);
    }

    /// <summary>
    /// The statistics of the cases of one parameterized test in one environment and target (§6.1):
    /// counters summed, confidence from the largest case, durations from the slowest case.
    /// </summary>
    /// <param name="cases">The cases; any order.</param>
    /// <returns>Their combined statistics.</returns>
    /// <exception cref="ArgumentException">
    /// The list is empty, holds a null, mixes environment keys or targets, or repeats a test key.
    /// </exception>
    public static BaselineStats Combine(IReadOnlyList<TestBaseline> cases)
    {
        ArgumentNullException.ThrowIfNull(cases);
        if (cases.Count == 0)
            throw new ArgumentException("No baselines to combine.", nameof(cases));
        if (cases.Any(c => c is null))
            throw new ArgumentException("A baseline is null.", nameof(cases));

        TestBaseline first = cases[0];
        if (cases.Any(c => !string.Equals(c.EnvironmentKey, first.EnvironmentKey, StringComparison.Ordinal)
                           || !string.Equals(c.Target, first.Target, StringComparison.Ordinal)))
        {
            throw new ArgumentException("Environments and targets are never combined (Spec 025 §6.2).", nameof(cases));
        }

        CaseStats[] sorted = [.. cases.OrderBy(c => c.TestKey, StringComparer.Ordinal).Select(CaseStats.Of)];
        for (int i = 1; i < sorted.Length; i++)
        {
            if (string.Equals(sorted[i].Key, sorted[i - 1].Key, StringComparison.Ordinal))
                throw new ArgumentException($"Test key '{sorted[i].Key}' appears twice.", nameof(cases));
        }

        long runs = 0, trials = 0, flaky = 0, final = 0;
        long windowRuns = 0, windowTrials = 0, windowFlaky = 0, windowFinal = 0;
        long streak = long.MaxValue;
        DateTimeOffset? lastFailure = null;
        int trailing = 0;
        DurationStats? durations = null;
        foreach (CaseStats c in sorted)
        {
            runs = Math.Max(runs, c.Runs);
            trials += c.Runs;
            flaky += c.FlakyRuns;
            final += c.FinalFailures;
            windowRuns = Math.Max(windowRuns, c.WindowRuns);
            windowTrials += c.WindowRuns;
            windowFlaky += c.WindowFlaky;
            windowFinal += c.WindowFinal;
            streak = Math.Min(streak, c.Streak);
            if (c.LastFailure is { } failure && (lastFailure is null || failure > lastFailure))
                lastFailure = failure;
            trailing = Math.Max(trailing, c.TrailingFinalFailures);
            durations = Slowest(durations, c.Durations);
        }

        return new BaselineStats(
            first.EnvironmentKey,
            first.Target,
            sorted.Length,
            Failures(runs, trials, flaky, final),
            Failures(windowRuns, windowTrials, windowFlaky, windowFinal),
            streak,
            lastFailure,
            trailing,
            durations);
    }

    /// <summary>
    /// Splits baselines per environment key and target (§6.2), sorted by environment key, then target
    /// (null first), ordinal; each group's baselines sorted by test key.
    /// </summary>
    /// <param name="baselines">Baselines, as from <see cref="IBaselineSource.ForDeclaration"/>.</param>
    /// <returns>The groups.</returns>
    public static IReadOnlyList<BaselineGroup> Group(IReadOnlyList<TestBaseline> baselines)
    {
        ArgumentNullException.ThrowIfNull(baselines);
        if (baselines.Any(b => b is null))
            throw new ArgumentException("A baseline is null.", nameof(baselines));

        return
        [
            .. baselines
                .GroupBy(b => (b.EnvironmentKey, b.Target))
                .OrderBy(g => g.Key.EnvironmentKey, StringComparer.Ordinal)
                .ThenBy(g => g.Key.Target is not null)
                .ThenBy(g => g.Key.Target, StringComparer.Ordinal)
                .Select(g => new BaselineGroup(
                    g.Key.EnvironmentKey,
                    g.Key.Target,
                    [.. g.OrderBy(b => b.TestKey, StringComparer.Ordinal)])),
        ];
    }

    /// <summary>
    /// How often <paramref name="signature"/> appears among the window's <c>fail</c> and <c>flaky</c>
    /// samples (§5.4). Signatures match on version, dialect and hash; quality doesn't count.
    /// </summary>
    /// <param name="baseline">The baseline.</param>
    /// <param name="signature">The signature to look for.</param>
    /// <returns>The counts.</returns>
    public static SignatureMatches MatchSignature(TestBaseline baseline, FailureSignature signature)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(signature);

        int failures = 0, withSignature = 0, matches = 0;
        foreach (BaselineSample sample in Samples(baseline))
        {
            if (sample.Outcome is not (RunOutcome.Fail or RunOutcome.Flaky))
                continue;
            failures++;
            if (sample.Signature is not { } s)
                continue;
            withSignature++;
            // Spec 001 §3.8: signatures of different versions or dialects are never compared.
            if (s.Version == signature.Version
                && s.Dialect == signature.Dialect
                && string.Equals(s.Hash, signature.Hash, StringComparison.Ordinal))
            {
                matches++;
            }
        }

        return new SignatureMatches(matches, withSignature, failures);
    }

    // A hostile baseline may carry a null window or null samples; neither is a sample.
    internal static IEnumerable<BaselineSample> Samples(TestBaseline baseline) =>
        (baseline.Window ?? []).Where(s => s is not null);

    // Strictly greater: cases come in key order, so a tie stays with the first key.
    private static DurationStats? Slowest(DurationStats? current, DurationStats? next) =>
        next is not null && (current is null || next.P99Ms > current.P99Ms) ? next : current;

    private static FailureStats Failures(long runs, long trials, long flaky, long final)
    {
        long firstAttempt = flaky + final;
        return new FailureStats(
            runs,
            trials,
            firstAttempt,
            final,
            flaky,
            Estimate(firstAttempt, trials),
            Estimate(final, trials),
            Estimate(flaky, firstAttempt),
            HistoryConfidences.ForRuns(runs));
    }

    private static RateEstimate? Estimate(long events, long trials)
    {
        if (trials <= 0)
            return null;

        double rate = Math.Clamp((double)events / trials, 0, 1);
        // Rounding in the Wilson formula can leave a bound a hair on the wrong side of the rate.
        double low = Math.Min(WilsonInterval.LowerBound(events, (double)trials), rate);
        double high = Math.Max(WilsonInterval.UpperBound(events, (double)trials), rate);
        return new RateEstimate(events, trials, rate, low, high);
    }

    /// <summary>One baseline after §9's clean-up of bad values.</summary>
    private sealed record CaseStats(
        string Key,
        long Runs,
        long FlakyRuns,
        long FinalFailures,
        long WindowRuns,
        long WindowFlaky,
        long WindowFinal,
        long Streak,
        DateTimeOffset? LastFailure,
        int TrailingFinalFailures,
        DurationStats? Durations)
    {
        public static CaseStats Of(TestBaseline baseline)
        {
            BaselineSample[] window = [.. Samples(baseline)];

            int windowFlaky = 0, windowFinal = 0, newestFailure = -1;
            for (int i = 0; i < window.Length; i++)
            {
                if (window[i].Outcome == RunOutcome.Flaky)
                    windowFlaky++;
                else if (window[i].Outcome == RunOutcome.Fail)
                    windowFinal++;
                else
                    continue;
                newestFailure = i;
            }

            int trailing = 0;
            for (int i = window.Length - 1; i >= 0 && window[i].Outcome == RunOutcome.Fail; i--)
                trailing++;

            // The fold keeps lifetime counters at or above the window's; a hostile baseline may not.
            long flaky = Math.Max(Math.Max(0L, baseline.FlakyRuns), windowFlaky);
            long final = Math.Max(Math.Max(0L, baseline.FinalFailures), windowFinal);
            long firstAttempt = flaky + final;
            long runs = Math.Max(Math.Max(Math.Max(0L, baseline.Runs), firstAttempt), window.Length);

            // Every failure comes before the streak, and so does the window's newest failure.
            long streak = Math.Clamp(baseline.RunsSinceLastFailure, 0L, runs - firstAttempt);
            if (newestFailure >= 0)
                streak = Math.Min(streak, window.Length - 1 - newestFailure);

            return new CaseStats(
                baseline.TestKey,
                runs,
                flaky,
                final,
                window.Length,
                windowFlaky,
                windowFinal,
                streak,
                firstAttempt == 0 ? null : baseline.LastFailure,
                trailing,
                DurationsOf(baseline.TestKey, window, runs));
        }

        private static DurationStats? DurationsOf(string key, BaselineSample[] window, long runs)
        {
            // Spec 024 §9.1's selection: a flaky run's duration is its retry's, and a retry can run warm.
            double[] samples =
            [
                .. window
                    .Where(s => s.Outcome == RunOutcome.Pass)
                    .Select(s => s.DurationMs)
                    .OfType<double>()
                    .Where(d => double.IsFinite(d) && d >= 0),
            ];
            if (samples.Length < HistoryConfidences.Floor)
                return null;

            Array.Sort(samples);
            double dispersion = RobustDispersion.Of(samples);
            return new DurationStats(
                samples.Length,
                At(samples, 0.50),
                At(samples, 0.95),
                At(samples, 0.99),
                // A tiny median under a huge spread overflows.
                double.IsFinite(dispersion) ? dispersion : 0,
                key,
                window.Length,
                runs);
        }

        // Interpolation between two finite non-negative values stays finite in theory; the clamp keeps
        // rounding next to double.MaxValue from tipping it over.
        private static double At(double[] sorted, double quantile)
        {
            double value = Quantile.Interpolated(sorted, quantile);
            return double.IsFinite(value) ? Math.Min(value, sorted[^1]) : sorted[^1];
        }
    }
}
