// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Core.Tests.Facts;

public sealed class StaticAnalysisTests
{
    [Theory]
    [InlineData(ContentOmitted.TooLarge, NotAnalyzedReason.TooLarge)]
    [InlineData(ContentOmitted.FileCap, NotAnalyzedReason.FileCap)]
    [InlineData(ContentOmitted.Binary, NotAnalyzedReason.ParseError)]
    [InlineData(ContentOmitted.NotNeeded, NotAnalyzedReason.UnsupportedLanguage)]
    public void AnOmittedPairIsNotAnalyzedWithItsReason(ContentOmitted omitted, NotAnalyzedReason reason)
    {
        SourceFilePair file = new("tests/CartTests.cs", null, FileChangeStatus.Modified, "csharp", null, null, omitted, OmittedSides.Both);
        RecordingAnalyzer analyzer = new();

        FileFacts facts = StaticAnalysis.Run(analyzer, file, CancellationToken.None);

        Assert.Equal(StaticAnalysis.ForOmitted(file), facts, FactsEquality);
        Assert.Empty(analyzer.Seen);
        Assert.Equal(reason, facts.Old!.NotAnalyzedReason);
        Assert.Equal(reason, facts.New!.NotAnalyzedReason);
        Assert.Equal(
            [StaticAnalysis.FileNotAnalyzed(file.Path, "old", reason), StaticAnalysis.FileNotAnalyzed(file.Path, "new", reason)],
            facts.Diagnostics);
    }

    [Fact]
    public void AnAddedOmittedFileHasOnlyANewSide()
    {
        SourceFilePair file = new("tests/CartTests.cs", null, FileChangeStatus.Added, "java", null, null, ContentOmitted.NotNeeded, OmittedSides.Both);

        FileFacts facts = StaticAnalysis.ForOmitted(file);

        Assert.Null(facts.Old);
        Assert.Equal(NotAnalyzedReason.UnsupportedLanguage, facts.New!.NotAnalyzedReason);
        Assert.Single(facts.Diagnostics);
    }

    [Fact]
    public void TheAnalyzerSeesOnlyTheSideWithText()
    {
        SourceFilePair file = new(
            "tests/New/CartTests.cs", "tests/Old/CartTests.cs", FileChangeStatus.Renamed, "csharp",
            "class Old {}", null, ContentOmitted.TooLarge, OmittedSides.New);
        RecordingAnalyzer analyzer = new();

        FileFacts facts = StaticAnalysis.Run(analyzer, file, CancellationToken.None);

        SourceFilePair seen = Assert.Single(analyzer.Seen);
        Assert.Equal(("tests/Old/CartTests.cs", (string?)null, FileChangeStatus.Deleted, "class Old {}", (string?)null), (seen.Path, seen.OldPath, seen.Status, seen.OldText, seen.NewText));
        Assert.Null(seen.Omitted);

        Assert.Equal(("tests/New/CartTests.cs", "tests/Old/CartTests.cs", FileChangeStatus.Renamed), (facts.Path, facts.OldPath, facts.Status));
        Assert.Equal(SideAnalysis.Analyzed, facts.Old!.Analysis);
        Assert.Equal(NotAnalyzedReason.TooLarge, facts.New!.NotAnalyzedReason);
        Assert.Equal([StaticAnalysis.FileNotAnalyzed(file.Path, "new", NotAnalyzedReason.TooLarge)], facts.Diagnostics);
    }

    [Fact]
    public void AnOmittedOldSideLeavesTheNewSideToTheAnalyzer()
    {
        SourceFilePair file = new("tests/CartTests.cs", null, FileChangeStatus.Modified, "csharp", null, "class New {}", ContentOmitted.Binary, OmittedSides.Old);
        RecordingAnalyzer analyzer = new();

        FileFacts facts = StaticAnalysis.Run(analyzer, file, CancellationToken.None);

        SourceFilePair seen = Assert.Single(analyzer.Seen);
        Assert.Equal((FileChangeStatus.Added, (string?)null, "class New {}"), (seen.Status, seen.OldText, seen.NewText));
        Assert.Equal(NotAnalyzedReason.ParseError, facts.Old!.NotAnalyzedReason);
        Assert.Equal(SideAnalysis.Analyzed, facts.New!.Analysis);
        Assert.Equal(FileChangeStatus.Modified, facts.Status);
    }

    [Fact]
    public void ForOmittedNeedsAnOmission() =>
        Assert.Throws<ArgumentException>(() => StaticAnalysis.ForOmitted(new("a.cs", null, FileChangeStatus.Added, "csharp", null, "x")));

    private static readonly IEqualityComparer<FileFacts> FactsEquality = EqualityComparer<FileFacts>.Create(
        (a, b) => FactsJson.Write(new ChangeSetFacts { Files = [a!] }) == FactsJson.Write(new ChangeSetFacts { Files = [b!] }));

    private sealed class RecordingAnalyzer : IStaticAnalyzer
    {
        public List<SourceFilePair> Seen { get; } = [];

        public IReadOnlyList<string> Languages => ["csharp"];

        public FileFacts Analyze(SourceFilePair file, CancellationToken cancellationToken)
        {
            Seen.Add(file);
            FactsSide analyzed = new() { Analysis = SideAnalysis.Analyzed };
            return new FileFacts
            {
                Path = file.Path,
                OldPath = file.OldPath,
                Status = file.Status,
                Language = file.Language,
                Old = file.Status == FileChangeStatus.Added ? null : analyzed,
                New = file.Status == FileChangeStatus.Deleted ? null : analyzed,
            };
        }
    }
}
