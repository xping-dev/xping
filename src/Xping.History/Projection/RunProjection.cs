// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Config;
using Xping.Core.Rules.Inputs;
using Xping.History.Model;
using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;

namespace Xping.History.Projection;

/// <summary>
/// Projects one job's sessions into run files (Spec 006 §5): only keys, numbers and signatures,
/// never text a test or a machine produced, except the opt-in redacted excerpt.
/// </summary>
public static class RunProjection
{
    // The schema's bound (Spec 006 §2): a longer duration can't be written, so it reads as unknown.
    private const decimal MaxDurationMs = 1e14m;

    /// <summary>Projects one job's sessions, after run assembly (Spec 023).</summary>
    /// <param name="sessions">The job's sessions.</param>
    /// <param name="options">The job fields and settings.</param>
    /// <returns>One run file per environment key, or a refusal. Never throws for bad session content.</returns>
    public static RunProjectionResult Project(IReadOnlyList<TestSession> sessions, RunProjectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(options);

        // The first session with a run block speaks for the job: Spec 008 stamps the same one on each.
        RunContext? context = sessions.Select(s => s.Run).FirstOrDefault(r => r is not null);
        if (context is null || string.IsNullOrWhiteSpace(context.RunId))
            return RunProjectionResult.Refused(RunProjectionRefusal.NoRunId);

        if (!RunFileNames.IsValidCommitSha(context.CommitSha))
            return RunProjectionResult.Refused(RunProjectionRefusal.InvalidCommitSha);

        if (string.IsNullOrWhiteSpace(options.Job.JobAttempt))
            return RunProjectionResult.Refused(RunProjectionRefusal.InvalidJobAttempt);

        // Never the clock: the start time decides the run's order (§7.1).
        DateTimeOffset? startedAt = options.Job.JobStartedAt
            ?? options.Job.RunStartedAt
            ?? sessions.Where(s => s.StartedAt is not null).Select(s => (DateTimeOffset?)Utc(s.StartedAt!.Value)).Min();
        if (startedAt is not { } start)
            return RunProjectionResult.Refused(RunProjectionRefusal.NoStartTime);

        var info = new RunInfo
        {
            Provider = context.Provider,
            Repository = context.Repository,
            RunId = context.RunId,
            RunAttempt = context.RunAttempt,
            JobAttempt = options.Job.JobAttempt,
            CommitSha = context.CommitSha!,
            Branch = context.Branch,
            StartedAt = start.ToUniversalTime(),
            RecordedAt = options.RecordedAt.ToUniversalTime(),
        };

        var stored = new HashSet<RunAlias>(options.StoredAliases);
        RunFile[] files = sessions
            .GroupBy(s => s.Environment?.Key ?? SessionEnvironment.DefaultKey, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => File(g.Key, [.. g], info, options, stored))
            .ToArray();

        return RunProjectionResult.Projected(files);
    }

    private static RunFile File(
        string environmentKey,
        IReadOnlyList<TestSession> sessions,
        RunInfo info,
        RunProjectionOptions options,
        HashSet<RunAlias> storedAliases)
    {
        SessionEnvironment environment = sessions.Select(s => s.Environment).FirstOrDefault(e => e is not null)
            ?? new SessionEnvironment { Key = environmentKey, KeySource = EnvironmentKeySource.Auto };

        // Indistinct executions share a key two tests use, so neither may record under it (Spec 002 §7).
        TestExecution[] executions = sessions
            .SelectMany(s => s.Executions)
            .Where(e => e.Identity.Indistinct != true)
            .ToArray();

        var tests = new List<RunTest>();
        var aliases = new HashSet<RunAlias>();
        foreach (IGrouping<(string Key, string? Target), TestExecution> group in executions.GroupBy(e => (e.Identity.Key, e.Target)))
        {
            TestExecution[] counted = Counted(group);
            if (counted.Length == 0)
                continue;

            tests.Add(Test(group.Key.Key, group.Key.Target, counted, options.FailureMessages));
            foreach (TestExecution execution in counted)
            {
                if (IdentityAliases.Of(execution.Identity) is ({ } from, { } to)
                    && new RunAlias(from, to) is var alias
                    && !storedAliases.Contains(alias))
                {
                    aliases.Add(alias);
                }
            }
        }

        return new RunFile
        {
            Producer = options.Producer,
            Run = info,
            Backfilled = options.Backfilled,
            Environment = WithoutRunnerName(environment),
            Aliases = [.. aliases.OrderBy(a => a.From, StringComparer.Ordinal).ThenBy(a => a.To, StringComparer.Ordinal)],
            Tests = [.. tests.OrderBy(t => t.Key, StringComparer.Ordinal).ThenBy(t => t.Target, StringComparer.Ordinal)],
        };
    }

