// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Reporters.Json;

namespace Xping.Reporters.Tests.Json;

public sealed class JsonReporterTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("xping-json-reporter-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task TheWriterReporterWritesWhatTheWriterWrites()
    {
        CheckResult result = CheckResultSamples.All["full"];
        using var output = new StringWriter();

        IReadOnlyList<Diagnostic> diagnostics = await JsonReporter.ToWriter(output).ReportAsync(result, TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
        Assert.Equal(Encoding.UTF8.GetString(CheckResultJsonTests.Write(result)), output.ToString());
    }

    [Fact]
    public async Task TheFileReporterWritesWhatTheWriterWritesAndReplacesTheFile()
    {
        CheckResult result = CheckResultSamples.All["full"];
        string path = Path.Combine(_directory, "result.json");
        await File.WriteAllTextAsync(path, new string('x', 100_000), TestContext.Current.CancellationToken);

        IReadOnlyList<Diagnostic> diagnostics = await JsonReporter.ToFile(path).ReportAsync(result, TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
        Assert.Equal(CheckResultJsonTests.Write(result), await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AModelTheWriterRefusesLeavesNoFile()
    {
        string path = Path.Combine(_directory, "result.json");

        await Assert.ThrowsAsync<ArgumentException>(
            () => JsonReporter.ToFile(path).ReportAsync(Refused(), TestContext.Current.CancellationToken));

        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task AModelTheWriterRefusesLeavesAnExistingFileAlone()
    {
        string path = Path.Combine(_directory, "result.json");
        await File.WriteAllTextAsync(path, "previous", TestContext.Current.CancellationToken);

        await Assert.ThrowsAsync<ArgumentException>(
            () => JsonReporter.ToFile(path).ReportAsync(Refused(), TestContext.Current.CancellationToken));

        Assert.Equal("previous", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task AModelTheWriterRefusesWritesNothingToTheWriter()
    {
        using var output = new StringWriter();

        await Assert.ThrowsAsync<ArgumentException>(
            () => JsonReporter.ToWriter(output).ReportAsync(Refused(), TestContext.Current.CancellationToken));

        Assert.Empty(output.ToString());
    }

    [Fact]
    public async Task AnUnwritablePathIsAnOutputUnwritableDiagnostic()
    {
        string path = Path.Combine(_directory, "missing", "result.json");

        IReadOnlyList<Diagnostic> diagnostics = await JsonReporter.ToFile(path)
            .ReportAsync(CheckResultSamples.All["full"], TestContext.Current.CancellationToken);

        Diagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Equal(DiagnosticCodes.OutputUnwritable, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Contains($"cannot write {path}", diagnostic.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(path));
    }

    // A finding at off is a bug in the builder; the writer throws on it (CheckResultJsonTests.AFindingAtOffIsRefused).
    private static CheckResult Refused() =>
        CheckResultJsonTests.Minimal() with
        {
            Findings = [CheckResultSamples.All["no-history"].Findings[0] with { Level = PolicyLevel.Off }],
        };
}
