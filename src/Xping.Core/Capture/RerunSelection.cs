// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rerun;
using Xping.Core.Rules.Inputs;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;

namespace Xping.Core.Capture;

/// <summary>
/// Which failed tests <c>capture</c> re-runs (Spec 080 §4.4). Pure: it reads the first run and asks
/// Spec 081's planner, nothing else.
/// </summary>
public static class RerunSelection
{
    /// <summary>The tests that failed in the first run, per environment, by Spec 032 §4.1.</summary>
    /// <param name="run">The first run, assembled.</param>
    /// <returns>Each failed test, environments in order, tests in <c>Tests</c> order.</returns>
    public static IReadOnlyList<FailedTest> FailedTests(TestRun run)
    {
        ArgumentNullException.ThrowIfNull(run);
        List<FailedTest> failed = [];
        foreach (EnvironmentRun environment in run.Environments)
        {
            foreach (AssembledTest test in environment.Tests)
            {
                if (Failure(test) is not { } failure)
                    continue;

                // A key that stands for several tests can't be re-run as one (Spec 023 §5.5).
                bool indistinct = failure.Execution.Identity.Indistinct == true
                    || test.Attempts.Any(a => a.Indistinct || a.SharedKey);
                failed.Add(new FailedTest(
                    environment.Key,
                    failure.Session.Environment,
                    test.Key,
                    test.Target,
                    test.Assembly,
                    failure.Execution,
                    test.Attempts.Max(a => a.Execution.Attempt.Number),
                    indistinct));
            }
        }

        return failed;
    }

    /// <summary>
    /// One <see cref="RerunTest"/> per key (Spec 081 dedupes by key), indistinct when any of the
    /// key's failed tests is.
    /// </summary>
    /// <param name="tests">The failed tests.</param>
    /// <returns>The tests to plan, in key order.</returns>
    public static IReadOnlyList<RerunTest> RerunTests(IEnumerable<FailedTest> tests) =>
    [
        .. tests
            .GroupBy(t => t.Key, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => RerunTest.From(g.First().Failure) with { Indistinct = g.Any(t => t.Indistinct) }),
    ];

    /// <summary>
    /// Applies <c>--max-tests</c> to the tests the planner can re-run (§4.4): plans once with every
    /// failed test, drops the keys it skipped, takes the rest in ordinal order up to the cap.
    /// </summary>
    /// <param name="failed">The failed tests.</param>
    /// <param name="plan">Spec 081's planner over a request with the given tests.</param>
    /// <param name="maxTests">The cap; 0 means none is re-run.</param>
    /// <returns>The choice.</returns>
    public static CaptureChoice Choose(IReadOnlyList<FailedTest> failed, Func<IReadOnlyList<RerunTest>, RerunPlan> plan, int maxTests)
    {
        ArgumentNullException.ThrowIfNull(failed);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentOutOfRangeException.ThrowIfNegative(maxTests);

        RerunPlan all = plan(RerunTests(failed));
        if (all.Unavailable is not null)
            return new CaptureChoice(all, [], all.Skipped, []);

        HashSet<string> skipped = new(all.Skipped.Select(s => s.Key), StringComparer.Ordinal);
        string[] runnable = [.. failed.Select(t => t.Key).Where(k => !skipped.Contains(k)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        HashSet<string> chosen = new(runnable.Take(maxTests), StringComparer.Ordinal);
        string[] capped = [.. runnable.Skip(maxTests)];
        FailedTest[] selected = [.. failed.Where(t => chosen.Contains(t.Key))];
        return new CaptureChoice(all, selected, all.Skipped, capped);
    }

    // Spec 032 §4.1: the last step attempt failed; with an indistinct attempt, any did. The failure
    // attempt is the first failing step attempt.
    private static AssembledAttempt? Failure(AssembledTest test)
    {
        bool indistinct = test.Attempts.Any(a => a.Indistinct || a.SharedKey);
        AssembledAttempt? first = null;
        AssembledAttempt? last = null;
        foreach (AssembledAttempt attempt in test.Attempts)
        {
            if (attempt.Execution.Attempt.Origin is not (AttemptOrigin.Initial or AttemptOrigin.FrameworkRetry)
                || Class(attempt.Execution.Outcome) is not { } failed)
            {
                continue;
            }

            last = attempt;
            if (failed)
                first ??= attempt;
        }

        return indistinct ? first : last is not null && Class(last.Execution.Outcome) == true ? first : null;
    }

    // True: failed; false: passed; null: no outcome that counts.
    private static bool? Class(TestOutcome outcome) => outcome switch
    {
        TestOutcome.Failed or TestOutcome.Timeout => true,
        TestOutcome.Passed => false,
        _ => null,
    };
}

/// <summary>A test that failed in the first run (Spec 080 §4.4): one environment, key, target and assembly.</summary>
/// <param name="EnvironmentKey">The environment's key; <c>""</c> without one.</param>
/// <param name="Environment">The first-run session's environment the failure came from.</param>
/// <param name="Key">The identity key.</param>
/// <param name="Target">The target; null when it has none.</param>
/// <param name="Assembly">The assembly; null when it has none.</param>
/// <param name="Failure">The failure attempt's execution.</param>
/// <param name="HighestNumber">The highest producer attempt number the test has in the first run.</param>
/// <param name="Indistinct">Whether the key may stand for several tests.</param>
public sealed record FailedTest(
    string EnvironmentKey,
    SessionEnvironment? Environment,
    string Key,
    string? Target,
    string? Assembly,
    TestExecution Failure,
    int HighestNumber,
    bool Indistinct);

/// <summary>What <c>capture</c> re-runs (Spec 080 §4.4).</summary>
/// <param name="Plan">The plan over every failed test: its runner, and why nothing can be re-run.</param>
/// <param name="Selected">The failed tests whose keys are re-run, in input order.</param>
/// <param name="Skipped">The keys Spec 081 can't re-run (XPD049).</param>
/// <param name="Capped">The runnable keys past <c>--max-tests</c>, in ordinal order.</param>
public sealed record CaptureChoice(
    RerunPlan Plan,
    IReadOnlyList<FailedTest> Selected,
    IReadOnlyList<RerunSkip> Skipped,
    IReadOnlyList<string> Capped)
{
    /// <summary>The selected keys, in ordinal order.</summary>
    public IReadOnlyList<string> SelectedKeys { get; } =
        [.. Selected.Select(t => t.Key).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
}
