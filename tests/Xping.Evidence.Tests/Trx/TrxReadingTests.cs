// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Xping.Core.Diagnostics;
using Xping.Session.Models;
using Xping.Session.Serialization;
using Xping.Testing;

namespace Xping.Evidence.Tests.Trx;

/// <summary>Recognizing and reading a TRX file safely (Spec 021 §4).</summary>
public sealed partial class TrxReadingTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("xping-trx-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    public static TheoryData<string> Reports() => [.. TrxSamples.Reports()];

    [Theory]
    [MemberData(nameof(Reports))]
    public void ATestRunRootIsRecognized(string report) =>
        Assert.True(TrxSamples.Importer.CanRead(TrxSamples.PathOf(report), Head(TrxSamples.PathOf(report))));

    [Theory]
    [InlineData("results/junit/generic/basic.xml")]
    [InlineData("results/trx/invalid/junit-root.trx")]
    [InlineData("results/trx/vstest-nunit4/cart.junit.xml")]
    [InlineData("sessions/v1/minimal.json")]
    [InlineData("results/trx/generic/basic.session.json")]
    public void JUnitAndSessionsAreNotTrx(string sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        string path = RepositoryPaths.Combine(["samples", .. sample.Split('/')]);

        Assert.False(TrxSamples.Importer.CanRead(path, Head(path)));
    }

    [Fact]
    public void CanReadNeverThrows()
    {
        byte[] report = File.ReadAllBytes(TrxSamples.PathOf("generic/basic.trx"));

        Assert.False(TrxSamples.Importer.CanRead("x.trx", ReadOnlyMemory<byte>.Empty));
        Assert.False(TrxSamples.Importer.CanRead("x.trx", new byte[] { 0x00, 0xFF, 0xFE, 0x13, 0x37, 0x80, 0x81 }));
        Assert.False(TrxSamples.Importer.CanRead("x.trx", Encoding.UTF8.GetBytes("text before <TestRun>")));

        // Cut inside the leading comment.
        Assert.False(TrxSamples.Importer.CanRead("x.trx", report.AsMemory(0, 60)));
    }

    public static TheoryData<string> Invalid() => [.. TrxSamples.Invalid().Where(f => !f.EndsWith("junit-root.trx", StringComparison.Ordinal))];

    [Theory]
    [MemberData(nameof(Invalid))]
    public async Task MalformedTrxGivesXPD002WithLineAndColumnAndNoSession(string report)
    {
        string[] lines = await File.ReadAllLinesAsync(TrxSamples.PathOf(report), TestContext.Current.CancellationToken);
        Match expect = Expectation().Match(lines[0]);
        Assert.True(expect.Success, report + " has no expect line.");

        ImportResult result = await TrxSamples.ImportAsync(report);

        Assert.Empty(result.Sessions);
        Assert.True(result.HasErrors);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCodes.InputUnreadable, diagnostic.Code);
        Assert.Equal(TrxSamples.PathOf(report), diagnostic.File);
        Assert.Equal(int.Parse(expect.Groups["line"].Value, CultureInfo.InvariantCulture), diagnostic.Line);
        Assert.Equal(int.Parse(expect.Groups["column"].Value, CultureInfo.InvariantCulture), diagnostic.Column);
    }

    [Fact]
    public async Task AJUnitRootGivesWrongRootXPD001()
    {
        ImportResult result = await TrxSamples.ImportAsync("invalid/junit-root.trx");

        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCodes.InputFormatUnknown, diagnostic.Code);
        Assert.Equal("The file's root is testsuites; this importer reads TestRun.", diagnostic.Message);
        Assert.Empty(result.Sessions);
    }

    [Fact]
    public async Task AnOrderedTestGivesXPD004()
    {
        ImportResult result = await TrxSamples.ImportAsync("generic/definitions.trx");

        // Once for the ordered test, not for the result it holds; the next result is still read.
        Diagnostic ordered = Assert.Single(result.Diagnostics, d => d.Message.Contains("TestResultAggregation", StringComparison.Ordinal));
        Assert.Equal("Result 6 was skipped: its kind, TestResultAggregation, is not read.", ordered.Message);
        Assert.Equal(DiagnosticCodes.ExecutionSkipped, ordered.Code);
        Assert.Equal(20, ordered.Line);
        Assert.Single(TrxSamples.Named(Assert.Single(result.Sessions), "AfterTheOrderedTest"));
        Assert.Single(TrxSamples.Named(result.Sessions[0], "AddsAnItem"));
    }

    [Fact]
    public async Task AnExternalEntityIsNeverResolved()
    {
        ImportResult result = await TrxSamples.ImportAsync("invalid/external-entity.trx");

        Assert.Empty(result.Sessions);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Contains("undeclared entity", diagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("planted-secret", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OutputComputerNameAndRunUserNeverReachTheSession()
    {
        string report = await File.ReadAllTextAsync(TrxSamples.PathOf("generic/definitions.trx"), TestContext.Current.CancellationToken);
        Assert.True(PlantedSecret().Count(report) > 10);

        ImportResult result = await TrxSamples.ImportAsync("generic/definitions.trx");

        Assert.DoesNotContain("planted-secret", SessionDocument.Write(Assert.Single(result.Sessions)), StringComparison.Ordinal);
        Assert.All(result.Diagnostics, d => Assert.DoesNotContain("planted-secret", d.Message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task DeeplyNestedInnerResultsAreReadWithoutRecursion()
    {
        const int Depth = 10_000;
        const string Id = "00000000-0000-4000-8000-000000000001";
        StringBuilder xml = new("<TestRun><Results>");
        for (int i = 0; i < Depth; i++)
            xml.Append("<UnitTestResult testId=\"").Append(Id).Append("\" testName=\"Deep\" outcome=\"Passed\"><InnerResults>");
        xml.Append("<UnitTestResult testName=\"Deep\" outcome=\"Passed\"/>");
        for (int i = 0; i < Depth; i++)
            xml.Append("</InnerResults></UnitTestResult>");
        xml.Append("</Results><TestDefinitions><UnitTest id=\"").Append(Id).Append("\"><TestMethod className=\"Acme.Deep\" name=\"Deep\"/></UnitTest></TestDefinitions></TestRun>");
        string path = Path.Combine(_directory, "deep.trx");
        await File.WriteAllTextAsync(path, xml.ToString(), TestContext.Current.CancellationToken);

        ImportResult result = await TrxSamples.Importer.ImportAsync(path, TrxSamples.Context(), TestContext.Current.CancellationToken);

        Assert.Equal("Acme.Deep.Deep", Assert.Single(Assert.Single(result.Sessions).Executions).Identity.FullyQualifiedName);
    }

    [Fact]
    public async Task OneFileIsOneSessionWithADerivedId()
    {
        TestSession session = await TrxSamples.SessionAsync("generic/basic.trx");

        Assert.Equal(new SessionProducer(SessionProducer.ImportTrx, "0.0.0-test"), session.Producer);
        Assert.NotEqual("5b0c1d2e-0000-4000-8000-000000000001", session.SessionId.ToString());
        Assert.Null(session.Run);
        Assert.Equal("linux-x64/test", session.Environment!.Key);
    }

    private static ReadOnlyMemory<byte> Head(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        return bytes.AsMemory(0, Math.Min(bytes.Length, 4096));
    }

    [GeneratedRegex(@"^<!-- expect: XPD002 (?<line>\d+):(?<column>\d+) -->$")]
    private static partial Regex Expectation();

    [GeneratedRegex("planted-secret")]
    private static partial Regex PlantedSecret();
}
