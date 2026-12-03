// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Runs;
using Xping.Session.Models.Runs;

namespace Xping.Core.Results;

/// <summary>
/// What <c>check</c> looked at (Spec 007 §3.2). Specs 008, 023 and 026 fill it. Every part is
/// optional except <see cref="Results"/>; an early failure gives an empty one.
/// </summary>
public sealed record CheckInputs
{
    /// <summary>The CI provider; null locally.</summary>
    public CiProvider? Provider { get; init; }

    /// <summary>The repository as the provider names it (<c>owner/name</c>).</summary>
    public string? Repository { get; init; }

    /// <summary>The kind of CI run; null locally.</summary>
    public RunEvent? Event { get; init; }

    /// <summary>The CI run; null locally.</summary>
    public RunInput? Run { get; init; }

    /// <summary>The pull or merge request; null on a non-PR run and locally.</summary>
    public PullRequestInput? PullRequest { get; init; }

    /// <summary>The diff base; null when no diff was made.</summary>
    public BaseInput? Base { get; init; }

    /// <summary>The checked-out commit.</summary>
    public HeadInput? Head { get; init; }

    /// <summary>Counts from the change set; null when no diff was made.</summary>
    public ChangeCounts? Changes { get; init; }

    /// <summary>One entry per result file, ordered by path.</summary>
    public IReadOnlyList<ResultFileInput> Results { get; init; } = [];

    /// <summary>The history read; null when <c>check</c> didn't get that far.</summary>
    public HistoryInput? History { get; init; }

    /// <summary>Inputs with nothing known, for a check that failed early.</summary>
    public static CheckInputs Empty { get; } = new();

    /// <inheritdoc />
    public bool Equals(CheckInputs? other) =>
        other is not null
        && Provider == other.Provider
        && string.Equals(Repository, other.Repository, StringComparison.Ordinal)
        && Event == other.Event
        && Run == other.Run
        && PullRequest == other.PullRequest
        && Base == other.Base
        && Head == other.Head
        && Changes == other.Changes
        && ListEquality.Equal(Results, other.Results)
        && History == other.History;

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(Provider, Repository, Event, Run, PullRequest, Base, Head, ListEquality.Hash(Results));
}

/// <summary>A CI run (Spec 007 §3.2).</summary>
/// <param name="Id">The provider's run ID.</param>
/// <param name="Attempt">The run attempt, when the provider has one.</param>
public sealed record RunInput(string Id, int? Attempt = null);

/// <summary>A pull or merge request (Spec 007 §3.2).</summary>
/// <param name="Number">Its number.</param>
/// <param name="BaseBranch">The target branch.</param>
/// <param name="HeadBranch">The source branch.</param>
public sealed record PullRequestInput(int Number, string? BaseBranch = null, string? HeadBranch = null);

/// <summary>The diff base (Spec 007 §3.2).</summary>
/// <param name="Sha">The commit.</param>
/// <param name="Ref">The ref it was resolved from.</param>
/// <param name="FetchedAt">
/// Locally, when the remote-tracking base ref was last fetched (Spec 039 §7.1); written in UTC to
/// the second.
/// </param>
public sealed record BaseInput(string Sha, string? Ref = null, DateTimeOffset? FetchedAt = null);

/// <summary>The checked-out commit (Spec 007 §3.2).</summary>
/// <param name="Sha">The commit.</param>
/// <param name="Ref">The ref it was resolved from.</param>
/// <param name="WorkingTree">True locally when uncommitted changes were analyzed too (Spec 039 §4.3).</param>
public sealed record HeadInput(string Sha, string? Ref = null, bool WorkingTree = false);

/// <summary>Counts from the change set (Spec 011).</summary>
/// <param name="Files">Changed files.</param>
/// <param name="TestFiles">Changed files with role <c>Test</c>.</param>
public sealed record ChangeCounts(int Files, int TestFiles);

/// <summary>One result file (Spec 007 §3.2).</summary>
/// <param name="Path">Repo-relative, or the file name for a file outside the repository.</param>
/// <param name="Format">The format, from <see cref="ResultFormats"/>; an open set.</param>
/// <param name="State">Whether it was read. Null only when read from a file with an unknown value (Spec 007 §9).</param>
/// <param name="Sessions">Sessions read from it.</param>
/// <param name="Executions">Executions read from it.</param>
public sealed record ResultFileInput(
    string Path, string Format, ResultFileState? State, int? Sessions = null, int? Executions = null);

/// <summary>The known values of <see cref="ResultFileInput.Format"/>.</summary>
public static class ResultFormats
{
    /// <summary>JUnit XML.</summary>
    public const string JUnit = "junit";

    /// <summary>Visual Studio TRX.</summary>
    public const string Trx = "trx";

    /// <summary>An Xping session file (Spec 001).</summary>
    public const string XpingSession = "xpingSession";
}

/// <summary>The history read (Spec 007 §3.2).</summary>
/// <param name="State">Whether it was read. Null only when read from a file with an unknown value (Spec 007 §9).</param>
/// <param name="Ref">The history ref.</param>
/// <param name="Runs">The default-branch runs the baselines cover.</param>
public sealed record HistoryInput(HistoryState? State, string? Ref = null, int? Runs = null);
