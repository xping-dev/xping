// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Results;
using Xping.Reporters.Markdown;
using Xping.Session.Models.Runs;

namespace Xping.Reporters.Summary;

/// <summary>
/// The Markdown job summary of GitHub and Azure DevOps (Spec 036 §5): the comment's body, built by
/// the same code, with no marker and a first sentence that names what ran.
/// </summary>
public static class SummaryReport
{
    /// <summary>Renders the summary of <paramref name="result"/> for <paramref name="provider"/>.</summary>
    /// <param name="result">The result.</param>
    /// <param name="provider">GitHub or Azure DevOps; it picks the dialect.</param>
    /// <returns>The body, within the comment's budget.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="provider"/> is GitLab, which has no job summary.</exception>
    public static string Render(CheckResult result, CiProvider provider)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (provider is not (CiProvider.GitHub or CiProvider.AzureDevOps))
            throw new ArgumentOutOfRangeException(nameof(provider), provider, "Only GitHub and Azure DevOps have a Markdown job summary.");

        return MarkdownReport.Render(result, provider, MarkdownMedium.Summary);
    }
}
