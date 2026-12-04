// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Reporters.Json;
using Xping.Reporters.Tests.Json;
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
    public void SarifFallsBackToText()
    {
        // TODO(spec 037): the SARIF reporter replaces this.
        IReporter reporter = ReporterFactory.Create(ReportFormat.Sarif, new FileDestination("x"), MessageScrubber.PatternsOnly);

        Assert.IsType<TextReporter>(reporter);
        Assert.Equal("text", reporter.Name);
        Assert.IsType<JsonReporter>(ReporterFactory.Create(ReportFormat.Json, new FileDestination("x"), MessageScrubber.PatternsOnly));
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
