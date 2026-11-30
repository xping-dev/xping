// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp;

/// <summary>Reads static facts about C# tests from source.</summary>
/// <remarks>
/// TODO(spec): Roslyn syntax-tree analysis of changed test files (Specs 012–016). Until then every
/// side is not analyzed, <see cref="NotAnalyzedReason.UnsupportedLanguage"/>.
/// </remarks>
public sealed class CSharpTestAnalyzer : IStaticAnalyzer
{
    /// <inheritdoc/>
    public IReadOnlyList<string> Languages { get; } = ["csharp"];

    /// <inheritdoc/>
    public FileFacts Analyze(SourceFilePair file, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return StaticAnalysis.NotAnalyzed(file, NotAnalyzedReason.UnsupportedLanguage);
    }
}
