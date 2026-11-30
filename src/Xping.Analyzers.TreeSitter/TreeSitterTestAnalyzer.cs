// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Analyzers.TreeSitter;

/// <summary>Reads static facts about tests in languages other than C#.</summary>
/// <remarks>
/// TODO(spec): per-language tree-sitter queries (Specs 072–074); evaluate TreeSitter.DotNet. Until
/// then it reads no language and every side is not analyzed.
/// </remarks>
public sealed class TreeSitterTestAnalyzer : IStaticAnalyzer
{
    /// <inheritdoc/>
    public IReadOnlyList<string> Languages { get; } = [];

    /// <inheritdoc/>
    public FileFacts Analyze(SourceFilePair file, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return StaticAnalysis.NotAnalyzed(file, NotAnalyzedReason.UnsupportedLanguage);
    }
}
