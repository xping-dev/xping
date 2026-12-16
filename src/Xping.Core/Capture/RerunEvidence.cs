// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rerun;
using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Core.Capture;

/// <summary>Turns one re-run attempt's results into evidence for the selected tests (Spec 080 §4.6). Pure.</summary>
public static class RerunEvidence
{
    /// <summary>Reads one attempt.</summary>
    /// <param name="selected">The selected tests.</param>
    /// <param name="invocations">The attempt's invocations, in plan order, with what each read.</param>
    /// <param name="highest">
    /// Each selected test's highest attempt number so far (first run, then earlier attempts); updated
    /// with the numbers this attempt gives.
    /// </param>
    /// <returns>The executions per selected test, and why the others have none.</returns>
    public static AttemptEvidence Of(
        IReadOnlyList<FailedTest> selected, IReadOnlyList<InvocationResult> invocations, IDictionary<FailedTest, int> highest)
    {
        ArgumentNullException.ThrowIfNull(selected);
        ArgumentNullException.ThrowIfNull(invocations);
        ArgumentNullException.ThrowIfNull(highest);

        List<TestEvidence> found = [];
        List<(FailedTest Test, CaptureNotReRunReason Reason)> missing = [];
        bool partial = invocations.Any(i => i.State is CaptureInvocationState.TimedOut or CaptureInvocationState.Cancelled);
        foreach (FailedTest test in selected)
        {
            InvocationResult[] covering = [.. invocations.Where(i => i.Invocation.Keys.Contains(test.Key, StringComparer.Ordinal))];
            (InvocationResult From, List<(TestSession Session, TestExecution Execution)> Matches)? hit = null;
            bool ambiguous = false;
            foreach (InvocationResult invocation in covering.Where(i => i.State == CaptureInvocationState.Ran))
            {
                List<(TestSession Session, TestExecution Execution)> matches =
                [
                    .. invocation.Sessions.SelectMany(s => s.Executions.Select(e => (Session: s, Execution: e))).Where(m => Matches(test, m.Execution)),
                ];
                if (matches.Count == 0)
                    continue;

                // Two targets or assemblies for one test: never a guess.
                ambiguous = matches.Select(m => (m.Execution.Target, Assembly: m.Execution.Identity.Assembly?.ToUpperInvariant())).Distinct().Count() > 1;
                hit = (invocation, matches);
                break;
            }

            if (ambiguous)
            {
                missing.Add((test, CaptureNotReRunReason.Ambiguous));
                continue;
            }

            if (hit is not { } match)
            {
                missing.Add((test, Reason(covering)));
                continue;
            }

            partial |= match.Matches.Any(m => m.Session.State == TestSessionState.Partial);
            int number = highest.TryGetValue(test, out int n) ? n : test.HighestNumber;
            List<TestExecution> executions = [];
            foreach ((TestSession _, TestExecution execution) in match.Matches
                .Select((m, index) => (m, index))
                .OrderBy(x => x.m.Execution.Attempt.Origin)
                .ThenBy(x => x.m.Execution.Attempt.Number)
                .ThenBy(x => x.index)
                .Select(x => x.m))
            {
                executions.Add(Rewrite(test, execution, ++number));
            }

            highest[test] = number;
            found.Add(new TestEvidence(test, executions));
        }

        return new AttemptEvidence(found, missing, partial);
    }

    // §4.6: the key; the target when the test has one; the assembly when both have one.
    private static bool Matches(FailedTest test, TestExecution execution) =>
        string.Equals(execution.Identity.Key, test.Key, StringComparison.Ordinal)
        && (test.Target is null || string.Equals(execution.Target, test.Target, StringComparison.Ordinal))
        && (test.Assembly is null || execution.Identity.Assembly is null
            || string.Equals(execution.Identity.Assembly, test.Assembly, StringComparison.OrdinalIgnoreCase));

    // The first invocation covering the test that didn't run says why; else it ran and missed it.
    private static CaptureNotReRunReason Reason(IEnumerable<InvocationResult> covering) =>
        covering.FirstOrDefault(i => i.State != CaptureInvocationState.Ran)?.State switch
        {
            CaptureInvocationState.TimedOut => CaptureNotReRunReason.TimeCap,
            CaptureInvocationState.Cancelled => CaptureNotReRunReason.Cancelled,
            CaptureInvocationState.NotCmdSafe => CaptureNotReRunReason.NotCmdSafe,
            CaptureInvocationState.NotStarted => CaptureNotReRunReason.NotStarted,
            _ => CaptureNotReRunReason.NoResult,
        };

    // The first run's identity and target, so Spec 023 groups the re-run with it; the rest from the re-run.
    private static TestExecution Rewrite(FailedTest test, TestExecution rerun, int number) => new()
    {
        Identity = test.Failure.Identity,
        Target = test.Failure.Target,
        Attempt = new Attempt { Number = number, Origin = AttemptOrigin.XpingRerun },
        Outcome = rerun.Outcome,
        Duration = rerun.Duration,
        StartedAt = rerun.StartedAt,
        TimeoutBudget = rerun.TimeoutBudget,
        Failure = rerun.Failure,
    };
}

/// <summary>One re-run invocation and what it gave.</summary>
/// <param name="Invocation">The planned invocation.</param>
/// <param name="State">What happened to it.</param>
/// <param name="Sessions">The sessions read from its results; empty unless it ran.</param>
public sealed record InvocationResult(RerunInvocation Invocation, CaptureInvocationState State, IReadOnlyList<TestSession> Sessions);

/// <summary>One selected test's executions in one attempt.</summary>
/// <param name="Test">The test.</param>
/// <param name="Executions">Its re-run executions, rewritten (§4.6), in attempt order.</param>
public sealed record TestEvidence(FailedTest Test, IReadOnlyList<TestExecution> Executions);

/// <summary>What one re-run attempt gave.</summary>
/// <param name="Found">The selected tests with executions, in selection order.</param>
/// <param name="Missing">The selected tests without one, with the reason.</param>
/// <param name="Partial">Whether an invocation was cut, or a session read was partial.</param>
public sealed record AttemptEvidence(
    IReadOnlyList<TestEvidence> Found,
    IReadOnlyList<(FailedTest Test, CaptureNotReRunReason Reason)> Missing,
    bool Partial);
