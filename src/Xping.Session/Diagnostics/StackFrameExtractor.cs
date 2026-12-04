// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections.Generic;
using Xping.Session.Diagnostics.Dialects;
using Xping.Session.Models.Executions;

namespace Xping.Session.Diagnostics;

/// <summary>
/// The frames a signature was built from, the dialect they were read as, and whether they are as
/// good as intended.
/// </summary>
/// <param name="Frames">The frames, in the order the trace lists them.</param>
/// <param name="Degraded">
/// Whether the frames are worse than intended: framework frames used because no user frame was
/// found, or no frames at all.
/// </param>
/// <param name="Dialect">The stack trace language, or <see cref="SignatureDialect.None"/>.</param>
internal sealed record FrameExtraction(IReadOnlyList<string> Frames, bool Degraded, SignatureDialect Dialect)
{
    /// <summary>Gets the result for a failure that carried no trace any dialect could read.</summary>
    public static FrameExtraction None { get; } = new([], true, SignatureDialect.None);
}

/// <summary>
/// Pulls the frames worth grouping a failure by out of a raw stack trace (Spec 001 §4 step 3).
/// </summary>
/// <remarks>
/// <para>
/// Xping reads JUnit files from any language, so the trace's language is detected first: the first
/// line any dialect reads as a frame decides, and only that dialect's lines are read after it.
/// </para>
/// <para>
/// File paths to the machine and line numbers are discarded. They change whenever anyone edits the
/// file above the failure, so keeping them would fragment one recurring failure into a new signature
/// per commit.
/// </para>
/// <para>
/// Framework frames are dropped because they are the same for every assertion of the same kind:
/// signing a failure with <c>Xunit.Assert.True</c> would group every failed boolean assertion in the
/// suite into one cause.
/// </para>
/// </remarks>
internal static class StackFrameExtractor
{
    /// <summary>
    /// The most frames a failure is grouped by (5).
    /// </summary>
    public const int MaxFrames = 5;

    // In the order the spec tries them. Adding a dialect must not change what an existing one
    // detects, so a new reader goes last and its pattern must not claim another language's lines.
    internal static IReadOnlyList<FrameReader> Readers { get; } =
    [
        new DotNetFrameReader(),
        new JvmFrameReader(),
        new PythonFrameReader(),
        new JavaScriptFrameReader(),
        new GoFrameReader(),
    ];

    /// <summary>
    /// Extracts the frames a signature should be built from.
    /// </summary>
    /// <param name="stackTrace">The stack trace as the producer recorded it, which may be absent.</param>
    /// <param name="repositoryRoot">The checkout root, for path normalization, when known.</param>
    /// <returns>The frames, their dialect and whether they are degraded.</returns>
    public static FrameExtraction Extract(string? stackTrace, string? repositoryRoot = null)
    {
        if (string.IsNullOrWhiteSpace(stackTrace))
            return FrameExtraction.None;

        // "\r\n", "\r" and "\n" all end a line: a trace recorded on Windows reads like one from Linux.
        string[] lines = stackTrace!.Replace("\r\n", "\n").Split('\n', '\r');

        FrameReader? reader = Detect(lines);
        if (reader is null)
            return FrameExtraction.None;

        List<string> user = [];
        List<string> framework = [];

        foreach (string line in lines)
        {
            // Anything that is not a frame is skipped rather than parsed: a .NET trace carries
            // "--- End of stack trace from previous location ---", a JVM one "... 12 more", and the
            // exception's own message can precede the frames.
            LineKind kind = reader.Read(line.Trim(), repositoryRoot, out ReadFrame frame);
            if (kind == LineKind.End)
                break;

            if (kind != LineKind.Frame)
                continue;

            if (!frame.IsFramework)
            {
                user.Add(frame.Text);

                // A stack overflow can leave thousands of frames, and nothing past these is used.
                if (user.Count == MaxFrames)
                    break;
            }
            else if (framework.Count < MaxFrames)
            {
                framework.Add(frame.Text);
            }
        }

        // A trace made entirely of framework frames still says something — an assertion helper in a
        // shared base class, a failure inside the runner itself — so it is used rather than
        // discarded, and flagged so a reader knows the grouping is coarser than usual.
        if (user.Count > 0)
            return new FrameExtraction(user, false, reader.Dialect);

        // No frame read at all (a JVM trace whose first frame follows "Caused by:") is no dialect.
        return framework.Count > 0
            ? new FrameExtraction(framework, true, reader.Dialect)
            : FrameExtraction.None;
    }

    private static FrameReader? Detect(string[] lines)
    {
        foreach (string line in lines)
        {
            string trimmed = line.Trim();
            if (trimmed.Length == 0)
                continue;

            foreach (FrameReader reader in Readers)
            {
                if (reader.IsFrame(trimmed))
                    return reader;
            }
        }

        return null;
    }
}
