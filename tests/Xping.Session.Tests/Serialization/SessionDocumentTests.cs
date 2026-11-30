// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using Xping.Session.Models;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Serialization;

namespace Xping.Session.Tests.Serialization;

public sealed class SessionDocumentTests
{
    private const string Minimal = """
        {"schemaVersion":"1.0","producer":{"name":"p","version":"1"},"sessionId":"3f2b8c1e-6d4a-4e7b-9a10-2c5d8e9f0a11","state":"complete","executions":[]}
        """;

    [Fact]
    public void ASessionSurvivesARoundTrip()
    {
        TestSession session = SessionDocument.Read(SessionSamples.Read("full.json")).Session;
        string written = SessionDocument.Write(session, indented: true);

        // model → JSON → model is equal, and full.json → model → JSON is byte-equal.
        Assert.Equal(written, SessionDocument.Write(SessionDocument.Read(written).Session, indented: true));
        Assert.Equal(SessionSamples.Read("full.json"), written + "\n");
    }

    [Fact]
    public void TheWriterEmitsTheCurrentVersionOnly()
    {
        TestSession session = SessionDocument.Read(SessionSamples.Read("future-minor.json")).Session;

        JsonNode written = JsonNode.Parse(SessionDocument.Write(session))!;

        Assert.Equal(SessionSchema.Current, written["schemaVersion"]!.GetValue<string>());
        Assert.Equal("schemaVersion", written.AsObject().First().Key);
    }

    [Fact]
    public void ANewerMinorIsReadAndItsUnknownPartsAreIgnored()
    {
        TestSession session = SessionDocument.Read(SessionSamples.Read("future-minor.json")).Session;

        Assert.Equal("linux-arm64/test", session.Environment!.Key);
        Assert.Null(session.Environment.RunnerClass!.Os);
        Assert.Equal(RunnerArch.Arm64, session.Environment.RunnerClass.Arch);
        Assert.Equal(["fqn:Shop.Tests.CartTests.AddsItem", "fqn:Shop.Tests.CartTests.Empties"], session.Executions.Select(e => e.Identity.Key));
        Assert.Equal("boom", session.Executions[1].Failure!.Message);
        Assert.Null(session.Executions[1].Failure!.Site);
    }

