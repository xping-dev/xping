// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models.Executions;

namespace Xping.Core.Rules.Inputs;

/// <summary>
/// Execution history from the default branch (Spec 004 §7.4, owners Specs 006 and 025). History is
/// stored under execution keys; use <see cref="DeclarationKeys"/> to reach it from a facts test.
/// </summary>
public interface IBaselineSource
{
    /// <summary>
    /// The branch the history was recorded on, for messages ("flaky on main"). Input like any other:
    /// rules put it in text with <c>FindingText.Name</c>.
    /// </summary>
    string Branch { get; }

    /// <summary>The baseline of one execution key in one environment and target.</summary>
    /// <param name="testKey">An execution key.</param>
    /// <param name="environmentKey">The environment key.</param>
    /// <param name="target">The execution's target; null when it has none.</param>
    /// <returns>The baseline, or null when the test has no history there.</returns>
    TestBaseline? Find(string testKey, string environmentKey, string? target);

    /// <summary>
    /// Every baseline, in every environment and target, whose key's declaration key
    /// (<c>IdentityKeys.DeclarationKey</c>) is one of <paramref name="declarationKeys"/>.
    /// </summary>
    /// <param name="declarationKeys">Declaration keys, as from <see cref="DeclarationKeys.Of"/>.</param>
    /// <returns>The baselines, ordered by key, environment key, then target (null first), ordinal.</returns>
    IReadOnlyList<TestBaseline> ForDeclaration(IReadOnlyList<string> declarationKeys);
}

/// <summary>
/// One test's lifetime counters and recent window in one environment and target (Spec 004 §7.4).
/// Derived numbers are Spec 025's pure functions over it.
/// </summary>
/// <param name="TestKey">The execution key.</param>
/// <param name="EnvironmentKey">The environment key.</param>
/// <param name="Target">The target; null when the executions had none.</param>
/// <param name="Runs">Runs recorded.</param>
/// <param name="FlakyRuns">Runs that failed and then passed on a re-run.</param>
/// <param name="FinalFailures">Runs that ended failed.</param>
/// <param name="RunsSinceLastFailure">Runs after the last fail or flaky run, or all runs when there was none.</param>
/// <param name="FirstSeen">When the test was first recorded.</param>
/// <param name="LastFailure">When it last failed or was flaky; null when it never did.</param>
/// <param name="Window">The most recent runs, oldest first.</param>
public sealed record TestBaseline(
    string TestKey,
    string EnvironmentKey,
    string? Target,
    int Runs,
    int FlakyRuns,
    int FinalFailures,
    int RunsSinceLastFailure,
    DateTimeOffset FirstSeen,
    DateTimeOffset? LastFailure,
    IReadOnlyList<BaselineSample> Window);

/// <summary>One run in a baseline's window (Spec 004 §7.4).</summary>
/// <param name="Outcome">How the run ended.</param>
/// <param name="DurationMs">The last attempt's duration in milliseconds; null for <see cref="RunOutcome.Fail"/> or when unknown.</param>
/// <param name="Attempts">Attempts made.</param>
/// <param name="Signature">The first failing attempt's signature; null for a pass or when none was written.</param>
public sealed record BaselineSample(RunOutcome Outcome, double? DurationMs, int Attempts, FailureSignature? Signature);

/// <summary>How a run in a baseline ended.</summary>
public enum RunOutcome
{
    /// <summary>Passed on the first attempt.</summary>
    Pass,

    /// <summary>Ended failed.</summary>
    Fail,

    /// <summary>Failed, then passed on a re-run.</summary>
    Flaky,
}
