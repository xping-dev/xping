// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Evidence.Results;
using Xping.Evidence.Tests.JUnit;
using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Builders;

namespace Xping.Evidence.Tests.Results;

/// <summary>The frame every XML importer shares (Spec 020 §11).</summary>
public sealed class ResultImportTests : IDisposable
{
    private static readonly SessionProducer Producer = new("xping-import-test", "0.0.0-test");

    private readonly string _directory = Directory.CreateTempSubdirectory("xping-result-import-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public async Task TheSessionIdIsDerivedFromTheBytesTheReaderReads()
    {
        string path = await WriteAsync("a.xml", "<r>one</r>");
        byte[] seen = [];

        ImportResult result = await ResultImport.RunAsync(path, JUnitSamples.Context(), Producer, (stream, session, diagnostics, _) =>
        {
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            seen = copy.ToArray();
            session.AddExecution(Execution("Acme.T.One"));
            return null;
        }, TestContext.Current.CancellationToken);

        TestSession built = Assert.Single(result.Sessions);
        Assert.Equal(await File.ReadAllBytesAsync(path, TestContext.Current.CancellationToken), seen);
        Assert.Equal(SessionIds.Derive(seen, 0, JUnitSamples.Context()), built.SessionId);
        Assert.Equal(Producer, built.Producer);
        Assert.Equal(TestSessionState.Complete, built.State);
        Assert.Equal("linux-x64/test", built.Environment!.Key);
    }

    [Fact]
    public async Task TheReadersDiagnosticsComeFirstThenXPD006ThenXPD005()
    {
        string path = await WriteAsync("b.xml", "<r/>");

        ImportResult result = await ResultImport.RunAsync(path, JUnitSamples.Context(), Producer, (_, session, diagnostics, _) =>
        {
            diagnostics.Add(ImportDiagnostics.TestcaseSkipped(path, 0, "it has no name.", 1));
            session.AddExecution(Execution("Acme.T.Same", "Same(1)"));
            session.AddExecution(Execution("Acme.T.Same", "Same(1)"));
            return null;
        }, TestContext.Current.CancellationToken);

        Assert.Equal(
            [DiagnosticCodes.ExecutionSkipped, DiagnosticCodes.CaseIdUnsafe, DiagnosticCodes.TestsWithoutFingerprint],
            result.Diagnostics.Select(d => d.Code));
    }

    [Fact]
    public async Task AnErrorFromTheReaderGivesNoSession()
    {
        string path = await WriteAsync("c.xml", "<r/>");

        ImportResult result = await ResultImport.RunAsync(
            path,
            JUnitSamples.Context(),
            Producer,
            (_, _, _, _) => ImportDiagnostics.WrongRoot(path, "x", "r"),
            TestContext.Current.CancellationToken);

        Assert.Empty(result.Sessions);
        Assert.Equal(DiagnosticCodes.InputFormatUnknown, Assert.Single(result.Diagnostics).Code);
    }

    [Fact]
    public async Task AnInputExceptionIsADiagnosticWithItsColumn()
    {
        string path = await WriteAsync("d.xml", "<r>\n  <a></b>\n</r>");

        ImportResult result = await ResultImport.RunAsync(path, JUnitSamples.Context(), Producer, (stream, _, _, _) =>
        {
            using var reader = ResultXml.CreateReader(stream);
            while (reader.Read())
            {
            }

            return null;
        }, TestContext.Current.CancellationToken);

        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal((DiagnosticCodes.InputUnreadable, 2, 8), (diagnostic.Code, diagnostic.Line, diagnostic.Column));
        Assert.Empty(result.Sessions);
    }

    [Fact]
    public async Task ABugIsRethrownAndACancellationToo()
    {
        string path = await WriteAsync("e.xml", "<r/>");

        await Assert.ThrowsAsync<NotImplementedException>(() => ResultImport.RunAsync(
            path, JUnitSamples.Context(), Producer, (_, _, _, _) => throw new NotImplementedException(), TestContext.Current.CancellationToken));

        using CancellationTokenSource cancelled = new();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ResultImport.RunAsync(
            path, JUnitSamples.Context(), Producer, (_, _, _, _) => null, cancelled.Token));
    }

    private static Session.Models.Executions.TestExecution Execution(string runName, string? displayName = null) =>
        new TestExecutionBuilder()
            .WithIdentity(ResultIdentities.Builder(new ResultName(runName, MethodRecovered: true), displayName, DisplayNameEscaping.None, null).Build())
            .WithOutcome(Session.Models.Executions.TestOutcome.Passed)
            .Build();

    private async Task<string> WriteAsync(string name, string content)
    {
        string path = Path.Combine(_directory, name);
        await File.WriteAllTextAsync(path, content, TestContext.Current.CancellationToken);
        return path;
    }
}
