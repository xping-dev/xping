// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Reporters.Json;
using Xping.Reporters.Sarif;
using Xping.Reporters.Tests.Json;
using Xping.Reporters.Tests.Sarif;
using Xping.Reporters.Tests.Text;
using Xping.Reporters.Text;

namespace Xping.Reporters.Tests.Destinations;

/// <summary>Standard output and <c>--output</c> (Spec 034 §3).</summary>
public sealed class DestinationTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("xping-destination-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    public static TheoryData<ReportFormat> Formats() => [ReportFormat.Json, ReportFormat.Text];

    private static CheckResult Full => CheckResultSamples.All["full"];

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task OutputCreatesMissingDirectories(ReportFormat format)
    {
        string path = Path.Combine(_directory, ".xping", "nested", "check.out");

        IReadOnlyList<Diagnostic> diagnostics = await Report(format, new FileDestination(path), Full);

        Assert.Empty(diagnostics);
        Assert.True(File.Exists(path));
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task OutputReplacesAnExistingFile(ReportFormat format)
    {
        string path = Path.Combine(_directory, "check.out");
        await File.WriteAllTextAsync(path, new string('x', 100_000), TestContext.Current.CancellationToken);

        Assert.Empty(await Report(format, new FileDestination(path), Full));

        byte[] written = await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal(format == ReportFormat.Json ? CheckResultJsonTests.Write(Full) : TextFile(Full), written);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task NoTempFileIsLeftBehind(ReportFormat format)
    {
        string path = Path.Combine(_directory, "check.out");
        Assert.Empty(await Report(format, new FileDestination(path), Full));
        Assert.Equal([path], Directory.GetFiles(_directory));

        // A failure: the target is a directory, so the temp file is written and the move fails.
        string occupied = Path.Combine(_directory, "occupied");
        Directory.CreateDirectory(occupied);
        Assert.NotEmpty(await Report(format, new FileDestination(occupied), Full));
        Assert.Equal([path], Directory.GetFiles(_directory));
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task AnUnwritableOutputIsXPD046(ReportFormat format)
    {
        // A file where a parent directory should be.
        await File.WriteAllTextAsync(Path.Combine(_directory, "blocker"), "a file", TestContext.Current.CancellationToken);
        string path = Path.Combine(_directory, "blocker", "check.out");
        var scrubber = new MessageScrubber(_directory, null, SecretScrubber.PatternsOnly);

        IReadOnlyList<Diagnostic> diagnostics = await Report(format, new FileDestination(path), Full, scrubber);

        Diagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Equal(DiagnosticCodes.OutputUnwritable, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.StartsWith($"cannot write {Path.Combine("blocker", "check.out")}: ", diagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(_directory, diagnostic.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task AClosedStdoutIsNotAnError(ReportFormat format)
    {
        using var stream = new ClosedStream();
        using var writer = new ClosedWriter();

        IReadOnlyList<Diagnostic> diagnostics = await Report(format, new StandardOutputDestination(stream, writer, ReportGlyphs.Unicode), Full);

        Assert.Empty(diagnostics);
    }

    [Fact]
    public void EachFormatHasItsReporter()
    {
        IReporter sarif = ReporterFactory.Create(ReportFormat.Sarif, new FileDestination("x"), MessageScrubber.PatternsOnly);

        Assert.IsType<SarifReporter>(sarif);
        Assert.Equal("sarif", sarif.Name);
        Assert.IsType<JsonReporter>(ReporterFactory.Create(ReportFormat.Json, new FileDestination("x"), MessageScrubber.PatternsOnly));
        Assert.IsType<TextReporter>(ReporterFactory.Create(ReportFormat.Text, new FileDestination("x"), MessageScrubber.PatternsOnly));
    }

    [Fact]
    public async Task SarifGoesToStdoutAsBytes()
    {
        using var stream = new MemoryStream();
        using var writer = new StringWriter();
        await writer.WriteAsync("earlier");
        CheckResult result = CheckResultSamples.All["problem2-hollowed"];

        IReadOnlyList<Diagnostic> diagnostics = await new SarifReporter(new StandardOutputDestination(stream, writer, ReportGlyphs.Unicode), MessageScrubber.PatternsOnly)
            .ReportAsync(result, TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
        Assert.Equal("earlier", writer.ToString());
        Assert.Equal(SarifFixtures.Bytes(result), stream.ToArray());
    }

    [Fact]
    public async Task SarifToAnUnwritableOutputIsXPD046()
    {
        await File.WriteAllTextAsync(Path.Combine(_directory, "blocker"), "a file", TestContext.Current.CancellationToken);
        string path = Path.Combine(_directory, "blocker", "xping.sarif");
        var scrubber = new MessageScrubber(_directory, null, SecretScrubber.PatternsOnly);

        IReadOnlyList<Diagnostic> diagnostics = await Report(ReportFormat.Sarif, new FileDestination(path), Full, scrubber);

        Diagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Equal(DiagnosticCodes.OutputUnwritable, diagnostic.Code);
        Assert.StartsWith($"cannot write {Path.Combine("blocker", "xping.sarif")}: ", diagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(_directory, diagnostic.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SarifToAFileIsTheLog()
    {
        string path = Path.Combine(_directory, "out", "xping.sarif");

        Assert.Empty(await Report(ReportFormat.Sarif, new FileDestination(path), Full));

        Assert.Equal(SarifFixtures.Bytes(Full), await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task TextOnStdoutUsesTheWriterAndItsGlyphs()
    {
        using var stream = new MemoryStream();
        using var writer = new StringWriter();
        CheckResult result = CheckResultSamples.All["problem2-hollowed"];

        await new TextReporter(new StandardOutputDestination(stream, writer, ReportGlyphs.Ascii), MessageScrubber.PatternsOnly)
            .ReportAsync(result, TestContext.Current.CancellationToken);

        Assert.Equal(0, stream.Length);
        Assert.Equal(TextFixtures.Render(result, ReportGlyphs.Ascii, DiagnosticsForm.Count), writer.ToString());
    }

    private static byte[] TextFile(CheckResult result) =>
        new UTF8Encoding(false).GetBytes(TextFixtures.Render(result, ReportGlyphs.Unicode, DiagnosticsForm.List));

    private static Task<IReadOnlyList<Diagnostic>> Report(
        ReportFormat format, ReportDestination destination, CheckResult result, MessageScrubber? scrubber = null) =>
        ReporterFactory.Create(format, destination, scrubber ?? MessageScrubber.PatternsOnly).ReportAsync(result, TestContext.Current.CancellationToken);
}
