// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Reporters.Text;

namespace Xping.Reporters;

/// <summary>Where a <c>--format</c> reporter writes (Spec 034 §3): standard output or an <c>--output</c> file.</summary>
public abstract record ReportDestination
{
    private protected ReportDestination()
    {
    }
}

/// <summary>Standard output.</summary>
/// <param name="Stream">
/// The raw stdout stream. JSON goes here as UTF-8 bytes, never through <paramref name="Writer"/>,
/// whose encoding may not be UTF-8 on Windows.
/// </param>
/// <param name="Writer">The stdout writer: text goes here, and it is flushed before JSON is written.</param>
/// <param name="Glyphs">The glyphs the console can show.</param>
public sealed record StandardOutputDestination(Stream Stream, TextWriter Writer, ReportGlyphs Glyphs) : ReportDestination;

/// <summary>An <c>--output</c> file, written in UTF-8 and replaced atomically.</summary>
/// <param name="Path">The path as given; relative to the current directory.</param>
public sealed record FileDestination(string Path) : ReportDestination;
