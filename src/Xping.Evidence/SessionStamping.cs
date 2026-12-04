// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;

namespace Xping.Evidence;

/// <summary>
/// Puts what the CLI knows about the run onto an imported session (Spec 001 §7).
/// </summary>
/// <remarks>
/// <para>
/// <c>run</c> is merged field by field: each property the context has wins, and each property only
/// the file has is kept. A pull request is merged only when both name the same number; otherwise the
/// context's is taken whole. The file's own <c>runAttempt</c> is kept when it names the context's
/// provider and run (Spec 008 §9): an earlier attempt's session stays that attempt's.
/// </para>
/// <para>
/// <c>environment</c> is the file's, whole, when the file has one (Spec 008 §9): a session written
/// by the SDK or <c>capture</c> was written in the job that ran the tests, and the command importing
/// it may run in another. The context's is used for files without one, and in CI for files whose
/// environment has no job. <c>--env</c> sets only the leg, and so the key, on files written in the
/// context's job and leg (same <c>job.name</c>, captured <c>job.matrixLeg</c> and <c>runner.name</c>,
/// Spec 024 §7).
/// </para>
/// </remarks>
public static class SessionStamping
{
    /// <summary>Stamps a session with the context's run and environment.</summary>
    /// <param name="session">The session as the file gave it.</param>
    /// <param name="context">The import context. A context with a run is a CI context.</param>
    /// <returns>The stamped session.</returns>
    public static TestSession Stamp(TestSession session, ImportContext context)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(context);

        return session with
        {
            Run = Merge(context.Run, session.Run),
            Environment = Merge(context.Environment, context.EnvOverride, session.Environment, inCi: context.Run is not null),
        };
    }

    /// <summary>Merges a run, the context's values first.</summary>
    /// <param name="context">The context's run; <see langword="null"/> in a local run.</param>
    /// <param name="file">The file's run.</param>
    /// <returns>The merged run.</returns>
    public static RunContext? Merge(RunContext? context, RunContext? file)
    {
        if (context is null || file is null)
            return context ?? file;

        // Spec 022 §7.1 may select an earlier attempt's sessions for legs a re-run didn't repeat.
        bool sameRun = file.Provider == context.Provider
            && file.RunId is not null
            && string.Equals(file.RunId, context.RunId, StringComparison.Ordinal);

        return new RunContext
        {
            Provider = context.Provider,
            Repository = context.Repository ?? file.Repository,
            RunId = context.RunId ?? file.RunId,
            RunAttempt = sameRun && file.RunAttempt is not null ? file.RunAttempt : context.RunAttempt ?? file.RunAttempt,
            CommitSha = context.CommitSha ?? file.CommitSha,
            Branch = context.Branch ?? file.Branch,
            PullRequest = Merge(context.PullRequest, file.PullRequest),
        };
    }

    /// <summary>Picks a session's environment: the file's when it has one, else the context's.</summary>
    /// <param name="context">The context's environment as captured, without <c>--env</c>.</param>
    /// <param name="envOverride">The <c>--env</c> value; blank or <see langword="null"/> is none.</param>
    /// <param name="file">The file's environment.</param>
    /// <param name="inCi">Whether the import runs in CI, where a file environment without a job is replaced.</param>
    /// <returns>
    /// The environment. Nothing rebuilds a stored key: a file's is kept unless <c>--env</c> applies to
    /// it, and the context's was built when it was captured.
    /// </returns>
    public static SessionEnvironment Merge(SessionEnvironment context, string? envOverride, SessionEnvironment? file, bool inCi)
    {
        ArgumentNullException.ThrowIfNull(context);

        // Written where its writer saw no provider: a host-only key must never reach CI history (Spec 024 §7.1).
        if (file is null || (inCi && string.IsNullOrWhiteSpace(file.Job?.Name)))
            return EnvironmentKey.WithOverride(context, envOverride);

        // --env relabels only a file written in this job and leg: another leg's upload or leftovers
        // keep their own leg (Spec 024 §7). The SDK can't see --env, so its sessions need this.
        return WrittenInThisJob(context, file) ? EnvironmentKey.WithOverride(file, envOverride) : file;
    }

    // Absent equals absent. The leg is compared as captured, before --env replaces it.
    private static bool WrittenInThisJob(SessionEnvironment context, SessionEnvironment file) =>
        string.Equals(context.Job?.Name, file.Job?.Name, StringComparison.Ordinal)
        && string.Equals(context.Job?.MatrixLeg, file.Job?.MatrixLeg, StringComparison.Ordinal)
        && string.Equals(context.Runner?.Name, file.Runner?.Name, StringComparison.Ordinal);

    private static PullRequestInfo? Merge(PullRequestInfo? context, PullRequestInfo? file) =>
        context is null || file is null || context.Number != file.Number
            ? context ?? file
            : new PullRequestInfo
            {
                Number = context.Number,
                BaseBranch = context.BaseBranch ?? file.BaseBranch,
                HeadBranch = context.HeadBranch ?? file.HeadBranch,
            };
}
