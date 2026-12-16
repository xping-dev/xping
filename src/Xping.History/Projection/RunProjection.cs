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
/// Projects one environment of a job's assembled run (Spec 023) into a run file (Spec 006 §5): only keys, numbers and signatures,
/// never text a test or a machine produced, except the opt-in redacted excerpt.
/// </summary>
public static class RunProjection
{
    // The schema's bound (Spec 006 §2): a longer duration can't be written, so it reads as unknown.
    private const decimal MaxDurationMs = 1e14m;

    /// <summary>Projects one environment of a job's assembled run (Spec 006 §5.2, Spec 023 §6.2).</summary>
    /// <param name="environment">One environment of the assembled run.</param>
    /// <param name="options">The job fields and settings.</param>
    /// <returns>The environment's run file, or a refusal. Never throws for bad session content.</returns>
    public static RunProjectionResult Project(EnvironmentRun environment, RunProjectionOptions options)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(options);

        IReadOnlyList<TestSession> sessions = environment.Sessions;

        // The first session with a run id speaks for the job: Spec 008 stamps the same run block on each.
        RunContext? context = sessions.Select(s => s.Run).FirstOrDefault(r => !string.IsNullOrWhiteSpace(r?.RunId));
        if (context is null)
            return RunProjectionResult.Refused(RunProjectionRefusal.NoRunId);

        if (!RunFileNames.IsValidCommitSha(context.CommitSha))
            return RunProjectionResult.Refused(RunProjectionRefusal.InvalidCommitSha);

        if (string.IsNullOrWhiteSpace(options.Job.JobAttempt))
            return RunProjectionResult.Refused(RunProjectionRefusal.InvalidJobAttempt);

        // Never the clock: the start time decides the run's order (§7.1).
        DateTimeOffset? startedAt = options.Job.JobStartedAt
            ?? options.Job.RunStartedAt
            ?? sessions
                .Where(s => s.StartedAt is not null && s.Run?.RunAttempt == options.RunAttempt)
                .Select(s => (DateTimeOffset?)Utc(s.StartedAt!.Value))
                .Min();
        if (startedAt is not { } start)
            return RunProjectionResult.Refused(RunProjectionRefusal.NoStartTime);

        var info = new RunInfo
        {
            Provider = context.Provider,
            Repository = context.Repository,
            RunId = context.RunId!,
            RunAttempt = options.RunAttempt,
            JobAttempt = options.Job.JobAttempt,
            CommitSha = context.CommitSha!,
            Branch = context.Branch,
            StartedAt = start.ToUniversalTime(),
            RecordedAt = options.RecordedAt.ToUniversalTime(),
        };

        return RunProjectionResult.Projected(File(environment, info, options, [.. options.StoredAliases]));
    }

    private static RunFile File(
        EnvironmentRun run,
        RunInfo info,
        RunProjectionOptions options,
        HashSet<RunAlias> storedAliases)
    {
        // Sessions without an environment block key as "default" (§5.1); assembly keys them as "".
        SessionEnvironment environment = run.Sessions.Select(s => s.Environment).FirstOrDefault(e => e is not null)
            ?? new SessionEnvironment
            {
                Key = run.Key.Length == 0 ? SessionEnvironment.DefaultKey : run.Key,
                KeySource = EnvironmentKeySource.Auto,
            };

        var tests = new List<RunTest>();
        var written = new HashSet<(string Key, string? Target)>();
        var aliases = new HashSet<RunAlias>();
        foreach (AssembledTest test in run.Tests)
        {
            // §5.2 step 1: only this job's run attempt; earlier attempts belong to their own job's file.
            AssembledAttempt[] own = [.. test.Attempts.Where(a => a.RunAttempt == options.RunAttempt)];

            // Step 2: a test that may be two tests or two jobs records nothing (Spec 002 §7, Spec 023 §5.5).
            if (own.Any(a => a.Indistinct))
                continue;

            // Step 3, then step 4: two assemblies with one key and target write the first in Tests order.
            AssembledAttempt[] counted = [.. own.Where(a => AttemptOutcomeOf(a.Execution.Outcome) is not null)];
            if (counted.Length == 0 || !written.Add((test.Key, test.Target)))
                continue;

            tests.Add(counted.Any(a => a.SharedKey)
                ? SharedTest(test.Key, test.Target, counted, options.FailureMessages)
                : Test(test.Key, test.Target, counted, options.FailureMessages));
            foreach (AssembledAttempt attempt in counted)
            {
                if (IdentityAliases.Of(attempt.Execution.Identity) is ({ } from, { } to)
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

    // Step 5: attempts in assembled order, numbered as assembled, so two files' runs are 1 and 2.
    private static RunTest Test(string key, string? target, AssembledAttempt[] counted, FailureMessages failureMessages)
    {
        RunAttempt[] attempts = [.. counted.Select(a => Attempt(a, failureMessages))];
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
            TimeoutBudget = counted[^1].Execution.TimeoutBudget,
            Attempts = once ? [] : attempts,
        };
    }

    // Step 2: demoted cases (Spec 023 §5.5) are one method-level run, not one test's retries: it
    // failed when any case did, never flaky. No duration: each case took its own time.
    private static RunTest SharedTest(string key, string? target, AssembledAttempt[] counted, FailureMessages failureMessages)
    {
        AssembledAttempt? failed = counted.FirstOrDefault(a => AttemptOutcomeOf(a.Execution.Outcome) != AttemptOutcome.Pass);
        return new RunTest
        {
            Key = key,
            Target = target,
            Outcome = failed is null ? RunOutcome.Pass : RunOutcome.Fail,
            Attempts = failed is null ? [] : [Attempt(failed, failureMessages) with { Number = 1, Origin = AttemptOrigin.Initial, DurationMs = null }],
        };
    }

    private static RunAttempt Attempt(AssembledAttempt attempt, FailureMessages failureMessages)
    {
        TestExecution execution = attempt.Execution;
        AttemptOutcome outcome = AttemptOutcomeOf(execution.Outcome)!.Value;
        return new RunAttempt
        {
            Number = attempt.Number,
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

        decimal ms = HistoryDuration.Round((decimal)value.Ticks / TimeSpan.TicksPerMillisecond);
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
