// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Results;
using Xping.Reporters.Markdown;
using Xping.Session.Models.Runs;

namespace Xping.Reporters.Comment;

/// <summary>
/// The PR/MR comment (Spec 035 §4–§8): the same sections, counts and hints as the text report, in
/// Markdown that renders inert, within one size budget. Reads the result and nothing else, so the
/// same result always gives the same bytes. The body is <see cref="MarkdownReport"/>'s, shared with
/// the job summary (Spec 036 §5).
/// </summary>
public static class CommentReport
{
    /// <summary>The first line of every body: how the publisher finds Xping's own comment.</summary>
    public const string Marker = MarkdownReport.Marker;

    /// <summary>The footer's feedback link (pre-spec §11.10). A link a reader may click, never a call Xping makes.</summary>
    public const string FeedbackUrl = MarkdownReport.FeedbackUrl;

    /// <summary>The longest body, in UTF-16 code units: under GitHub's 65 536, the smallest limit.</summary>
    public const int BodyBudget = MarkdownReport.BodyBudget;

    /// <summary>Which body <paramref name="result"/> gets (§3).</summary>
    /// <param name="result">The result.</param>
    /// <returns>The kind.</returns>
    public static CommentKind KindOf(CheckResult result) => MarkdownReport.KindOf(result);

    /// <summary>Renders the body of <paramref name="result"/> for <paramref name="provider"/>.</summary>
    /// <param name="result">The result.</param>
    /// <param name="provider">The provider the body goes to; it picks the dialect (§11).</param>
    /// <returns>The body.</returns>
    public static CommentBody Render(CheckResult result, CiProvider provider)
    {
        ArgumentNullException.ThrowIfNull(result);
        return new CommentBody(MarkdownReport.KindOf(result), MarkdownReport.Render(result, provider, MarkdownMedium.Comment));
    }
}
