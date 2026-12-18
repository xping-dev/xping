// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.Inputs;
using Xping.Session.Models.Executions;

namespace Xping.Core.Rules.FailureTriage;

/// <summary>
/// Where a verdict's evidence came from (Spec 032 §5, §8). The re-run sources come first, in
/// strength order.
/// </summary>
internal enum TriageSource
{
    /// <summary><c>xping capture</c> re-ran it alone.</summary>
    Capture,

    /// <summary>Another CI run attempt of this commit.</summary>
    CiRerun,

    /// <summary>Another <c>initial</c> run in this job's run attempt.</summary>
    JobRerun,

    /// <summary>A test framework retry.</summary>
    FrameworkRetry,

    /// <summary>A retry the Xping SDK recorded.</summary>
    SdkRetry,

    /// <summary>History on the default branch.</summary>
    History,

    /// <summary>No source.</summary>
    None,
}

/// <summary>The re-runs of one source (Spec 032 §5).</summary>
/// <param name="Source">The source.</param>
/// <param name="Attempts">Its re-runs.</param>
/// <param name="Passed">How many passed.</param>
/// <param name="Failed">How many failed.</param>
/// <param name="SameFailure">How many failed the same way as the failure attempt.</param>
/// <param name="RunAttempts">The distinct run attempts read, ascending, null first.</param>
internal sealed record SourceReruns(
    TriageSource Source,
    int Attempts,
    int Passed,
    int Failed,
    int SameFailure,
    IReadOnlyList<int?> RunAttempts);

/// <summary>A failing test's re-runs on this commit (Spec 032 §5).</summary>
/// <param name="Sources">One entry per source with re-runs, in strength order.</param>
/// <param name="NotCaptured">No <c>capture</c> re-run of the test, though its environment has some.</param>
internal sealed record Reruns(IReadOnlyList<SourceReruns> Sources, bool NotCaptured)
{
    /// <summary>
    /// The decisive source of a pass in order; null when none. A mixed <c>capture</c> result counts,
    /// with <c>capture</c> decisive.
    /// </summary>
    public TriageSource? PassedInOrder
    {
        get
        {
            foreach (SourceReruns source in Sources)
            {
                if (source.Source == TriageSource.Capture ? source.Passed > 0 && source.Failed > 0 : source.Passed > 0)
                    return source.Source;
            }

            return null;
        }
    }

    /// <summary><c>capture</c> re-runs passed, none failed, and nothing passed in order.</summary>
    public bool PassedAlone =>
        PassedInOrder is null
        && Sources.Any(s => s.Source == TriageSource.Capture && s.Passed > 0 && s.Failed == 0);

    /// <summary>The decisive source when every re-run failed; null when one passed or there was none.</summary>
    public TriageSource? FailedEveryRerun =>
        Sources.Count > 0 && Sources.All(s => s.Passed == 0) ? Sources[0].Source : null;

    /// <summary>Every re-run, all sources.</summary>
    public int Attempts => Sources.Sum(s => s.Attempts);

    /// <summary>Whether every failed re-run failed the same way as the failure attempt.</summary>
    public bool AllSameFailure => Sources.All(s => s.SameFailure == s.Failed);
}

/// <summary>Reads a failing test's re-runs (Spec 032 §5).</summary>
internal static class RerunEvidence
{
    private const string SdkProducerPrefix = "xping-sdk-";

    /// <summary>The re-runs of a group's failing test. Call only for a group that isn't indistinct.</summary>
    /// <param name="group">The group.</param>
    /// <returns>Its re-runs.</returns>
    public static Reruns Of(FailingGroup group)
    {
        FailingTest failing = group.First;
        TestExecution failure = failing.FailureAttempt.Execution;
        var counters = new SortedDictionary<TriageSource, Counter>();
        for (int i = 0; i < failing.Test.Attempts.Count; i++)
        {
            AssembledAttempt attempt = failing.Test.Attempts[i];
            OutcomeClass outcome = FailingGroups.Class(attempt.Execution.Outcome);

            // A collided attempt may be another test's: never a re-run (Spec 023 §5.5).
            if (i == failing.FailureIndex || attempt.Indistinct || attempt.SharedKey || outcome == OutcomeClass.None)
                continue;

            TriageSource source = SourceOf(attempt, group.RunAttempt);
            if (!counters.TryGetValue(source, out Counter? counter))
                counters[source] = counter = new Counter();

            counter.RunAttempts.Add(attempt.RunAttempt);
            if (outcome == OutcomeClass.Passed)
            {
                counter.Passed++;
            }
            else
            {
                counter.Failed++;
                if (SameFailure(failure, attempt.Execution))
                    counter.SameFailure++;
            }
        }

        bool notCaptured = !counters.ContainsKey(TriageSource.Capture)
            && group.Environment.Tests.Any(t => t.Attempts.Any(a => a.Execution.Attempt.Origin == AttemptOrigin.XpingRerun));
        return new Reruns(
            [
                .. counters.Select(pair => new SourceReruns(
                    pair.Key,
                    pair.Value.Passed + pair.Value.Failed,
                    pair.Value.Passed,
                    pair.Value.Failed,
                    pair.Value.SameFailure,
                    [.. pair.Value.RunAttempts.Order()])),
            ],
            notCaptured);
    }

    /// <summary>
    /// Whether two failures are the same failure (Spec 032 §2): equal signature version, dialect and
    /// hash; or, both unsigned, equal outcomes.
    /// </summary>
    /// <param name="a">One failing execution.</param>
    /// <param name="b">The other.</param>
    /// <returns>Whether they failed the same way.</returns>
    public static bool SameFailure(TestExecution a, TestExecution b)
    {
        FailureSignature? x = a.Failure?.Signature;
        FailureSignature? y = b.Failure?.Signature;
        if (x is null && y is null)
            return a.Outcome == b.Outcome;
        return x is not null && y is not null
            && x.Version == y.Version
            && x.Dialect == y.Dialect
            && string.Equals(x.Hash, y.Hash, StringComparison.Ordinal);
    }

    private static TriageSource SourceOf(AssembledAttempt attempt, int? r)
    {
        AttemptOrigin origin = attempt.Execution.Attempt.Origin;
        if (origin == AttemptOrigin.XpingRerun)
            return TriageSource.Capture;
        if (attempt.RunAttempt != r)
            return TriageSource.CiRerun;
        if (origin == AttemptOrigin.Initial)
            return TriageSource.JobRerun;
        return attempt.Session.Producer.Name.StartsWith(SdkProducerPrefix, StringComparison.Ordinal)
            ? TriageSource.SdkRetry
            : TriageSource.FrameworkRetry;
    }

    private sealed class Counter
    {
        public int Passed { get; set; }

        public int Failed { get; set; }

        public int SameFailure { get; set; }

        public HashSet<int?> RunAttempts { get; } = [];
    }
}
