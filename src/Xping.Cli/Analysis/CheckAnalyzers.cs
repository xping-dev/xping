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
}
