// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Rules.Inputs;
using Xping.Session.Models.Executions;

namespace Xping.Core.Findings;

/// <summary>Which version of a file a location is in (Spec 004 §4.2).</summary>
public enum LocationSide
{
    /// <summary>The new version, the tested commit.</summary>
    Head,

    /// <summary>The old version, the merge base.</summary>
    Base,
}

/// <summary>
/// Where a finding points (Spec 004 §4.2). Refuses a path that isn't repo-relative at
/// construction.
/// </summary>
public sealed record FindingLocation
{
    /// <summary>Creates a location.</summary>
    /// <param name="path">The repo-relative path on <paramref name="side"/>.</param>
    /// <param name="side">Which version of the file.</param>
    /// <param name="span">The span; null when only the file is known.</param>
    /// <param name="headPath">
    /// The file's path on head, only for a base location in a file renamed on head.
    /// </param>
    public FindingLocation(string path, LocationSide side, Span? span = null, string? headPath = null)
    {
        Path = RepoPaths.Require(path, nameof(path));
        if (!Enum.IsDefined(side))
            throw new ArgumentOutOfRangeException(nameof(side), side, "Unknown side.");
        if (span is not null)
            RequireSpan(span, nameof(span));
        if (headPath is not null)
        {
            RepoPaths.Require(headPath, nameof(headPath));
            if (side != LocationSide.Base)
                throw new ArgumentException("Only a base location has a head path.", nameof(headPath));
            if (string.Equals(headPath, path, StringComparison.Ordinal))
                throw new ArgumentException("A head path is set only when the file was renamed.", nameof(headPath));
        }

        Side = side;
        Span = span;
        HeadPath = headPath;
    }

    /// <summary>The repo-relative path on <see cref="Side"/>.</summary>
    public string Path { get; }

    /// <summary>Which version of the file.</summary>
    public LocationSide Side { get; }

    /// <summary>The span, 1-based with an exclusive end; null when only the file is known.</summary>
    public Span? Span { get; }

    /// <summary>The file's path on head, set only on a base location in a renamed file.</summary>
    public string? HeadPath { get; }

    /// <summary>
    /// The path policy overrides and path suppressions match: where the file is now.
    /// </summary>
    public string PolicyPath => HeadPath ?? Path;

    /// <summary>
    /// The location of a session's <c>source</c>: the whole line on head. Never throws.
    /// </summary>
    /// <param name="source">The execution's source location.</param>
    /// <returns>
    /// A location with a whole-line span; without a span when there's no line; null when there's
    /// no source or its file isn't a repo-relative path.
    /// </returns>
    public static FindingLocation? FromSession(SourceLocation? source)
    {
        if (source is null || !RepoPaths.IsRepoRelative(source.File))
            return null;

        Span? span = source.Line is int line and >= 1 and < int.MaxValue
            ? new Span { Line = line, Column = 1, EndLine = line + 1, EndColumn = 1 }
            : null;
        return new FindingLocation(source.File, LocationSide.Head, span);
    }

    /// <summary>
    /// The location of a test declaration: its span on its side, at the path on that side. A base
    /// location in a renamed file carries the file's head path.
    /// </summary>
    /// <param name="version">The test version.</param>
    /// <returns>The location.</returns>
    public static FindingLocation From(TestVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        string? headPath = version.Side == LocationSide.Base
            && version.File.Status == FileChangeStatus.Renamed
            && !string.Equals(version.Path, version.File.Path, StringComparison.Ordinal)
            ? version.File.Path
            : null;
        return new FindingLocation(version.Path, version.Side, version.Test.Span, headPath);
    }

    private static void RequireSpan(Span span, string parameterName)
    {
        bool startValid = span.Line >= 1 && span.Column >= 1;
        bool endAfterStart = span.EndLine > span.Line
            || (span.EndLine == span.Line && span.EndColumn >= span.Column);
        if (!startValid || !endAfterStart)
            throw new ArgumentException("A span is 1-based and ends at or after its start.", parameterName);
    }
}
