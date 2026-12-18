// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;
using Xping.Core.Capture;
using Xping.Core.Rerun;
using Xping.Evidence.Capture;
using Xping.Session.Models;
using Xping.Session.Models.Runs;
using Xping.Testing;

namespace Xping.Evidence.Tests.Capture;

/// <summary>A group's <c>summary.json</c> (Spec 080 §5.2, §6.1).</summary>
public sealed class CaptureSummaryTests
{
    private static readonly Lazy<JsonSchema> Schema = new(() =>
        JsonSchema.FromText(File.ReadAllText(RepositoryPaths.Combine("schema", "capture.schema.json"))));

    private static readonly CaptureSummary Minimal = new()
    {
        CaptureId = Guid.Parse("3f2b9c1e-0000-4000-8000-000000000001"),
        Producer = new SessionProducer(CaptureSummary.ProducerName, "0.0.0-test"),
        State = CaptureState.Cancelled,
        StartedAt = new DateTime(2026, 12, 2, 10, 15, 0, DateTimeKind.Utc),
        EndedAt = new DateTime(2026, 12, 2, 10, 15, 9, DateTimeKind.Utc),
        Command = new CaptureCommandResult("dotnet", 143, 9000),
        FirstRun = new CaptureFirstRun(0, [], 0),
    };

    private static CaptureSummary Full => Minimal with
    {
        State = CaptureState.Complete,
        Run = new CaptureRun(CiProvider.AzureDevOps, "7", 2),
        HeadCommit = new string('a', 40),
        EnvironmentKey = "linux-x64",
        FirstRun = new CaptureFirstRun(1, ["session-1.json.gz"], 2),
        Rerun = new CaptureRerun
        {
            Runner = RerunRunner.DotnetTestVSTest,
            Unavailable = RerunUnavailableReason.NotBuilt,
            SelectedTests = 1,
            Attempts =
            [
                new CaptureAttempt(1, ["session-2.json.gz"], 21,
                [
                    .. Enum.GetValues<CaptureInvocationState>().Select(state => new CaptureInvocation(RerunScope.Method, 1, state, 1, 20)),
                    new CaptureInvocation(RerunScope.Test, 1, CaptureInvocationState.NotStarted, null, null),
                ]),
            ],
            NotReRun =
            [
                .. Enum.GetValues<CaptureNotReRunReason>().Select(reason => new CaptureNotReRun("fqn:A.B", "net10.0", "A", reason)),
            ],
        },
    };

    public static TheoryData<string> Samples() => ["complete", "rerunning", "cancelled"];

    [Theory]
    [MemberData(nameof(Samples))]
    public void TheSampleSummariesMatchTheSchema(string sample) =>
        AssertValid(File.ReadAllText(Path.Combine(CaptureSamples.Directory, sample, "summary.json")));

    [Fact]
    public void WhatTheWriterWritesMatchesTheSchema()
    {
        AssertValid(Minimal.Write());
        AssertValid(Full.Write());
    }

    [Fact]
    public void EveryRunnerAndReasonIsInTheSchema()
    {
        foreach (RerunRunner runner in Enum.GetValues<RerunRunner>())
            AssertValid((Full with { Rerun = Full.Rerun! with { Runner = runner } }).Write());
        foreach (RerunUnavailableReason reason in Enum.GetValues<RerunUnavailableReason>())
            AssertValid((Full with { Rerun = Full.Rerun! with { Unavailable = reason } }).Write());
    }

    [Fact]
    public void TheVersionAndTheIdComeFirst()
    {
        using JsonDocument document = JsonDocument.Parse(Full.Write());

        Assert.Equal(
            ["schemaVersion", "captureId"],
            document.RootElement.EnumerateObject().Take(2).Select(p => p.Name));
    }

    [Fact]
    public void ALongSummaryIsStillAGroup()
    {
        CaptureSummary summary = Full with
        {
            Rerun = Full.Rerun! with
            {
                NotReRun = [.. Enumerable.Range(0, 1000).Select(i => new CaptureNotReRun($"fqn:A.B{i}", null, null, CaptureNotReRunReason.TestCap))],
            },
        };

        Assert.True(CaptureSummaryReader.CanRead(Encoding.UTF8.GetBytes(summary.Write()).AsSpan(0, 4096)));
    }

    [Theory]
    [InlineData("""{"summary":{"schemaVersion":"1.0","captureId":"x"}}""")]
    [InlineData("""{"schemaVersion":"1.0"}""")]
    [InlineData("""["schemaVersion","captureId"]""")]
    [InlineData("not json")]
    [InlineData("")]
    public void AnythingElseIsNotASummary(string text) =>
        Assert.False(CaptureSummaryReader.CanRead(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public void ALaterMinorIsReadAndItsFieldsIgnored()
    {
        JsonObject json = JsonNode.Parse(Full.Write())!.AsObject();
        json["schemaVersion"] = "1.7";
        json["later"] = new JsonObject();
        string path = Path.Combine(Directory.CreateTempSubdirectory("xping-capture-").FullName, "summary.json");
        try
        {
            File.WriteAllText(path, json.ToJsonString());

            CaptureSummaryHead? head = CaptureSummaryReader.Read(path, out string? problem);

            Assert.Null(problem);
            Assert.Equal(Full.Run, head!.Run);
            Assert.Equal(Full.HeadCommit, head.HeadCommit);
            Assert.Equal((Full.StartedAt, Full.EndedAt), (head.StartedAt, head.EndedAt));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
        }
    }

    private static void AssertValid(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        EvaluationResults results = Schema.Value.Evaluate(
            document.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List, RequireFormatValidation = true });
        Assert.True(results.IsValid, JsonSerializer.Serialize(results) + json);
    }
}
