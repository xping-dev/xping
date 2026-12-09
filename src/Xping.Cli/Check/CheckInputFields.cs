// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Changes;
using Xping.Core.Results;
using Xping.Core.Rules.Inputs;
using Xping.Providers;

namespace Xping.Cli.Check;

/// <summary><c>inputs</c> from the context, the change set and the reads (Spec 038 §4.7).</summary>
internal static class CheckInputFields
{
    /// <summary>The context's fields: provider, repository, event, run, pull request. Empty without one.</summary>
    /// <param name="context">The context; null outside CI.</param>
    /// <returns>The inputs as far as the context goes.</returns>
    public static CheckInputs FromContext(ProviderContext? context)
    {
        if (context is null)
            return CheckInputs.Empty;

        return new CheckInputs
        {
            Provider = context.Provider,
            Repository = context.Repository,
            Event = context.Event,
            Run = context.RunId is null ? null : new RunInput(context.RunId, context.RunAttempt),
            PullRequest = context.PullRequest is { } pr ? new PullRequestInput(pr.Number, pr.BaseBranch, pr.HeadBranch) : null,
        };
    }

    /// <summary>
    /// <c>base</c> and <c>changes</c> from the change set, when there is one, and <c>head</c>:
    /// base's ref is <c>--base</c> as given, else the PR's base branch, else the provider's diff base ref.
    /// </summary>
    /// <param name="inputs">The inputs so far.</param>
    /// <param name="context">The context; null outside CI.</param>
    /// <param name="explicitBase"><c>--base</c>; null when not given.</param>
    /// <param name="changes">The change set; null on a run without a diff, which has no base or changes.</param>
    /// <param name="headSha">H.</param>
    /// <returns>The inputs with base, changes and head.</returns>
    public static CheckInputs WithChange(
        CheckInputs inputs, ProviderContext? context, string? explicitBase, ChangeSet? changes, string headSha)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        if (changes is not null)
        {
            inputs = inputs with
            {
                Base = new BaseInput(changes.Range.MergeBaseSha, explicitBase ?? context?.PullRequest?.BaseBranch ?? context?.DiffBase?.Ref),
                Changes = new ChangeCounts(changes.Files.Count, changes.Files.Count(file => file.Role == FileRole.Test)),
            };
        }

        return inputs with { Head = new HeadInput(headSha, context?.Branch) };
    }

    /// <summary>
    /// <c>base</c>, <c>head</c> and <c>changes</c> of a local check (Spec 039 §4.7): base's ref is
    /// <c>--base</c> as given, else <c>origin/&lt;default&gt;</c>; head's is the checked-out branch;
    /// <c>workingTree</c> when uncommitted changes were analyzed (§4.3).
    /// </summary>
    /// <param name="inputs">The inputs so far.</param>
    /// <param name="baseRef">The base as given or resolved.</param>
    /// <param name="fetchedAt">When the base was last fetched (§7.1); null when unknown.</param>
    /// <param name="changes">The change set.</param>
    /// <param name="headSha"><c>HEAD</c>.</param>
    /// <param name="branch">The checked-out branch; null when detached.</param>
    /// <returns>The inputs with base, head and changes.</returns>
    public static CheckInputs ForLocal(
        CheckInputs inputs, string baseRef, DateTimeOffset? fetchedAt, ChangeSet changes, string headSha, string? branch)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(changes);
        return inputs with
        {
            Base = new BaseInput(changes.Range.MergeBaseSha, baseRef, fetchedAt),
            Head = new HeadInput(headSha, branch, changes.HasUncommitted),
            Changes = new ChangeCounts(changes.Files.Count, changes.Files.Count(file => file.Role == FileRole.Test)),
        };
    }
}
