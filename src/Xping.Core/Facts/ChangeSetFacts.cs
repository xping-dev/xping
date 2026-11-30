// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json.Serialization;
using Xping.Core.Diagnostics;

namespace Xping.Core.Facts;

/// <summary>The static facts of every test file in one change set (Spec 003 §3.1).</summary>
public sealed record ChangeSetFacts
{
    /// <summary>The version of this form; always <see cref="FactsJson.CurrentVersion"/> (§5).</summary>
    [JsonPropertyOrder(-1)]
#pragma warning disable CA1822 // An instance property so the serializer writes it first.
    public int FactsVersion => FactsJson.CurrentVersion;
#pragma warning restore CA1822

    /// <summary>One entry per test file.</summary>
    public IReadOnlyList<FileFacts> Files { get; init; } = [];

    /// <summary>Diagnostics not tied to one file.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; init; } = [];
}

/// <summary>The facts of one test file, both versions (§3.1).</summary>
public sealed record FileFacts
{
    /// <summary>The repo-relative path of the new version (of the old one for a deleted file).</summary>
    public required string Path { get; init; }

    /// <summary>The path before a rename or copy.</summary>
    public string? OldPath { get; init; }

    /// <summary>How the file changed.</summary>
    public required FileChangeStatus Status { get; init; }

    /// <summary>The language, an open set (<c>csharp</c>, <c>java</c>, <c>python</c>, …).</summary>
    public required string Language { get; init; }

    /// <summary>The old version; absent for an added file.</summary>
    public FactsSide? Old { get; init; }

    /// <summary>The new version; absent for a deleted file.</summary>
    public FactsSide? New { get; init; }

    /// <summary>
    /// Analyzer diagnostics for this file. Their <see cref="Diagnostic.File"/> is
    /// <see cref="Path"/>; the JSON form doesn't write it.
    /// </summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; init; } = [];
}

/// <summary>One version of a test file (§3.1).</summary>
public sealed record FactsSide
{
    /// <summary>Whether the side was analyzed.</summary>
    public required SideAnalysis Analysis { get; init; }

    /// <summary>Why it wasn't, for a <see cref="SideAnalysis.NotAnalyzed"/> side.</summary>
    public NotAnalyzedReason? NotAnalyzedReason { get; init; }

    /// <summary>The test declarations. Always empty on a side that wasn't analyzed.</summary>
    public IReadOnlyList<TestFacts> Tests { get; init; } = [];
}

/// <summary>How a file changed (Spec 011's file status).</summary>
public enum FileChangeStatus
{
    /// <summary>New in the change set.</summary>
    Added,

    /// <summary>Changed in place.</summary>
    Modified,

    /// <summary>Removed.</summary>
    Deleted,

    /// <summary>Moved, perhaps changed.</summary>
    Renamed,

    /// <summary>Copied from another file, perhaps changed.</summary>
    Copied,
}

/// <summary>Whether a side of a file was analyzed.</summary>
public enum SideAnalysis
{
    /// <summary>Its tests are known.</summary>
    Analyzed,

    /// <summary>Its tests are unknown: no rule may read them as added or deleted.</summary>
    NotAnalyzed,
}

/// <summary>Why a side wasn't analyzed.</summary>
public enum NotAnalyzedReason
{
    /// <summary>The source doesn't parse.</summary>
    ParseError,

    /// <summary>The change set has more test files than the cap.</summary>
    FileCap,

    /// <summary>The file is too large.</summary>
    TooLarge,

    /// <summary>No analyzer reads the language.</summary>
    UnsupportedLanguage,

    /// <summary>The analyzer threw.</summary>
    AnalyzerFailed,
}
