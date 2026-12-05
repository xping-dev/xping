// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Reporters.Comment;

/// <summary>Which body a result gets (Spec 035 §3).</summary>
public enum CommentKind
{
    /// <summary>Findings, suppressed findings, or an XPD030: the report (§4).</summary>
    Report,

    /// <summary>Nothing to show: the clean body (§6.2).</summary>
    Clean,

    /// <summary><c>outcome: error</c>: the error body (§6.3).</summary>
    Error,
}

/// <summary>A rendered comment.</summary>
/// <param name="Kind">Which body it is; the publisher decides from it whether to create or only update.</param>
/// <param name="Markdown">The body, within <see cref="CommentReport.BodyBudget"/>.</param>
public sealed record CommentBody(CommentKind Kind, string Markdown);
