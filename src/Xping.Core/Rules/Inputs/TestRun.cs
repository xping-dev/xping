// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Core.Rules.Inputs;

/// <summary>
/// The assembled test results of this run (Spec 023 §3): its sessions, read once each, and one
/// logical run per environment. Built by <c>RunAssembler</c>.
/// </summary>
/// <param name="Sessions">Every distinct session, in run order (Spec 023 §5.1).</param>
/// <param name="Environments">One run per environment key, ordered by key, ordinal.</param>
public sealed record TestRun(IReadOnlyList<TestSession> Sessions, IReadOnlyList<EnvironmentRun> Environments)
{
    /// <summary>A run with no sessions.</summary>
    public static TestRun Empty { get; } = new([], []);
}

/// <summary>The sessions and tests of one environment key (Spec 023 §5.2).</summary>
/// <param name="Key">The sessions' <c>environment.key</c>, as stored; <c>""</c> for sessions without an environment.</param>
/// <param name="Sessions">The environment's sessions, in run order.</param>
/// <param name="Tests">Its tests, ordered by key, target and assembly, ordinal, absent first.</param>
/// <param name="Partial">Whether any of its sessions stopped early (Spec 023 §5.7).</param>
public sealed record EnvironmentRun(
    string Key,
    IReadOnlyList<TestSession> Sessions,
    IReadOnlyList<AssembledTest> Tests,
    bool Partial);

/// <summary>
/// One test of an environment: all its executions with one identity key, target and assembly
/// (Spec 023 §2), duplicates removed.
/// </summary>
/// <param name="Key">The identity key, as stored.</param>
/// <param name="Target">The build target; null when the producer recorded none.</param>
/// <param name="Assembly">The assembly, as the first attempt spells it; null when absent.</param>
/// <param name="Attempts">The attempts, in order (Spec 023 §5.6). Never empty. Read them in this order.</param>
public sealed record AssembledTest(
    string Key,
    string? Target,
    string? Assembly,
    IReadOnlyList<AssembledAttempt> Attempts);

/// <summary>One attempt of an <see cref="AssembledTest"/>.</summary>
/// <param name="Session">The session that reported it.</param>
/// <param name="Execution">The execution, unchanged.</param>
/// <param name="Number">
/// The attempt's position among the test's attempts of its run attempt, from 1 (Spec 023 §5.6). The
/// producer's own number stays in <see cref="TestExecution.Attempt"/>.
/// </param>
/// <param name="Indistinct">
/// Whether the attempt may belong to another test or job (Spec 023 §5.5). Set on every attempt of the
/// test in the same run attempt when any of them is in a collision or has <c>identity.indistinct</c>.
/// Never read such attempts as retries of one test.
/// </param>
/// <param name="SharedKey">
/// Whether one session holds several executions of the test in one attempt slot: cases its producer
/// demoted to the method's key (Spec 002 §7 step 3). Set on every attempt of the test in the same run
/// attempt. History keeps them, as one method-level history; rules and re-runs can't tell which case
/// an attempt ran, so they treat it as <see cref="Indistinct"/> (Spec 023 §5.5).
/// </param>
public sealed record AssembledAttempt(TestSession Session, TestExecution Execution, int Number, bool Indistinct, bool SharedKey)
{
    /// <summary>The CI run attempt of the attempt's session; null when it has none.</summary>
    public int? RunAttempt => Session.Run?.RunAttempt;
}
