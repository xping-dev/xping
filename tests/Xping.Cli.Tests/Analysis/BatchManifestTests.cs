// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Cli.Analysis;
using Xping.Core.Diagnostics;

namespace Xping.Cli.Tests.Analysis;

/// <summary>The <c>analyze</c> manifest (Spec 027 §4).</summary>
public sealed class BatchManifestTests : IDisposable
{
    private const string Head = "9c1e";

    private readonly string _directory = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "xping-manifest-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string Write(string text)
    {
        string path = Path.Combine(_directory, "manifest.jsonl");
        File.WriteAllText(path, text, new UTF8Encoding(false));
        return path;
    }

    private static string Line(string id, string extra = "") =>
        $$"""{"id":"{{id}}","repo":"clones/{{id}}","base":"3f2b","head":"{{Head}}"{{extra}}}""";

    private (IReadOnlyList<BatchTuple> Tuples, IReadOnlyList<Diagnostic> Diagnostics) Read(params string[] lines) =>
        BatchManifest.Read(Write(string.Join('\n', lines) + "\n"));

    private static Diagnostic Single(IReadOnlyList<Diagnostic> diagnostics)
    {
        Diagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Equal(DiagnosticCodes.BatchManifestInvalid, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        return diagnostic;
    }

    [Fact]
    public void AValidManifestReads()
    {
        var (tuples, diagnostics) = Read(
            Line("dotnet-runtime-101234", ""","agent":true,"title":"Fix flaky timeout","description":"Longer text" """),
            Line("second"));

        Assert.Empty(diagnostics);
        Assert.Equal(2, tuples.Count);
        BatchTuple first = tuples[0];
        Assert.Equal(1, first.Line);
        Assert.Equal("dotnet-runtime-101234", first.Id);
        Assert.Equal("3f2b", first.Base);
        Assert.Equal(Head, first.Head);
        Assert.True(first.Agent);
        Assert.Equal("Fix flaky timeout", first.Title);
        Assert.Equal("Longer text", first.Description);
        Assert.Equal("clones/dotnet-runtime-101234", first.RepoAsWritten);

        BatchTuple second = tuples[1];
        Assert.Equal(2, second.Line);
        Assert.False(second.Agent);
        Assert.Null(second.Title);
        Assert.Null(second.Description);
    }

    [Fact]
    public void RelativeRepoPathsAreRelativeToTheManifest()
    {
        string absolute = Path.Combine(Path.GetTempPath(), "elsewhere");
        var (tuples, _) = Read(
            Line("relative"),
            $$"""{"id":"absolute","repo":{{System.Text.Json.JsonSerializer.Serialize(absolute)}},"base":"a","head":"b"}""");

        Assert.Equal(Path.Combine(_directory, "clones", "relative"), tuples[0].Repo);
        Assert.Equal(Path.GetFullPath(absolute), tuples[1].Repo);
    }

    [Fact]
    public void BlankLinesAreSkipped()
    {
        var (tuples, diagnostics) = BatchManifest.Read(Write("\n" + Line("one") + "\r\n   \n\n" + Line("two")));

        Assert.Empty(diagnostics);
        Assert.Equal([2, 5], tuples.Select(t => t.Line));
    }

    [Fact]
    public void AnUnknownPropertyIsInvalid()
    {
        var (tuples, diagnostics) = Read("""{"id":"x","repo":"r","base":"a","head":"b","haed":"c"}""");

        Assert.Empty(tuples);
        Diagnostic diagnostic = Single(diagnostics);
        Assert.Equal(1, diagnostic.Line);
        Assert.Contains("'haed'", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AMissingHeadIsInvalid()
    {
        var (tuples, diagnostics) = Read("""{"id":"x","repo":"r","base":"a"}""");

        Assert.Empty(tuples);
        Assert.Contains("'head'", Single(diagnostics).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"id":"x","repo":"r","base":"a","head":"b","agent":"yes"}""")]
    [InlineData("""{"id":"x","repo":"r","base":"a","head":7}""")]
    [InlineData("""{"id":"x","repo":"r","base":"","head":"b"}""")]
    [InlineData("""{"id":"x","repo":"r","base":"a","head":"b","title":["t"]}""")]
    [InlineData("""["x"]""")]
    [InlineData("""{"id":"x",""")]
    [InlineData("""{"id":"x","id":"y","repo":"r","base":"a","head":"b"}""")]
    public void AWrongTypeOrShapeIsInvalid(string line)
    {
        var (tuples, diagnostics) = Read(line);

        Assert.Empty(tuples);
        Assert.Equal(1, Single(diagnostics).Line);
    }

    [Theory]
    [InlineData("../x")]
    [InlineData(".x")]
    [InlineData("-x")]
    [InlineData("a/b")]
    [InlineData("a b")]
    [InlineData("x\n")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void ABadIdIsInvalid(string id)
    {
        string line = $$"""{"id":{{System.Text.Json.JsonSerializer.Serialize(id)}},"repo":"r","base":"a","head":"b"}""";

        var (tuples, diagnostics) = Read(line);

        Assert.Empty(tuples);
        Assert.Contains("is not allowed", Single(diagnostics).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("nul")]
    [InlineData("Com1")]
    [InlineData("LPT9.json")]
    [InlineData("aux.x.y")]
    public void AWindowsDeviceNameIsNotAnId(string id)
    {
        Assert.False(BatchManifest.IsSafeId(id));
    }

    [Theory]
    [InlineData("a")]
    [InlineData("CONSOLE")]
    [InlineData("COM10")]
    [InlineData("LPT0")]
    [InlineData("x.CON")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void SafeIdsAreAllowed(string id)
    {
        Assert.True(BatchManifest.IsSafeId(id));
    }

    [Fact]
    public void IdsThatDifferOnlyInCaseClash()
    {
        var (tuples, diagnostics) = Read(Line("Repo-1"), Line("other"), Line("repo-1"));

        Assert.Empty(tuples);
        Diagnostic diagnostic = Single(diagnostics);
        Assert.Equal(3, diagnostic.Line);
        Assert.Contains("line 1", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ARepeatedIdIsReportedEvenWhenItsFirstLineHasAnotherProblem()
    {
        var (tuples, diagnostics) = Read("""{"id":"a","repo":"r","base":"x"}""", Line("a"));

        Assert.Empty(tuples);
        Assert.Equal([1, 2], diagnostics.Select(d => d.Line!.Value));
        Assert.Contains("'head'", diagnostics[0].Message, StringComparison.Ordinal);
        Assert.Contains("line 1", diagnostics[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryProblemIsReportedWithItsLine()
    {
        var (tuples, diagnostics) = Read(
            Line("good"),
            """{"id":"x","repo":"r","base":"a"}""",
            "",
            "not json",
            Line("fine"),
            """{"id":"../up","repo":"r","base":"a","head":"b","extra":1}""");

        Assert.Empty(tuples);
        Assert.All(diagnostics, d => Assert.Equal(DiagnosticCodes.BatchManifestInvalid, d.Code));
        Assert.Equal([2, 4, 6, 6], diagnostics.Select(d => d.Line!.Value));
        Assert.All(diagnostics, d => Assert.Equal(Path.Combine(_directory, "manifest.jsonl"), d.File));
    }

    [Fact]
    public void DiagnosticsNameTheFileAsGiven()
    {
        string path = Write("nope\n");

        var (_, diagnostics) = BatchManifest.Read(path, "study/manifest.jsonl");

        Assert.Equal("study/manifest.jsonl", Single(diagnostics).File);
    }

    [Fact]
    public void ATooLargeManifestIsInvalid()
    {
        string path = Path.Combine(_directory, "big.jsonl");
        using (FileStream stream = File.Create(path))
            stream.SetLength(BatchManifest.MaxBytes + 1);

        var (tuples, diagnostics) = BatchManifest.Read(path);

        Assert.Empty(tuples);
        Assert.Contains("64 MiB", Single(diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TooManyTuplesAreInvalid()
    {
        StringBuilder text = new();
        for (int i = 0; i <= BatchManifest.MaxTuples; i++)
            text.Append("{\"id\":\"t").Append(i).Append("\",\"repo\":\"r\",\"base\":\"a\",\"head\":\"b\"}\n");

        var (tuples, diagnostics) = BatchManifest.Read(Write(text.ToString()));

        Assert.Empty(tuples);
        Assert.Contains("100000", Single(diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AMissingManifestIsInvalid()
    {
        var (tuples, diagnostics) = BatchManifest.Read(Path.Combine(_directory, "absent.jsonl"));

        Assert.Empty(tuples);
        Assert.Null(Single(diagnostics).Line);
    }

    [Fact]
    public void AManifestThatIsNotUtf8IsInvalid()
    {
        string path = Path.Combine(_directory, "latin1.jsonl");
        File.WriteAllBytes(path, [.. Encoding.UTF8.GetBytes("""{"id":"x","repo":"r","base":"a","head":"b","title":" """), 0xE9, (byte)'"', (byte)'}', (byte)'\n']);

        var (tuples, diagnostics) = BatchManifest.Read(path);

        Assert.Empty(tuples);
        Assert.Contains("UTF-8", Single(diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void TitleAndDescriptionAreCutLikeSpec008()
    {
        // A surrogate pair straddles each limit: the cut keeps neither half.
        string title = new string('t', 1023) + "😀" + "tail";
        string description = new string('d', 65535) + "😀" + "tail";
        string line = Line(
            "cut",
            $$""","title":{{System.Text.Json.JsonSerializer.Serialize(title)}},"description":{{System.Text.Json.JsonSerializer.Serialize(description)}}""");

        var (tuples, diagnostics) = Read(line);

        Assert.Empty(diagnostics);
        Assert.Equal(new string('t', 1023), tuples[0].Title);
        Assert.Equal(new string('d', 65535), tuples[0].Description);
    }

    [Fact]
    public void NullOptionalPropertiesAreAbsent()
    {
        var (tuples, diagnostics) = Read(Line("n", ""","agent":null,"title":null,"description":null"""));

        Assert.Empty(diagnostics);
        Assert.False(tuples[0].Agent);
        Assert.Null(tuples[0].Title);
        Assert.Null(tuples[0].Description);
    }
}
