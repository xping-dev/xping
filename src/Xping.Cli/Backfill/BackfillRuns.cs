// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Xping.Core.Runs;
using Xping.History;
using Xping.History.Projection;
using Xping.Providers;
using Xping.Providers.Backfill;
using Xping.Session.Models.Environments;

namespace Xping.Cli.Backfill;

/// <summary>The pure parts of <c>backfill</c> (Spec 052 §4.5, §5.1, §6): no IO, unit-tested alone.</summary>
internal static class BackfillRuns
{
    // §5.1: every provider's ids are numbers, so the first '-' after the SHA ends the run id.
    private const int MaxIdLength = 20;

    // §6: a past job's host is unknown; the backfill machine's says nothing about it.
    private static readonly HostFacts NoHost = new(null, null, null);

    /// <summary>
    /// §4.5: the runs in history, <c>(commitSha, runId)</c> from each run file path's first two parts
    /// (Spec 006 §5.4). A path that doesn't parse is ignored.
    /// </summary>
    /// <param name="runPaths">Paths under <c>runs/</c>.</param>
    /// <returns>The set.</returns>
    public static IReadOnlySet<(string CommitSha, string RunId)> InHistory(IReadOnlyList<string> runPaths)
    {
        ArgumentNullException.ThrowIfNull(runPaths);
        HashSet<(string, string)> runs = [];
        foreach (string path in runPaths)
        {
            if (Parse(path) is { } run)
                runs.Add(run);
        }

        return runs;
    }

    /// <summary>§5.1's run rows, checked before any job call.</summary>
    /// <param name="run">The run as the source listed it.</param>
    /// <param name="context">This job's context, completed with the default branch.</param>
    /// <param name="since">The range's start, inclusive.</param>
    /// <param name="until">The range's end, exclusive.</param>
    /// <returns>Null when the run passes; else the reason, naming the field.</returns>
    public static string? Check(BackfillRun run, ProviderContext context, DateTimeOffset since, DateTimeOffset until)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(context);
        if (run.Run.Provider != context.Provider)
            return $"run.provider is {Name(run.Run.Provider.ToString())}, not {Name(context.Provider.ToString())}";
        if (!string.Equals(run.Run.Repository, context.Repository, StringComparison.Ordinal))
            return "run.repository is another repository";
        if (run.Event is not (RunEvent.Push or RunEvent.Scheduled or RunEvent.Manual))
            return $"event is {Name(run.Event.ToString())}";
        if (!string.Equals(run.Run.Branch, context.DefaultBranch, StringComparison.Ordinal))
            return "run.branch is not the default branch";
        if (run.Run.PullRequest is not null)
            return "run.pullRequest is set";
        if (!RunFileNames.IsValidCommitSha(run.Run.CommitSha))
            return "run.commitSha is not a full commit SHA";
        if (!IsId(run.Run.RunId))
            return "run.runId is not a number";
        if (run.RunStartedAt is { } started && (started < since || started >= until))
            return "runStartedAt is outside the range";
        return null;
    }

    /// <summary>
    /// §5.1's job rows that catch a source bug, checked after <c>ListJobsAsync</c>. A job in the
    /// settle time is not a bug: <see cref="InSettleTime"/> tells it apart.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="jobs">Its jobs.</param>
    /// <param name="since">The range's start, inclusive.</param>
    /// <returns>Null when every job passes; else the reason, naming the field.</returns>
    public static string? CheckJobs(BackfillRun run, IReadOnlyList<BackfillJob> jobs, DateTimeOffset since)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(jobs);
        foreach (BackfillJob job in jobs)
        {
            if (!IsId(job.JobAttempt))
                return "job.jobAttempt is not a number";
            if (job.RunAttempt is < 1)
                return "job.runAttempt is below 1";

            // A run with no start of its own is placed by its jobs (Spec 006 §7.6 step 1). A job at or
            // after until is in the settle time, not a bug.
            if (run.RunStartedAt is null && (job.JobStartedAt is not { } jobStart || jobStart < since))
                return "job.jobStartedAt is missing or before the range, and the run has no start";
            if (job.AttemptStartedAt is { } attempt && (attempt < since || attempt < run.RunStartedAt))
                return "job.attemptStartedAt is before the range or the run's start";
        }

        return null;
    }

    /// <summary>§5.1's last row: a job or attempt started at or after <paramref name="until"/>.</summary>
    /// <param name="jobs">The run's jobs.</param>
    /// <param name="until">The range's end.</param>
    /// <returns>Whether the run is left to <c>record</c> and a later backfill.</returns>
    public static bool InSettleTime(IReadOnlyList<BackfillJob> jobs, DateTimeOffset until)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        return jobs.Any(job => job.JobStartedAt >= until || job.AttemptStartedAt >= until);
    }

    /// <summary>
    /// §6: the environment core builds from a past job: the source's job and runner, no host facts. A
    /// part the source couldn't read stays absent, so the key is coarser, never wrong in another way.
    /// </summary>
    /// <param name="job">The job.</param>
    /// <returns>The environment, with its key.</returns>
    public static SessionEnvironment Environment(BackfillJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        return EnvironmentCapture.Build(job.Job, job.Runner, NoHost);
    }

    // runs/<commitSha>-<runId>-…
    private static (string, string)? Parse(string path)
    {
        if (!path.StartsWith(HistoryPaths.Runs, StringComparison.Ordinal))
            return null;
        string name = path[HistoryPaths.Runs.Length..];
        int first = name.IndexOf('-', StringComparison.Ordinal);
        if (first < 0 || !RunFileNames.IsValidCommitSha(name[..first]))
            return null;
        int second = name.IndexOf('-', first + 1);
        if (second < 0)
            return null;
        string runId = name[(first + 1)..second];
        return IsId(runId) ? (name[..first], runId) : null;
    }

    private static bool IsId(string? value) =>
        value is { Length: > 0 and <= MaxIdLength } && value.All(char.IsAsciiDigit);

    private static string Name(string value) => JsonNamingPolicy.CamelCase.ConvertName(value);
}
