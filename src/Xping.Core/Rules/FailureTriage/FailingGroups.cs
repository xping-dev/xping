// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.Inputs;
using Xping.Session.Models.Executions;

namespace Xping.Core.Rules.FailureTriage;

/// <summary>Spec 023's outcome classes, as XP005 reads them (Spec 032 §2).</summary>
internal enum OutcomeClass
{
    /// <summary><c>passed</c>.</summary>
    Passed,

    /// <summary><c>failed</c> and <c>timeout</c>.</summary>
    Failed,

    /// <summary>Anything else: skipped, not executed, inconclusive. Ignored everywhere.</summary>
    None,
}

/// <summary>One failing test of a group (Spec 032 §4.1).</summary>
/// <param name="Test">The test.</param>
/// <param name="FailureIndex">The index in <see cref="AssembledTest.Attempts"/> of its first failing step attempt in R.</param>
/// <param name="IndistinctInR">Whether any of its attempts in R is <see cref="AssembledAttempt.Indistinct"/>.</param>
internal sealed record FailingTest(AssembledTest Test, int FailureIndex, bool IndistinctInR)
{
    /// <summary>The failure attempt: the first failing step attempt in R.</summary>
    public AssembledAttempt FailureAttempt => Test.Attempts[FailureIndex];
}

/// <summary>
/// A group of one environment (Spec 032 §2): the tests with one key and target, with at least one
/// failing.
/// </summary>
/// <param name="Environment">The environment the group is in.</param>
/// <param name="Tests">Every test of the group, in <see cref="EnvironmentRun.Tests"/> order.</param>
/// <param name="Failing">The failing tests, in the same order. Never empty.</param>
/// <param name="RunAttempt">R: the newest run attempt among the group's attempts; null when none has one.</param>
/// <param name="Indistinct">Whether the group is indistinct (§4.2).</param>
internal sealed record FailingGroup(
    EnvironmentRun Environment,
    IReadOnlyList<AssembledTest> Tests,
    IReadOnlyList<FailingTest> Failing,
    int? RunAttempt,
    bool Indistinct)
{
    /// <summary>The failing test: the first one in <see cref="Tests"/> order.</summary>
    public FailingTest First => Failing[0];

    /// <summary>The group's key.</summary>
    public string Key => First.Test.Key;

    /// <summary>The group's target; null when it has none.</summary>
    public string? Target => First.Test.Target;

    /// <summary>Two or more tests, not indistinct: re-runs are read, history isn't (§4.2).</summary>
    public bool Shared => !Indistinct && Tests.Count > 1;
}

/// <summary>Which groups of a run fail (Spec 032 §4).</summary>
internal static class FailingGroups
{
    /// <summary>The failing groups: environments in order, groups in <c>Tests</c> order.</summary>
    /// <param name="run">The assembled run.</param>
    /// <param name="cancellationToken">The run's token.</param>
    /// <returns>The failing groups.</returns>
    public static IEnumerable<FailingGroup> Of(TestRun run, CancellationToken cancellationToken)
    {
        foreach (EnvironmentRun environment in run.Environments)
        {
            // Tests are ordered by key, then target: a group's tests are next to each other.
            foreach (IGrouping<(string Key, string? Target), AssembledTest> group in environment.Tests.GroupBy(t => (t.Key, t.Target)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                AssembledTest[] tests = [.. group];

                // Max ignores nulls: an absent run attempt counts lowest (Spec 023 §5.6).
                int? r = tests.SelectMany(t => t.Attempts).Max(a => a.RunAttempt);
                FailingTest[] failing = [.. tests.Select(t => Failure(t, r)).OfType<FailingTest>()];
                if (failing.Length == 0)
                    continue;

                bool indistinct = failing.Length > 1 || failing[0].IndistinctInR;
                yield return new FailingGroup(environment, tests, failing, r, indistinct);
            }
        }
    }

    /// <summary>The outcome class of an outcome.</summary>
    /// <param name="outcome">The outcome.</param>
    /// <returns>Its class.</returns>
    public static OutcomeClass Class(TestOutcome outcome) => outcome switch
    {
        TestOutcome.Passed => OutcomeClass.Passed,
        TestOutcome.Failed or TestOutcome.Timeout => OutcomeClass.Failed,
        _ => OutcomeClass.None,
    };

    /// <summary>An attempt the test step itself ran: <c>initial</c> or <c>frameworkRetry</c>.</summary>
    /// <param name="attempt">The attempt.</param>
    /// <returns>Whether it is a step origin.</returns>
    public static bool IsStepOrigin(AssembledAttempt attempt) =>
        attempt.Execution.Attempt.Origin is AttemptOrigin.Initial or AttemptOrigin.FrameworkRetry;

    // §4.1: fails when its last step attempt in R failed; with an indistinct attempt in R, when any did.
    private static FailingTest? Failure(AssembledTest test, int? r)
    {
        int? failure = null;
        int? last = null;
        bool anyFailed = false;
        bool indistinct = false;
        for (int i = 0; i < test.Attempts.Count; i++)
        {
            AssembledAttempt attempt = test.Attempts[i];
            if (attempt.RunAttempt != r)
                continue;
            indistinct |= attempt.Indistinct || attempt.SharedKey;

            OutcomeClass outcome = Class(attempt.Execution.Outcome);
            if (!IsStepOrigin(attempt) || outcome == OutcomeClass.None)
                continue;

            last = i;
            if (outcome == OutcomeClass.Failed)
            {
                anyFailed = true;
                failure ??= i;
            }
        }

        if (failure is null || last is null)
            return null;

        bool fails = indistinct ? anyFailed : Class(test.Attempts[last.Value].Execution.Outcome) == OutcomeClass.Failed;
        return fails ? new FailingTest(test, failure.Value, indistinct) : null;
    }
}
