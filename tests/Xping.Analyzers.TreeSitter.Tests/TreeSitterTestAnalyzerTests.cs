// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Analyzers.TreeSitter.Tests;

// TODO(spec): per-language query fixtures once languages are supported (Specs 072–074).
public sealed class TreeSitterTestAnalyzerTests
{
    [Fact]
    public void SupportsNoLanguageYet() => Assert.Empty(new TreeSitterTestAnalyzer().Languages);

    [Fact]
    public void AnAddedFileHasOnlyANotAnalyzedNewSide()
    {
        SourceFilePair file = new("tests/fee.test.js", null, FileChangeStatus.Added, "javascript", null, "test('x', () => {});");

        FileFacts facts = new TreeSitterTestAnalyzer().Analyze(file, CancellationToken.None);

        Assert.Null(facts.Old);
        Assert.Equal(NotAnalyzedReason.UnsupportedLanguage, facts.New!.NotAnalyzedReason);
        Assert.Single(facts.Diagnostics);
    }
}
