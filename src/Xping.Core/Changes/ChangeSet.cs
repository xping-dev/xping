// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Changes;

/// <summary>Which rule of §4.1 gave the base (Spec 011 §10).</summary>
public enum BaseSource
{
    /// <summary>Rule 0: the head's first parent. <see cref="ChangeRange.BaseRef"/> is null and no deepening runs.</summary>
    FirstParent,

    /// <summary>Rule 1: <c>--base</c>, or batch mode's base.</summary>
    Explicit,

    /// <summary>Rule 2: the first parent of the provider's merge commit (§4.2).</summary>
    ProviderMergeCommit,

    /// <summary>Rule 3: Spec 008 <c>DiffBase.Sha</c>.</summary>
    DiffBaseSha,

    /// <summary>Rule 4: Spec 008 <c>DiffBase.Ref</c>, as <c>refs/remotes/origin/&lt;ref&gt;</c>.</summary>
    DiffBaseRef,

    /// <summary>Rule 5: the target of <c>refs/remotes/origin/HEAD</c> (<c>WorkingTree</c> mode).</summary>
    OriginDefault,
}

/// <summary>The commits a change runs between (Spec 011 §4, §10).</summary>
/// <param name="BaseSha">B, the base the inputs name.</param>
/// <param name="MergeBaseSha">
/// M: the base side of files, config (Spec 005 §10) and <c>inputs.base.sha</c> (Spec 007).
/// </param>
/// <param name="HeadSha">H; in <c>WorkingTree</c> mode, <c>HEAD</c> under the working tree.</param>
/// <param name="Mode">Commits or the working tree.</param>
/// <param name="Source">Which rule gave the base.</param>
/// <param name="BaseRef"><c>origin/main</c>, or <c>DiffBase.Ref</c>, for messages; null otherwise.</param>
/// <param name="DeepenRounds">How many deepening rounds ran, 0 to 3 (§4.3, §8).</param>
/// <param name="Diagnostics">XPD023 (§4.4).</param>
public sealed record ChangeRange(
    string BaseSha,
    string MergeBaseSha,
    string HeadSha,
    ChangeMode Mode,
    BaseSource Source,
    string? BaseRef,
    int DeepenRounds,
    IReadOnlyList<Diagnostic> Diagnostics);

/// <summary>One commit in the range (Spec 011 §8); read by Spec 050.</summary>
/// <param name="AuthorEmail">Lower-cased; empty when git gives none.</param>
/// <param name="CommitterEmail">Lower-cased; empty when git gives none.</param>
/// <param name="CoAuthorEmails">From <c>Co-authored-by</c> trailers (Spec 050 §3.1).</param>
/// <param name="Message">Trimmed at the end and cut (§8); may be empty.</param>
public sealed record CommitInfo(
    string AuthorEmail,
    string CommitterEmail,
    IReadOnlyList<string> CoAuthorEmails,
    string Message);

/// <summary>What a change touched, both versions of each file, and its commits (Spec 011 §10).</summary>
/// <param name="Range">The commits it runs between.</param>
/// <param name="Files">The changed files (Spec 004 §7.3), by path.</param>
/// <param name="Commits">The commits in the range, oldest first (§8).</param>
/// <param name="CommitsComplete">The walk provably stopped at the fork point (§8).</param>
/// <param name="Diagnostics"><see cref="ChangeRange.Diagnostics"/>, then XPD022, XPD025.</param>
/// <param name="HasUncommitted">
/// <c>WorkingTree</c>: an untracked test file is in <paramref name="Files"/>, or a path in it is
/// changed in the working tree or index (Spec 039 §4.3). Always false in <c>Commits</c> mode.
/// </param>
public sealed record ChangeSet(
    ChangeRange Range,
    IReadOnlyList<ChangedFile> Files,
    IReadOnlyList<CommitInfo> Commits,
    bool CommitsComplete,
    IReadOnlyList<Diagnostic> Diagnostics,
    bool HasUncommitted);

/// <summary>The base of a change couldn't be found, or git failed (XPD024, Spec 011 §3, §4).</summary>
public sealed class ChangeSetException : Exception
{
    /// <summary>Initializes a new instance with a generic XPD024.</summary>
    public ChangeSetException()
        : this("The base of the change could not be found.")
    {
    }

    /// <summary>Initializes a new instance with an XPD024 holding <paramref name="message"/>.</summary>
    /// <param name="message">What was tried and what to do.</param>
    public ChangeSetException(string message)
        : this(DiagnosticCodes.Create(DiagnosticCodes.DiffBaseNotFound, message))
    {
    }

    /// <summary>Initializes a new instance with an XPD024 holding <paramref name="message"/>, and a cause.</summary>
    /// <param name="message">What was tried and what to do.</param>
    /// <param name="innerException">The cause.</param>
    public ChangeSetException(string message, Exception innerException)
        : this(DiagnosticCodes.Create(DiagnosticCodes.DiffBaseNotFound, message), innerException)
    {
    }

    /// <summary>Initializes a new instance.</summary>
    /// <param name="diagnostic">The diagnostic to report.</param>
    public ChangeSetException(Diagnostic diagnostic)
        : base(diagnostic?.Message)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        Diagnostic = diagnostic;
    }

    /// <summary>Initializes a new instance with a cause.</summary>
    /// <param name="diagnostic">The diagnostic to report.</param>
    /// <param name="innerException">The cause.</param>
    public ChangeSetException(Diagnostic diagnostic, Exception innerException)
        : base(diagnostic?.Message, innerException)
    {
        ArgumentNullException.ThrowIfNull(diagnostic);
        Diagnostic = diagnostic;
    }

    /// <summary>The diagnostic to report, XPD024.</summary>
    public Diagnostic Diagnostic { get; }
}