    // Counted attempts by origin then number; a duplicate Spec 023 left keeps the first in input order.
    private static TestExecution[] Counted(IEnumerable<TestExecution> group) => group
        .Where(e => AttemptOutcomeOf(e.Outcome) is not null)
        .OrderBy(e => e.Attempt.Origin)
        .ThenBy(e => e.Attempt.Number)
        .DistinctBy(e => (e.Attempt.Origin, e.Attempt.Number))
        .ToArray();

    private static RunTest Test(string key, string? target, TestExecution[] counted, FailureMessages failureMessages)
    {
        RunAttempt[] attempts = counted.Select(e => Attempt(e, failureMessages)).ToArray();
        RunAttempt last = attempts[^1];

        RunOutcome outcome = last.Outcome != AttemptOutcome.Pass ? RunOutcome.Fail
            : attempts.Any(a => a.Outcome != AttemptOutcome.Pass) ? RunOutcome.Flaky
            : RunOutcome.Pass;

        bool once = attempts is [{ Number: 1, Origin: AttemptOrigin.Initial, Outcome: AttemptOutcome.Pass }];

        return new RunTest
        {
            Key = key,
            Target = target,
            Outcome = outcome,

            // Duration baselines use passing attempts only (Spec 025).
            DurationMs = outcome == RunOutcome.Fail ? null : last.DurationMs,
            TimeoutBudget = counted[^1].TimeoutBudget,
            Attempts = once ? [] : attempts,
        };
    }

    private static RunAttempt Attempt(TestExecution execution, FailureMessages failureMessages)
    {
        AttemptOutcome outcome = AttemptOutcomeOf(execution.Outcome)!.Value;
        return new RunAttempt
        {
            Number = execution.Attempt.Number,
            Origin = execution.Attempt.Origin,
            Outcome = outcome,
            DurationMs = Milliseconds(execution.Duration),

            // As stored, never recomputed: the CLI may hold a newer algorithm than the producer.
            Signature = outcome == AttemptOutcome.Pass ? null : execution.Failure?.Signature,
            Excerpt = failureMessages == FailureMessages.Excerpt && outcome != AttemptOutcome.Pass
                ? FailureExcerpt.Of(execution.Failure?.Message)
                : null,
        };
    }

    private static AttemptOutcome? AttemptOutcomeOf(TestOutcome outcome) => outcome switch
    {
        TestOutcome.Passed => AttemptOutcome.Pass,
        TestOutcome.Failed => AttemptOutcome.Fail,
        TestOutcome.Timeout => AttemptOutcome.Timeout,
        _ => null,
    };

    private static double? Milliseconds(TimeSpan? duration)
    {
        if (duration is not { } value || value < TimeSpan.Zero)
            return null;

        decimal ms = Math.Round((decimal)value.Ticks / TimeSpan.TicksPerMillisecond, 2, MidpointRounding.AwayFromZero);
        return ms > MaxDurationMs ? null : (double)ms;
    }

    // runner.name is sensitive (Spec 001 §3.9). The writer drops it too; this keeps the model clean.
    private static SessionEnvironment WithoutRunnerName(SessionEnvironment environment) =>
        environment.Runner is { Name: not null } runner
            ? environment with { Runner = runner.Type is null && runner.CpuCount is null ? null : runner with { Name = null } }
            : environment;

    private static DateTimeOffset Utc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Local => new DateTimeOffset(value.ToUniversalTime(), TimeSpan.Zero),
        _ => new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc), TimeSpan.Zero),
    };
}
