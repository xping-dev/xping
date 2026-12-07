// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.Json;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Reporters.Json;
using Xping.Reporters.Tests.Destinations;
using Xping.Reporters.Text;

namespace Xping.Reporters.Tests.Json;

public sealed class JsonReporterTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("xping-json-reporter-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    public static TheoryData<string> Goldens() => [.. CheckResultSamples.All.Keys.Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Goldens))]
    public async Task TheJsonReporterWritesTheGoldensByteForByte(string name)
    {
        byte[] expected = await File.ReadAllBytesAsync(CheckResultSamples.PathOf(name), TestContext.Current.CancellationToken);
        CheckResult result = CheckResultSamples.All[name];

        using var stdout = new MemoryStream();
        using var writer = new StringWriter();
        Assert.Empty(await new JsonReporter(Stdout(stdout, writer), MessageScrubber.PatternsOnly).ReportAsync(result, TestContext.Current.CancellationToken));
        Assert.Equal(expected, stdout.ToArray());
        Assert.Empty(writer.ToString());

        string path = Path.Combine(_directory, name + ".json");
        Assert.Empty(await new JsonReporter(new FileDestination(path), MessageScrubber.PatternsOnly).ReportAsync(result, TestContext.Current.CancellationToken));
        Assert.Equal(expected, await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task JsonNeverGoesThroughTheTextWriter()
    {
        using var stdout = new MemoryStream();
        using var writer = new ThrowingWriter();

        IReadOnlyList<Diagnostic> diagnostics = await new JsonReporter(Stdout(stdout, writer), MessageScrubber.PatternsOnly)
            .ReportAsync(CheckResultSamples.All["full"], TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
        Assert.Equal(CheckResultJsonTests.Write(CheckResultSamples.All["full"]), stdout.ToArray());
    }

    [Fact]
    public async Task EarlierOutputIsFlushedFirst()
    {
        using var stdout = new MemoryStream();
        using var writer = new StreamWriter(stdout, new UTF8Encoding(false), leaveOpen: true);
        await writer.WriteAsync("earlier\n");

        await new JsonReporter(Stdout(stdout, writer), MessageScrubber.PatternsOnly)
            .ReportAsync(CheckResultSamples.All["batch"], TestContext.Current.CancellationToken);

        byte[] json = CheckResultJsonTests.Write(CheckResultSamples.All["batch"]);
        Assert.Equal([.. "earlier\n"u8.ToArray(), .. json], stdout.ToArray());
    }

    [Fact]
    public async Task TheHostileClaimStaysValidJson()
    {
        CheckResult result = CheckResultSamples.All["hostile-claim"];
        using var stdout = new MemoryStream();

        await new JsonReporter(Stdout(stdout, TextWriter.Null), MessageScrubber.PatternsOnly).ReportAsync(result, TestContext.Current.CancellationToken);

        using JsonDocument document = JsonDocument.Parse(stdout.ToArray());
        string message = document.RootElement.GetProperty("findings")[0].GetProperty("message").GetString()!;
        Assert.Equal(result.Findings[0].Message, message);
        Assert.Contains("``flaky `x` <script>alert(1)</script> [x](http://evil.example) @team **bold** !``", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AModelTheWriterRefusesLeavesNoFile()
    {
        string path = Path.Combine(_directory, "result.json");

        await Assert.ThrowsAsync<ArgumentException>(
            () => new JsonReporter(new FileDestination(path), MessageScrubber.PatternsOnly).ReportAsync(Refused(), TestContext.Current.CancellationToken));

        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task AModelTheWriterRefusesLeavesAnExistingFileAlone()
    {
        string path = Path.Combine(_directory, "result.json");
        await File.WriteAllTextAsync(path, "previous", TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<ArgumentException>(
            () => new JsonReporter(new FileDestination(path), MessageScrubber.PatternsOnly).ReportAsync(Refused(), TestContext.Current.CancellationToken));

        Assert.Equal("previous", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AModelTheWriterRefusesWritesNothingToStdout()
    {
        using var stdout = new MemoryStream();

        await Assert.ThrowsAsync<ArgumentException>(
            () => new JsonReporter(Stdout(stdout, TextWriter.Null), MessageScrubber.PatternsOnly).ReportAsync(Refused(), TestContext.Current.CancellationToken));

        Assert.Equal(0, stdout.Length);
    }

    private static StandardOutputDestination Stdout(Stream stream, TextWriter writer) => new(stream, writer, ReportGlyphs.Unicode);

    // A finding at off is a bug in the builder; the writer throws on it (CheckResultJsonTests.AFindingAtOffIsRefused).
    private static CheckResult Refused() =>
        CheckResultJsonTests.Minimal() with
        {
            Findings = [CheckResultSamples.All["no-history"].Findings[0] with { Level = PolicyLevel.Off }],
        };
}
