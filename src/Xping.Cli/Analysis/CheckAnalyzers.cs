// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Analyzers.CSharp;
using Xping.Analyzers.TreeSitter;
using Xping.Core.Facts;

namespace Xping.Cli.Analysis;

/// <summary>
/// The analyzers and declared-type readers every diff pipeline runs (Spec 003 §4, Spec 018 §5.2):
/// one list, so <c>check</c> and <c>analyze</c> read the same languages. Stateless singletons.
/// </summary>
internal static class CheckAnalyzers
{
    /// <summary>The test analyzers; the first that reads a language wins.</summary>
    public static IReadOnlyList<IStaticAnalyzer> Analyzers { get; } = [new CSharpTestAnalyzer(), new TreeSitterTestAnalyzer()];

    /// <summary>The declared-type readers for production files.</summary>
    public static IReadOnlyList<IDeclaredTypeReader> Readers { get; } = [new CSharpDeclaredTypeReader()];

    /// <summary>The fingerprint search's marker readers (Spec 033 §4.2). Declared before <see cref="Set"/>, which reads it.</summary>
    public static IReadOnlyList<IFingerprintMarkerReader> MarkerReaders { get; } = [new CSharpFingerprintMarkerReader()];

    /// <summary>Both lists, as the CLI registers them.</summary>
    public static AnalyzerSet Set { get; } = new(Analyzers, Readers);
}

/// <summary>
/// What a <see cref="DiffPipeline"/> is built with. Always <see cref="CheckAnalyzers.Set"/>; a seam
/// so an in-process test can add an analyzer that fails in ways the real ones don't.
/// </summary>
/// <param name="Analyzers">The test analyzers.</param>
/// <param name="Readers">The declared-type readers.</param>
internal sealed record AnalyzerSet(IReadOnlyList<IStaticAnalyzer> Analyzers, IReadOnlyList<IDeclaredTypeReader> Readers)
{
    /// <summary>The fingerprint search's marker readers (Spec 033 §4.2).</summary>
    public IReadOnlyList<IFingerprintMarkerReader> MarkerReaders { get; init; } = CheckAnalyzers.MarkerReaders;
}
