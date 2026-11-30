// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Tests;

// TODO(spec): rule fixtures once the Roslyn analyzer exists (Specs 012–016).
public sealed class CSharpTestAnalyzerTests
{
    [Fact]
    public void ReadsCSharp() => Assert.Equal(["csharp"], new CSharpTestAnalyzer().Languages);

    [Fact]
    public void AnalyzesNothingYet()
    {
        SourceFilePair file = new("tests/FeeTests.cs", null, FileChangeStatus.Modified, "csharp", "class A {}", "class B {}");

        FileFacts facts = new CSharpTestAnalyzer().Analyze(file, CancellationToken.None);

        Assert.All([facts.Old!, facts.New!], side =>
        {
            Assert.Equal(SideAnalysis.NotAnalyzed, side.Analysis);
            Assert.Equal(NotAnalyzedReason.UnsupportedLanguage, side.NotAnalyzedReason);
            Assert.Empty(side.Tests);
        });
        Assert.Equal(2, facts.Diagnostics.Count);
    }
}
