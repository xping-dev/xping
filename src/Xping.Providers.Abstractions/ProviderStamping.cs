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
    /// <remarks>
    /// The same <see cref="EnvironmentCapture.Build"/> the SDK calls, so a session file written in this
    /// job and the context build one key (Spec 024 §3).
    /// </remarks>
    public static SessionEnvironment Environment(ProviderContext? context, HostFacts host, string? envOverride) =>
        EnvironmentKey.WithOverride(EnvironmentCapture.Build(context?.Job, context?.Runner, host), envOverride);
}