    [Fact]
    public void ANewerMajorIsRefused()
    {
        var refused = Assert.Throws<UnsupportedSchemaVersionException>(() => SessionDocument.Read(SessionSamples.Read("future-major.json")));

        Assert.Equal("2.0", refused.Version);
        Assert.Contains("2.0", refused.Message, StringComparison.Ordinal);
        Assert.Contains(SessionSchema.Current, refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("\"1\"")]
    [InlineData("\"v1.0\"")]
    [InlineData("\"1.0.0\"")]
    [InlineData("\"0.9\"")]
    [InlineData("null")]
    public void AnIntegerSchemaVersionIsRefused(string version) =>
        Assert.Throws<JsonException>(() => SessionDocument.Read(Minimal.Replace("\"1.0\"", version, StringComparison.Ordinal)));

    [Fact]
    public void AFileWithoutASchemaVersionIsRefused() =>
        Assert.Throws<JsonException>(() => SessionDocument.Read(Minimal.Replace("\"schemaVersion\":\"1.0\",", string.Empty, StringComparison.Ordinal)));

    [Fact]
    public void AnUnknownOutcomeSkipsTheExecution()
    {
        SessionReadResult read = SessionDocument.Read(SessionSamples.Read("future-minor.json"));

        SkippedExecution skipped = Assert.Single(read.Skipped);
        Assert.Equal(1, skipped.Index);
        Assert.Contains("quarantined", skipped.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""{"number":1,"origin":"replayed"}""", """ "fqn" """)]
    [InlineData("""{"number":1,"origin":"initial"}""", """ "hashed" """)]
    public void AnUnknownAttemptOriginOrKeyKindSkipsTheExecution(string attempt, string keyKind)
    {
        string json = WithExecution($$"""{"identity":{"key":"k","keyKind":{{keyKind}},"fullyQualifiedName":"A.B"},"attempt":{{attempt}},"outcome":"passed"}""");

        SessionReadResult read = SessionDocument.Read(json);

        Assert.Empty(read.Session.Executions);
        Assert.Equal(0, Assert.Single(read.Skipped).Index);
    }

    [Fact]
    public void AnUnknownStateReadsAsPartial() =>
        Assert.Equal(
            TestSessionState.Partial,
            SessionDocument.Read(Minimal.Replace("\"complete\"", "\"abandoned\"", StringComparison.Ordinal)).Session.State);

    [Fact]
    public void UnknownRequiredValuesOutsideExecutionsReadCautiously()
    {
        string json = Minimal.Replace(
            "\"executions\":[]",
            """
            "run":{"provider":"bitbucket","runId":"1"},
            "environment":{"key":"e","keySource":"inherited"},
            "executions":[{"identity":{"key":"k","keyKind":"fqn","fullyQualifiedName":"A.B"},"attempt":{"number":1,"origin":"initial"},"outcome":"failed",
              "timeoutBudget":{"kind":"adaptive","ms":5},
              "failure":{"signature":{"version":1,"hash":"0123456789abcdef","dialect":"dotnet","quality":"partial"}}},
              {"identity":{"key":"k2","keyKind":"fqn","fullyQualifiedName":"A.C"},"attempt":{"number":1,"origin":"initial"},"outcome":"failed",
              "failure":{"signature":{"version":1,"hash":"0123456789abcdef","dialect":"golang","quality":"full"}}}]
            """,
            StringComparison.Ordinal);

        TestSession session = SessionDocument.Read(json).Session;

        Assert.Null(session.Run);
        Assert.Equal(EnvironmentKeySource.Auto, session.Environment!.KeySource);
        Assert.Null(session.Executions[0].TimeoutBudget);
        Assert.Equal(SignatureQuality.Degraded, session.Executions[0].Failure!.Signature!.Quality);
        Assert.Null(session.Executions[1].Failure!.Signature);
    }

    [Fact]
    public void NoPlaceholderIsWrittenForAnUnknownValue()
    {
        TestSession session = new TestSessionBuilder()
            .WithSessionId(Guid.Parse("3f2b8c1e-6d4a-4e7b-9a10-2c5d8e9f0a11"))
            .AddExecution(new TestExecutionBuilder()
                .WithIdentity(new TestIdentityBuilder().WithFullyQualifiedName("A.B").Build())
                .WithOutcome(TestOutcome.Failed)
                .Build())
            .Build();

        JsonObject written = JsonNode.Parse(SessionDocument.Write(session))!.AsObject();

        Assert.Equal(["schemaVersion", "producer", "sessionId", "state", "executions"], written.Select(p => p.Key));
        JsonObject execution = written["executions"]![0]!.AsObject();
        Assert.Equal(["identity", "attempt", "outcome"], execution.Select(p => p.Key));
        Assert.Equal(["key", "keyKind", "fullyQualifiedName"], execution["identity"]!.AsObject().Select(p => p.Key));
        Assert.Equal(["number", "origin"], execution["attempt"]!.AsObject().Select(p => p.Key));
    }

    [Fact]
    public void PropertyNamesAreMatchedCaseInsensitively()
    {
        string json = """
            {"SchemaVersion":"1.0","Producer":{"Name":"p","Version":"1"},"SESSIONID":"3f2b8c1e-6d4a-4e7b-9a10-2c5d8e9f0a11","State":"Abandoned","Executions":[
              {"Identity":{"Key":"k","KeyKind":"fqn","FullyQualifiedName":"A.B"},"Attempt":{"Number":1,"Origin":"initial"},"Outcome":"Quarantined"}]}
            """;

        SessionReadResult read = SessionDocument.Read(json);

        Assert.Equal(TestSessionState.Partial, read.Session.State);
        Assert.Single(read.Skipped);
    }

    [Fact]
    public void AMissingRequiredPropertyIsRefused() =>
        Assert.Throws<JsonException>(() => SessionDocument.Read(Minimal.Replace(",\"state\":\"complete\"", string.Empty, StringComparison.Ordinal)));

    [Fact]
    public void NullReadsAsAbsent()
    {
        TestSession session = SessionDocument.Read(Minimal.Replace("\"executions\":[]", "\"startedAt\":null,\"run\":null,\"executions\":[]", StringComparison.Ordinal)).Session;

        Assert.Null(session.StartedAt);
        Assert.Null(session.Run);
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(12_345_678, "1234.5678")]
    [InlineData(15_000, "1.5")]
    [InlineData(1, "0.0001")]
    public void DurationsAreWrittenAsMillisecondsToTickPrecision(long ticks, string expected)
    {
        string written = SessionDocument.Write(WithDuration(TimeSpan.FromTicks(ticks)));

        Assert.Contains($"\"durationMs\":{expected}}}", written, StringComparison.Ordinal);
        Assert.Equal(TimeSpan.FromTicks(ticks), SessionDocument.Read(written).Session.Executions[0].Duration);
    }

    [Fact]
    public void ANegativeDurationIsRefused() =>
        Assert.Throws<JsonException>(() => SessionDocument.Read(WithExecution(
            """{"identity":{"key":"k","keyKind":"fqn","fullyQualifiedName":"A.B"},"attempt":{"number":1,"origin":"initial"},"outcome":"passed","durationMs":-1}""")));

    [Fact]
    public void TimestampsAreWrittenInUtcWithAZ()
    {
        var local = new DateTimeOffset(2026, 11, 30, 10, 15, 2, 120, TimeSpan.FromHours(1));
        TestSession session = new TestSessionBuilder().WithStartedAt(local.UtcDateTime).Build();

        Assert.Contains("\"startedAt\":\"2026-11-30T09:15:02.12Z\"", SessionDocument.Write(session), StringComparison.Ordinal);
    }

    [Fact]
    public void ATimestampWithAnOffsetIsReadAsUtc()
    {
        TestSession session = SessionDocument.Read(Minimal.Replace("\"executions\":[]", "\"startedAt\":\"2026-11-30T10:15:02+01:00\",\"executions\":[]", StringComparison.Ordinal)).Session;

        Assert.Equal(new DateTime(2026, 11, 30, 9, 15, 2, DateTimeKind.Utc), session.StartedAt);
        Assert.Equal(DateTimeKind.Utc, session.StartedAt!.Value.Kind);
    }

    [Theory]
    [InlineData("\"executions\":[]", "\"executions\":null")]
    [InlineData("\"executions\":[]", "\"executions\":[null]")]
    [InlineData("\"executions\":[]", "\"executions\":[{\"identity\":null,\"attempt\":{\"number\":1,\"origin\":\"initial\"},\"outcome\":\"passed\"}]")]
    [InlineData("\"producer\":{\"name\":\"p\",\"version\":\"1\"}", "\"producer\":null")]
    public void NullInARequiredMemberIsRefused(string find, string replace) =>
        Assert.Throws<JsonException>(() => SessionDocument.Read(Minimal.Replace(find, replace, StringComparison.Ordinal)));

    [Theory]
    [InlineData("1e25")]
    [InlineData("79228162514264337593543950335")]
    [InlineData("1e300")]
    public void AnEnormousDurationIsRefused(string duration) =>
        Assert.Throws<JsonException>(() => SessionDocument.Read(WithExecution(
            $$"""{"identity":{"key":"k","keyKind":"fqn","fullyQualifiedName":"A.B"},"attempt":{"number":1,"origin":"initial"},"outcome":"passed","durationMs":{{duration}}}""")));

    [Fact]
    public void APropertyRepeatedInAnotherCaseIsRefused() =>
        Assert.Throws<JsonException>(() => SessionDocument.Read(
            Minimal.Replace("\"state\":\"complete\"", "\"state\":\"complete\",\"State\":\"partial\"", StringComparison.Ordinal)));

    [Fact]
    public void ASchemaVersionWithATrailingNewlineIsRefused() =>
        Assert.Throws<JsonException>(() => SessionDocument.Read(Minimal.Replace("\"1.0\"", "\"1.0\\n\"", StringComparison.Ordinal)));

    [Fact]
    public void OnlyACurrentVersionFileWithNothingSkippedIsLossless()
    {
        Assert.True(SessionDocument.Read(Minimal).IsLossless);
        Assert.False(SessionDocument.Read(Minimal.Replace("\"1.0\"", "\"1.1\"", StringComparison.Ordinal)).IsLossless);
        Assert.False(SessionDocument.Read(WithExecution(
            """{"identity":{"key":"k","keyKind":"fqn","fullyQualifiedName":"A.B"},"attempt":{"number":1,"origin":"initial"},"outcome":"quarantined"}""")).IsLossless);
    }

    private static string WithExecution(string execution) =>
        Minimal.Replace("\"executions\":[]", "\"executions\":[" + execution + "]", StringComparison.Ordinal);

    private static TestSession WithDuration(TimeSpan duration) =>
        new TestSessionBuilder()
            .AddExecution(new TestExecutionBuilder()
                .WithIdentity(new TestIdentityBuilder().WithFullyQualifiedName("A.B").Build())
                .WithOutcome(TestOutcome.Passed)
                .WithDuration(duration)
                .Build())
            .Build();
}
