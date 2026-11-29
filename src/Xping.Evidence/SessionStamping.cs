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
/// Field by field: each property the context has wins, and each property only the file has is kept
/// (an SDK-recorded <c>runner.cpuCount</c>, say). The environment key is rebuilt after the merge,
/// unless it is an override.
/// <para>
/// A nested object is merged field by field only when both sides describe the same thing: the same
/// job name, runner OS, pull request number or runner name, or that field missing on one side.
/// Otherwise the context's object is taken whole. Mixing two jobs would build an environment key,
/// and so a history group, for a job that never ran.
/// </para>
/// </remarks>
public static class SessionStamping
{
    /// <summary>Stamps a session with the context's run and environment.</summary>
    /// <param name="session">The session as the file gave it.</param>
    /// <param name="context">The import context.</param>
    /// <returns>The stamped session.</returns>
    public static TestSession Stamp(TestSession session, ImportContext context)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(context);

        return session with
        {
            Run = Merge(context.Run, session.Run),
            Environment = Merge(context.Environment, session.Environment),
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

        return new RunContext
        {
            Provider = context.Provider,
            Repository = context.Repository ?? file.Repository,
            RunId = context.RunId ?? file.RunId,
            RunAttempt = context.RunAttempt ?? file.RunAttempt,
            CommitSha = context.CommitSha ?? file.CommitSha,
            Branch = context.Branch ?? file.Branch,
            PullRequest = Merge(context.PullRequest, file.PullRequest),
        };
    }

    /// <summary>Merges an environment, the context's values first, and rebuilds its key.</summary>
    /// <param name="context">The context's environment.</param>
    /// <param name="file">The file's environment.</param>
    /// <returns>The merged environment.</returns>
    /// <remarks>
    /// An override key wins over a built one wherever it comes from: the context's
    /// (<c>--env</c>) first, else the file's (an SDK configured with one). Only a built key is
    /// rebuilt, from the merged parts.
    /// </remarks>
    public static SessionEnvironment Merge(SessionEnvironment context, SessionEnvironment? file)
    {
        ArgumentNullException.ThrowIfNull(context);

        SessionEnvironment merged = file is null
            ? context
            : new SessionEnvironment
            {
                Key = context.Key,
                KeySource = context.KeySource,
                RunnerClass = Merge(context.RunnerClass, file.RunnerClass),
                Job = Merge(context.Job, file.Job),
                Runner = Merge(context.Runner, file.Runner),
            };

        if (merged.KeySource == EnvironmentKeySource.Auto && file?.KeySource == EnvironmentKeySource.Override)
            merged = merged with { Key = file.Key, KeySource = EnvironmentKeySource.Override };

        return EnvironmentKey.Rebuild(merged);
    }

    private static PullRequestInfo? Merge(PullRequestInfo? context, PullRequestInfo? file) =>
        context is null || file is null || context.Number != file.Number
            ? context ?? file
            : new PullRequestInfo
            {
                Number = context.Number,
                BaseBranch = context.BaseBranch ?? file.BaseBranch,
                HeadBranch = context.HeadBranch ?? file.HeadBranch,
            };

    private static RunnerClass? Merge(RunnerClass? context, RunnerClass? file) =>
        context is null || file is null || !Agree(context.Os, file.Os)
            ? context ?? file
            : new RunnerClass
            {
                Os = context.Os ?? file.Os,
                Arch = context.Arch ?? file.Arch,
                Image = context.Image ?? file.Image,
                Pool = context.Pool ?? file.Pool,
                Tags = context.Tags ?? file.Tags,
            };

    private static JobIdentity? Merge(JobIdentity? context, JobIdentity? file) =>
        context is null || file is null || !Agree(context.Name, file.Name)
            ? context ?? file
            : new JobIdentity
            {
                Name = context.Name ?? file.Name,
                MatrixLeg = context.MatrixLeg ?? file.MatrixLeg,
            };

    private static RunnerInfo? Merge(RunnerInfo? context, RunnerInfo? file) =>
        context is null || file is null || !Agree(context.Name, file.Name)
            ? context ?? file
            : new RunnerInfo
            {
                Name = context.Name ?? file.Name,
                Type = context.Type ?? file.Type,
                CpuCount = context.CpuCount ?? file.CpuCount,
            };

    // Missing on either side, or equal on both.
    private static bool Agree<T>(T? context, T? file)
        where T : struct =>
        context is null || file is null || context.Value.Equals(file.Value);

    private static bool Agree(string? context, string? file) =>
        context is null || file is null || string.Equals(context, file, StringComparison.Ordinal);
}
