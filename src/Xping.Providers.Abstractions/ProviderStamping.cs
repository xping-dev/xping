// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;

namespace Xping.Providers;

/// <summary>
/// What the context puts into a session (§9): the CLI passes both into the import context. Nothing
/// else from the context reaches a session.
/// </summary>
public static class ProviderStamping
{
    /// <summary>Maps the context onto the session's <c>run</c> block (Spec 001 §3.2).</summary>
    /// <param name="context">The context.</param>
    /// <returns>The run.</returns>
    public static RunContext Run(ProviderContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return new RunContext
        {
            Provider = context.Provider,
            Repository = context.Repository,
            RunId = context.RunId,
            RunAttempt = context.RunAttempt,
            CommitSha = context.CommitSha,
            Branch = context.Branch,
            PullRequest = context.PullRequest is { } pr
                ? new PullRequestInfo { Number = pr.Number, BaseBranch = pr.BaseBranch, HeadBranch = pr.HeadBranch }
                : null,
        };
    }

    /// <summary>
    /// Builds the environment of this job: the provider's job and runner over the host's facts, and
    /// <c>--env</c> as the matrix leg.
    /// </summary>
    /// <param name="context">The context; <see langword="null"/> in a local run, where only the host and the override count.</param>
    /// <param name="host">The process's facts: the fallback for OS and architecture, always the CPU count.</param>
    /// <param name="envOverride">The <c>--env</c> value; blank is no override.</param>
    /// <returns>The environment, with its key.</returns>
    /// <remarks>TODO(spec 024): becomes <c>EnvironmentCapture.Build</c> plus <c>EnvironmentKey.WithOverride</c>.</remarks>
    public static SessionEnvironment Environment(ProviderContext? context, HostFacts host, string? envOverride)
    {
        ArgumentNullException.ThrowIfNull(host);

        RunnerFacts runner = context?.Runner ?? RunnerFacts.Unknown;
        JobIdentity? job = context?.Job is { } j && (j.Name is not null || j.MatrixLeg is not null) ? j : null;

        var runnerClass = new RunnerClass
        {
            Os = runner.Os ?? host.Os,
            Arch = runner.Arch ?? host.Arch,
            Image = runner.Image,
            Pool = runner.Pool,
            Tags = runner.Tags,
        };
        var runnerInfo = new RunnerInfo { Name = runner.Name, Type = runner.Type, CpuCount = host.CpuCount };

        var environment = new SessionEnvironment
        {
            Key = EnvironmentKey.Build(runnerClass, job),
            KeySource = EnvironmentKeySource.Auto,
            RunnerClass = runnerClass,
            Job = job,
            Runner = runnerInfo is { Name: null, Type: null, CpuCount: null } ? null : runnerInfo,
        };

        return EnvironmentKey.WithOverride(environment, envOverride);
    }
}
