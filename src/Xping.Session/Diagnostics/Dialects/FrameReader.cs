// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models.Executions;

namespace Xping.Session.Diagnostics.Dialects;

/// <summary>One stack frame, reduced to a language-neutral string.</summary>
/// <param name="Text">The frame: no machine path, no line number, no column.</param>
/// <param name="IsFramework">Whether it belongs to a runtime, test framework or library.</param>
internal readonly record struct ReadFrame(string Text, bool IsFramework);

/// <summary>What a reader made of one trace line.</summary>
internal enum LineKind
{
    /// <summary>Not a frame of this dialect: skipped.</summary>
    Other,

    /// <summary>A frame.</summary>
    Frame,

    /// <summary>The trace is over for this dialect (a JVM <c>Caused by:</c>).</summary>
    End,
}

/// <summary>
/// Reads one language's stack trace format (Spec 001 §4 step 3).
/// </summary>
/// <remarks>
/// Each reader only claims lines in its own format. That is what lets dialect detection try them in
/// a fixed order on the first frame-shaped line: a JVM or Node <c>at</c> line must never read as a
/// .NET frame, or every JUnit file from another language would be signed as .NET.
/// </remarks>
internal abstract class FrameReader
{
    /// <summary>Gets the dialect this reader reads.</summary>
    public abstract SignatureDialect Dialect { get; }

    /// <summary>Reads one trimmed trace line.</summary>
    /// <param name="line">The line, trimmed.</param>
    /// <param name="repositoryRoot">The checkout root, for path normalization, when known.</param>
    /// <param name="frame">The frame, when the line is one.</param>
    /// <returns>What the line was.</returns>
    public abstract LineKind Read(string line, string? repositoryRoot, out ReadFrame frame);

    /// <summary>Returns whether a trimmed line is a frame of this dialect.</summary>
    /// <param name="line">The line, trimmed.</param>
    /// <returns><see langword="true"/> when it is a frame.</returns>
    public bool IsFrame(string line) => Read(line, null, out _) == LineKind.Frame;
}
