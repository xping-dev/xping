// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.Json;
using Json.Schema;
using Xping.Core.Diagnostics;
using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;
using Xping.Session.Serialization;
using Xping.Testing;

namespace Xping.Evidence.Tests.Sessions;

/// <summary>The session importer (Spec 022 §4, §5, §13 Importer).</summary>
public sealed class SessionImporterTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("xping-sessions-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    public static TheoryData<string> Cases() => [.. SessionSamples.Cases()];

    private string Write(string name, byte[] bytes)
    {
        string path = Path.Combine(_directory, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private string Gzipped(string source, string name) =>
        Write(name, SessionSamples.Gzip(File.ReadAllBytes(source)));

    private static async Task<TestSession> SessionAsync(string path, ImportContext? context = null) =>
        Assert.Single((await SessionSamples.ImportAsync(path, context)).Sessions);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task EverySdkSampleImportsToItsExpectedSession(string name)
    {
        TestSession session = await SessionAsync(SessionSamples.InputOf(name));

        Assert.Equal(
            await File.ReadAllTextAsync(SessionSamples.ExpectedOf(name), TestContext.Current.CancellationToken),
            SessionDocument.Write(session, indented: true) + "\n");
    }

    /// <summary>
    /// Writes each SDK sample's expected session beside it. Run by hand after the SDK fixtures are
    /// written again (Spec 061 §10), and review the diff.
    /// </summary>
    [Fact(Explicit = true)]
    public async Task RegenerateSdkSessions()
    {
        foreach (string name in SessionSamples.Cases())
        {
            TestSession session = await SessionAsync(SessionSamples.InputOf(name));
            await File.WriteAllTextAsync(
                SessionSamples.ExpectedOf(name),
                SessionDocument.Write(session, indented: true) + "\n",
                TestContext.Current.CancellationToken);
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task EveryExpectedSdkSessionMatchesTheSchema(string name)
    {
        using JsonDocument document = JsonDocument.Parse(
            await File.ReadAllTextAsync(SessionSamples.ExpectedOf(name), TestContext.Current.CancellationToken));

        EvaluationResults results = SessionSchemaFile.Schema.Evaluate(
            document.RootElement,
            new EvaluationOptions { OutputFormat = OutputFormat.List, RequireFormatValidation = true });

        Assert.True(
            results.IsValid,
            string.Join(
                Environment.NewLine,
                (results.Details ?? []).Where(d => d.Errors is { Count: > 0 })
                    .SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation}: {e.Value}"))));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ImportingTheSameSessionFileTwiceGivesTheSameSession(string name)
    {
        string plain = SessionSamples.InputOf(name);
        string gzipped = Gzipped(plain, name + ".json.gz");

        ImportResult first = await SessionSamples.ImportAsync(plain);
        ImportResult second = await SessionSamples.ImportAsync(plain);
        ImportResult compressed = await SessionSamples.ImportAsync(gzipped);

        string written = SessionDocument.Write(first.Sessions[0]);
        Assert.Equal(written, SessionDocument.Write(second.Sessions[0]));
        Assert.Equal(written, SessionDocument.Write(compressed.Sessions[0]));
        Assert.Equal(first.Diagnostics, second.Diagnostics);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void ASessionFileIsRecognizedPlainOrGzipped(string name)
    {
        byte[] plain = File.ReadAllBytes(SessionSamples.InputOf(name));
        byte[] gzipped = SessionSamples.Gzip(plain);

        Assert.True(SessionSamples.Importer.CanRead("x", Head(plain)));
        Assert.True(SessionSamples.Importer.CanRead("x", Head(gzipped)));

        // A head cut inside the compressed stream still inflates far enough.
        Assert.True(SessionSamples.Importer.CanRead("x", gzipped.AsMemory(0, gzipped.Length / 2)));

        static ReadOnlyMemory<byte> Head(byte[] bytes) => bytes.AsMemory(0, Math.Min(bytes.Length, 4096));
    }

    [Theory]
    [InlineData("""{"SCHEMAVERSION":"1.0","SessionID":"x"}""")]
    [InlineData("""{"sessionId":"x","producer":{"schemaVersion":"9"},"schemaVersion":"1.0"}""")]
    [InlineData("﻿{\"schemaVersion\":\"1.0\",\"sessionId\":\"x\"")]
    public void TheTwoPropertiesAreMatchedWithoutCaseAtTheTopLevel(string head) =>
        Assert.True(SessionSamples.Importer.CanRead("results.xml", Encoding.UTF8.GetBytes(head)));

    [Fact]
    public void JUnitTrxAndStrykerAreNotSessions()
    {
        string junit = RepositoryPaths.Combine("samples", "results", "junit", "generic", "gitlab.xml");
        string trx = Directory.EnumerateFiles(RepositoryPaths.Combine("samples", "results", "trx"), "*.trx", SearchOption.AllDirectories).First();

        Assert.False(SessionSamples.Importer.CanRead(junit, File.ReadAllBytes(junit)));
        Assert.False(SessionSamples.Importer.CanRead(trx, File.ReadAllBytes(trx)));

        // Stryker's report has a top-level schemaVersion but no sessionId.
        Assert.False(SessionSamples.Importer.CanRead("mutation-report.json", """{"schemaVersion":"2","thresholds":{"high":80,"low":60},"files":{}}"""u8.ToArray()));

        // Both names, but not at the top level.
        Assert.False(SessionSamples.Importer.CanRead("s.json", """{"schemaVersion":"1.0","meta":{"sessionId":"x"}}"""u8.ToArray()));
        Assert.False(SessionSamples.Importer.CanRead("s.json", """[{"schemaVersion":"1.0","sessionId":"x"}]"""u8.ToArray()));
    }

    public static TheoryData<byte[]> Noise() => new(
    (byte[][])[
        [],
        [0x1f],
        [0x1f, 0x8b],
        [0x1f, 0x8b, 0x08, 0x00, 0x00],
        File.ReadAllBytes(SessionSamples.PathOf("invalid", "corrupt.json.gz")),
        [0x00, 0xff, 0x10, 0x80, 0x7b, 0x22],
        [.. "{\""u8, 0xc3, 0x28, .. "\":1,"u8],
        [.. "{\"schemaVersion\":\"1.0\",\"session"u8],
        "{]"u8.ToArray(),
    ]);

    [Theory]
    [MemberData(nameof(Noise))]
    public void CanReadNeverThrows(byte[] head) =>
        Assert.False(SessionSamples.Importer.CanRead("x", head));

    // A seeded generator makes the noise the same on every run; nothing here needs to be unguessable.
#pragma warning disable CA5394
    [Fact]
    public void CanReadNeverThrowsOnRandomBytes()
    {
        var random = new Random(22);
        byte[] gzipped = SessionSamples.Gzip(File.ReadAllBytes(SessionSamples.InputOf("keys")));
        for (int i = 0; i < 200; i++)
        {
            byte[] noise = new byte[random.Next(0, 300)];
            random.NextBytes(noise);
            _ = SessionSamples.Importer.CanRead("x", noise);

            // A damaged gzip stream.
            byte[] damaged = (byte[])gzipped.Clone();
            damaged[random.Next(10, damaged.Length)] ^= (byte)random.Next(1, 256);
            _ = SessionSamples.Importer.CanRead("x", damaged.AsMemory(0, random.Next(0, damaged.Length)));
        }
    }
#pragma warning restore CA5394

    [Fact]
    public async Task TheProducersCaseIdIsUsedAsIs()
    {
        TestSession session = await SessionAsync(SessionSamples.InputOf("parameterized"));

        // The display name would parse to 1.5d,"EUR"; the SDK's own case ID, from the real arguments, stays.
        TestIdentity prices = session.Executions[0].Identity;
        Assert.Equal("Prices(1.5d,\"EUR\")", prices.DisplayName);
        Assert.Equal("1.5,\"EUR\"", prices.CaseId);
        Assert.Equal(CaseIdSource.Producer, prices.CaseIdSource);
        Assert.Equal("fqn:Shop.Tests.PriceTests.Prices#1.5,\"EUR\"", prices.Key);

        // A displayName case ID the SDK wrote (an xUnit v2 row it could not pre-enumerate) is kept too,
        // though the builder would read xUnit's "Customer { Id = 7, Name = \"Ann\" }" differently.
        TestSession xunit = await SessionAsync(RepositoryPaths.Combine("samples", "identity", "xunit-v2", "sdk.json"));
        TestIdentity customer = xunit.Executions.Select(e => e.Identity)
            .Single(i => i.DisplayName == "Acme.Shop.Tests.ParamTests.Customers(value: Customer { Id = 7, Name = \"Ann\" })");
        Assert.Equal("Customer{Id=7,Name=\"Ann\"}", customer.CaseId);
        Assert.Equal(CaseIdSource.DisplayName, customer.CaseIdSource);
        Assert.Equal("fqn:Acme.Shop.Tests.ParamTests.Customers#Customer{Id=7,Name=\"Ann\"}", customer.Key);
    }

    [Fact]
    public async Task StoredKeysAndSignaturesAreNeverRebuilt()
    {
        // A repository root that would make the stack trace's path relative, were the signature rebuilt.
        ImportContext context = SessionSamples.Context() with { RepositoryRoot = "/home/dev/shop" };
        TestSession session = await SessionAsync(SessionSamples.InputOf("retry"), context);

        TestExecution failed = session.Executions[0];
        Assert.Equal("501a90dea60f65c3", failed.Failure!.Signature!.Hash);
        Assert.Equal("fp:orders-ship", failed.Identity.Key);
        Assert.Equal(
            [(1, AttemptOrigin.Initial), (2, AttemptOrigin.FrameworkRetry)],
            session.Executions.Select(e => (e.Attempt.Number, e.Attempt.Origin)));

        // One generic test run per type argument stays indistinct, as the SDK resolved them; no XPD006.
        ImportResult indistinct = await SessionSamples.ImportAsync(SessionSamples.InputOf("indistinct"));
        Assert.All(indistinct.Sessions[0].Executions, e => Assert.Equal(true, e.Identity.Indistinct));
        Assert.DoesNotContain(indistinct.Diagnostics, d => d.Code == DiagnosticCodes.CaseIdUnsafe);
    }

    [Fact]
    public async Task TheFingerprintLookupIsNotApplied()
    {
        FingerprintLookup lookup = FingerprintLookup.From(
        [
            ("Shop.Tests.CartTests.Empties", new FingerprintEntry("pin-empties", "Shop.Tests.CartTests.Empties", false)),
            ("Shop.Tests.CartTests.AddsItem", new FingerprintEntry("pin-other", "Shop.Tests.CartTests.AddsItem", false)),
        ]);

        ImportResult result = await SessionSamples.ImportAsync(SessionSamples.InputOf("keys"), SessionSamples.Context() with { Fingerprints = lookup });

        Assert.Equal(
            ["fp:cart-adds-item", "fqn:Shop.Tests.CartTests.Empties", "fp:cart-removes@Shop.Tests.SqlCartTests"],
            result.Sessions[0].Executions.Select(e => e.Identity.Key));
        Assert.Contains(result.Diagnostics, d => d.Code == DiagnosticCodes.TestsWithoutFingerprint);
    }

    [Fact]
    public async Task TheFilesSessionIdIsKept()
    {
        TestSession session = await SessionAsync(SessionSamples.InputOf("ci"), CiContext("999", 4));

        Assert.Equal(new Guid("d639696b-91c2-4751-9d10-4dea543ed48e"), session.SessionId);
    }

    [Fact]
    public async Task TheFilesEnvironmentWinsAndTheContextsRunIsStamped()
    {
        // The same run, a later attempt: the file's attempt and environment are kept.
        TestSession same = await SessionAsync(SessionSamples.InputOf("ci"), CiContext("9876543710", 2));
        Assert.Equal("9876543710", same.Run!.RunId);
        Assert.Equal(1, same.Run.RunAttempt);
        Assert.Equal("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", same.Run.CommitSha);
        Assert.Equal("linux-x64/image:ubuntu24/job:ci.yml:test", same.Environment!.Key);
        Assert.Equal("runner", same.Environment.Runner!.Name);

        // Another run: the context's run whole, attempt included; the file's environment still wins.
        TestSession other = await SessionAsync(SessionSamples.InputOf("ci"), CiContext("999", 4));
        Assert.Equal("999", other.Run!.RunId);
        Assert.Equal(4, other.Run.RunAttempt);
        Assert.Equal("linux-x64/image:ubuntu24/job:ci.yml:test", other.Environment!.Key);

        // A local file has no run: it takes the context's. Its host-only key has no job, so in CI the
        // context's environment replaces it (Spec 024 §7.1).
        TestSession local = await SessionAsync(SessionSamples.InputOf("local"), CiContext("999", 4));
        Assert.Equal("999", local.Run!.RunId);
        Assert.Equal("macos-arm64", (await SessionAsync(SessionSamples.InputOf("local"))).Environment!.Key);
        Assert.Equal("linux-x64/test", local.Environment!.Key);
    }

    [Fact]
    public async Task AGzippedSessionIsRead()
    {
        string path = Gzipped(SessionSamples.InputOf("retry"), "session-1-x.json.gz");

        TestSession session = await SessionAsync(path);

        Assert.Equal(2, session.Executions.Count);
    }

    [Fact]
    public async Task APilotFileIsXPD002() =>
        AssertError(await SessionSamples.ImportAsync(SessionSamples.PathOf("invalid", "pilot-v0.json")), DiagnosticCodes.InputUnreadable);

    [Fact]
    public async Task ACorruptGzipIsXPD002() =>
        AssertError(await SessionSamples.ImportAsync(SessionSamples.PathOf("invalid", "corrupt.json.gz")), DiagnosticCodes.InputUnreadable);

    [Theory]
    [InlineData("truncated.json")]
    [InlineData("numeric-version.json")]
    public async Task AnInvalidSessionIsXPD002(string file) =>
        AssertError(await SessionSamples.ImportAsync(SessionSamples.PathOf("invalid", file)), DiagnosticCodes.InputUnreadable);

    [Fact]
    public async Task AnEmptyOrTruncatedFileIsXPD002()
    {
        byte[] gzipped = SessionSamples.Gzip(await File.ReadAllBytesAsync(SessionSamples.InputOf("keys"), TestContext.Current.CancellationToken));

        AssertError(await SessionSamples.ImportAsync(Write("empty.json", [])), DiagnosticCodes.InputUnreadable);
        AssertError(await SessionSamples.ImportAsync(Write("empty.json.gz", SessionSamples.Gzip([]))), DiagnosticCodes.InputUnreadable);
        AssertError(await SessionSamples.ImportAsync(Write("cut.json.gz", gzipped[..(gzipped.Length / 2)])), DiagnosticCodes.InputUnreadable);
        AssertError(await SessionSamples.ImportAsync(Write("latin1.json", [.. "{\"schemaVersion\":\"1.0\",\"x\":\""u8, 0xe9, .. "\"}"u8])), DiagnosticCodes.InputUnreadable);
    }

    [Fact]
    public async Task ANewerMajorIsXPD003() =>
        AssertError(await SessionSamples.ImportAsync(RepositoryPaths.Combine("samples", "sessions", "v1", "future-major.json")), DiagnosticCodes.SchemaVersionUnsupported);

    [Fact]
    public async Task ANewerMinorsUnknownOutcomeIsXPD004()
    {
        ImportResult result = await SessionSamples.ImportAsync(RepositoryPaths.Combine("samples", "sessions", "v1", "future-minor.json"));

        Assert.Single(result.Sessions);
        Diagnostic skipped = Assert.Single(result.Diagnostics, d => d.Code == DiagnosticCodes.ExecutionSkipped);
        Assert.Equal(DiagnosticSeverity.Warning, skipped.Severity);
        Assert.False(result.HasErrors);
    }

    [Fact]
    public async Task FqnKeyedTestsGiveOneXPD005()
    {
        string path = SessionSamples.InputOf("keys");

        ImportResult result = await SessionSamples.ImportAsync(path);

        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCodes.TestsWithoutFingerprint, diagnostic.Code);
        Assert.Equal(path, diagnostic.File);
        Assert.StartsWith("1 test has no fingerprint", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("Shop.Tests.CartTests.Empties", diagnostic.Message, StringComparison.Ordinal);

        // Every test fingerprinted: nothing to say.
        Assert.Empty((await SessionSamples.ImportAsync(SessionSamples.InputOf("retry"))).Diagnostics);
    }

    [Fact]
    public async Task AMissingFileIsXPD002() =>
        AssertError(await SessionSamples.ImportAsync(Path.Combine(_directory, "nope.json.gz")), DiagnosticCodes.InputUnreadable);

    private static void AssertError(ImportResult result, string code)
    {
        Assert.Empty(result.Sessions);
        Diagnostic diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(code, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
    }

    private static ImportContext CiContext(string runId, int attempt) =>
        SessionSamples.Context() with
        {
            Run = new RunContext
            {
                Provider = CiProvider.GitHub,
                RunId = runId,
                RunAttempt = attempt,
                CommitSha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
            },
        };
}
