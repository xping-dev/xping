// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Changes;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Matching;
using Xping.Core.Results;
using Xping.Core.Rules.Inputs;

namespace Xping.Cli.Analysis;

/// <summary>What <see cref="DiffPipeline.Analyze"/> is asked for (Spec 027 §9).</summary>
/// <param name="RepoRoot">The repository's root, already resolved (§5.1).</param>
/// <param name="Change">The change set request (Spec 011 §10).</param>
/// <param name="Title">The pull request's title; null when there is none.</param>
/// <param name="Description">The pull request's description; null when there is none.</param>
internal sealed record DiffRequest(string RepoRoot, ChangeRequest Change, string? Title, string? Description);

/// <summary>What the diff pipeline saw (Spec 027 §5.2–§5.4 steps 1–3).</summary>
/// <param name="Changes">The change set.</param>
/// <param name="Sides">Both config sides (Spec 005 §10).</param>
/// <param name="Facts">The test files' static facts.</param>
/// <param name="Match">The matcher's changes and candidates.</param>
/// <param name="TestChanges">The matcher's changes with the class-under-test flag set.</param>
/// <param name="Classification">What <paramref name="Changes"/> was loaded with; Spec 033's search reuses it.</param>
/// <param name="PullRequestText">Title, description and the range's commit messages.</param>
/// <param name="Diagnostics">Change set, config (XPD012), analysis, matcher, XPD031.</param>
/// <param name="Stages"><c>git</c>, <c>analysis</c>.</param>
internal sealed record DiffAnalysis(
    ChangeSet Changes,
    ConfigSides Sides,
    ChangeSetFacts Facts,
    TestMatch Match,
    IReadOnlyList<TestChange> TestChanges,
    ClassificationOptions Classification,
    PullRequestText PullRequestText,
    IReadOnlyList<Diagnostic> Diagnostics,
    IReadOnlyList<StageTiming> Stages);

/// <summary>
/// The diff can't be made from these inputs (Spec 027 §9): XPD024 from Spec 011, or an invalid
/// head config. An error result with exit 2, in <c>analyze</c> and in <c>check</c>.
/// </summary>
internal sealed class DiffInputException : Exception
{
    public DiffInputException()
        : this([DiagnosticCodes.Create(DiagnosticCodes.DiffBaseNotFound, "The base of the change could not be found.")])
    {
    }

    public DiffInputException(string message)
        : this([DiagnosticCodes.Create(DiagnosticCodes.DiffBaseNotFound, message)])
    {
    }

    public DiffInputException(string message, Exception innerException)
        : this([DiagnosticCodes.Create(DiagnosticCodes.DiffBaseNotFound, message)], innerException)
    {
    }

    /// <param name="diagnostics">The diagnostics to report; at least one an error.</param>
    /// <param name="innerException">The cause, if any.</param>
    public DiffInputException(IReadOnlyList<Diagnostic> diagnostics, Exception? innerException = null)
        : base(diagnostics?.FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error)?.Message, innerException)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        Diagnostics = diagnostics;
    }

    /// <summary>The input error's diagnostics, with any warnings found before it.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }
}
