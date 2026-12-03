// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.RegularExpressions;
using Xping.Core.Diagnostics;
using Xping.Session.Models;
using Xping.Session.Serialization;
using Xping.Testing;

namespace Xping.Evidence.Tests.JUnit;

/// <summary>Recognizing and reading a JUnit file safely (Spec 020 §4).</summary>
public sealed partial class JUnitReadingTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("xping-junit-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Theory]
    [InlineData("generic/gitlab.xml")]
    [InlineData("generic/times.xml")]
    [InlineData("junitxml-logger/nunit4.xml")]
    [InlineData("xunit/v2-console.xml")]
    [InlineData("xunit/v3-retry-1.xml")]
    [InlineData("invalid/external-entity.xml")]
    public void TestsuitesAndTestsuiteRootsAreRecognized(string report) =>
        Assert.True(JUnitSamples.Importer.CanRead(JUnitSamples.PathOf(report), Head(JUnitSamples.PathOf(report))));

    [Theory]
    [InlineData("results/trx/generic/basic.trx")]
    [InlineData("results/junit/invalid/trx-root.xml")]
    [InlineData("sessions/v1/minimal.json")]
    [InlineData("results/junit/generic/basic.session.json")]
    [InlineData("config/full.xping.yml")]
    public void TrxSessionsAndOtherXmlAreNotJUnit(string sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        string path = RepositoryPaths.Combine(["samples", .. sample.Split('/')]);

        Assert.False(JUnitSamples.Importer.CanRead(path, Head(path)));
    }

    [Fact]
    public void CanReadNeverThrows()
    {
        byte[] report = File.ReadAllBytes(JUnitSamples.PathOf("generic/gitlab.xml"));

        Assert.False(JUnitSamples.Importer.CanRead("x.xml", ReadOnlyMemory<byte>.Empty));
        Assert.False(JUnitSamples.Importer.CanRead("x.xml", new byte[] { 0x00, 0xFF, 0xFE, 0x13, 0x37, 0x80, 0x81 }));
        Assert.False(JUnitSamples.Importer.CanRead("x.xml", Encoding.UTF8.GetBytes("text before <testsuites>")));

        // Cut inside the leading comment, and cut before the root element is complete.
        Assert.False(JUnitSamples.Importer.CanRead("x.xml", report.AsMemory(0, 60)));
        int root = Encoding.UTF8.GetString(report).IndexOf("<testsuite ", StringComparison.Ordinal);
        Assert.False(JUnitSamples.Importer.CanRead("x.xml", report.AsMemory(0, root + 5)));
    }

    public static TheoryData<string> Invalid() => [.. JUnitSamples.Invalid()];

    [Theory]
    [MemberData(nameof(Invalid))]
    public async Task MalformedXmlGivesXPD002WithLineAndColumnAndNoSession(string report)
    {
        string[] lines = await File.ReadAllLinesAsync(JUnitSamples.PathOf(report), TestContext.Current.CancellationToken);
        Match expect = Expectation().Match(lines[0]);
        Assert.True(expect.Success, report + " has no expect line.");

        ImportResult result = await JUnitSamples.ImportAsync(report);

        Assert.Empty(result.Sessions);
        Assert.True(result.HasErrors);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(expect.Groups["code"].Value, diagnostic.Code);
        Assert.Equal(JUnitSamples.PathOf(report), diagnostic.File);
        Assert.Equal(expect.Groups["line"].Success ? int.Parse(expect.Groups["line"].Value, System.Globalization.CultureInfo.InvariantCulture) : null, diagnostic.Line);
        Assert.Equal(expect.Groups["column"].Success ? int.Parse(expect.Groups["column"].Value, System.Globalization.CultureInfo.InvariantCulture) : null, diagnostic.Column);
    }

    [Fact]
    public async Task AnotherRootGivesWrongRootXPD001()
    {
        ImportResult result = await JUnitSamples.ImportAsync("invalid/trx-root.xml");

        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCodes.InputFormatUnknown, diagnostic.Code);
        Assert.Equal("The file's root is TestRun; this importer reads testsuites or testsuite.", diagnostic.Message);
        Assert.Empty(result.Sessions);
    }

    [Fact]
    public async Task AnExternalEntityIsNeverResolved()
    {
        ImportResult result = await JUnitSamples.ImportAsync("invalid/external-entity.xml");

        Assert.Empty(result.Sessions);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCodes.InputUnreadable, diagnostic.Code);
        Assert.Contains("undeclared entity", diagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("planted-secret", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AMissingFileIsXPD002()
    {
        ImportResult result = await JUnitSamples.Importer.ImportAsync(
            Path.Combine(_directory, "missing.xml"), JUnitSamples.Context(), TestContext.Current.CancellationToken);

        Assert.Equal(DiagnosticCodes.InputUnreadable, Assert.Single(result.Diagnostics).Code);
        Assert.Empty(result.Sessions);
    }

    [Fact]
    public async Task DeeplyNestedSuitesAreReadWithoutRecursion()
    {
        const int Depth = 10_000;
        StringBuilder xml = new("<testsuites>");
        for (int i = 0; i < Depth; i++)
            xml.Append("<testsuite name=\"s\">");
        xml.Append("<testcase classname=\"deep\" name=\"test\"/>");
        for (int i = 0; i < Depth; i++)
            xml.Append("</testsuite>");
        xml.Append("</testsuites>");
        string path = Path.Combine(_directory, "deep.xml");
        await File.WriteAllTextAsync(path, xml.ToString(), TestContext.Current.CancellationToken);

        ImportResult result = await JUnitSamples.Importer.ImportAsync(path, JUnitSamples.Context(), TestContext.Current.CancellationToken);

        Assert.Equal("deep.test", Assert.Single(Assert.Single(result.Sessions).Executions).Identity.FullyQualifiedName);
    }

    [Fact]
    public async Task PropertiesOutputAndHostnameNeverReachTheSession()
    {
        string report = await File.ReadAllTextAsync(JUnitSamples.PathOf("generic/gitlab.xml"), TestContext.Current.CancellationToken);
        Assert.Equal(3, PlantedSecret().Count(report));

        ImportResult result = await JUnitSamples.ImportAsync("generic/gitlab.xml");

        Assert.DoesNotContain("planted-secret", SessionDocument.Write(Assert.Single(result.Sessions)), StringComparison.Ordinal);
        Assert.All(result.Diagnostics, d => Assert.DoesNotContain("planted-secret", d.Message, StringComparison.Ordinal));
    }

    [Fact]
    public async Task OneFileIsOneSessionWhateverTheNumberOfSuites()
    {
        TestSession session = await JUnitSamples.SessionAsync("generic/gitlab.xml");

        Assert.Equal(TestSessionState.Complete, session.State);
        Assert.Equal(new SessionProducer(SessionProducer.ImportJunit, "0.0.0-test"), session.Producer);
        Assert.Null(session.Run);
        Assert.Equal("linux-x64/test", session.Environment!.Key);
    }

    private static ReadOnlyMemory<byte> Head(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        return bytes.AsMemory(0, Math.Min(bytes.Length, 4096));
    }

    [GeneratedRegex(@"^<!-- expect: (?<code>XPD\d{3})(?: (?<line>\d+):(?<column>\d+))? -->$")]
    private static partial Regex Expectation();

    [GeneratedRegex("planted-secret")]
    private static partial Regex PlantedSecret();
}
