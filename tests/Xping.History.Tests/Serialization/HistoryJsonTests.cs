// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.Json.Nodes;
using Xping.Core.Diagnostics;
using Xping.Core.Rules.Inputs;
using Xping.History.Model;
using Xping.History.Serialization;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;

namespace Xping.History.Tests.Serialization;

public sealed class HistoryJsonTests
{
    private const string ShardPath = "stats/tests/c2.json";

    [Fact]
    public void WritingIsCanonical()
    {
        RunFile run = HistoryModels.Run();
        StatsState state = HistoryModels.State();
        StatsShard shard = HistoryModels.Shard();

        // List order in the model doesn't matter, except windows, which the fold orders.
        RunFile shuffled = run with { Aliases = [.. run.Aliases.Reverse()], Tests = [.. run.Tests.Reverse()] };
        Assert.Equal(HistoryJson.Write(run), HistoryJson.Write(shuffled));
        Assert.Equal(HistoryJson.Write(state), HistoryJson.Write(state with { Folded = [.. state.Folded.Reverse()], Aliases = [.. state.Aliases.Reverse()] }));
        Assert.Equal(HistoryJson.Write(shard, 100), HistoryJson.Write(shard with { Entries = [.. shard.Entries.Reverse()] }, 100));

        // Round trip: the model reads back equal and writes the same bytes again.
        AssertRoundTrip(HistoryModels.Meta(), HistoryJson.Write, b => HistoryJson.ReadMeta(b, HistoryPaths.Meta));
        AssertRoundTrip(state, HistoryJson.Write, b => HistoryJson.ReadState(b, HistoryPaths.State));
        AssertRoundTrip(shard, s => HistoryJson.Write(s, 100), b => HistoryJson.ReadShard(b, ShardPath, 100));
        byte[] written = HistoryJson.Write(run);
        RunFile read = HistorySchemaTests.Valid(HistoryJson.ReadRun(written, "runs/a.json"));
        Assert.Equal(written, HistoryJson.Write(read));
        Assert.Equal(["big", "docker"], read.Environment.RunnerClass!.Tags);
        Assert.Equal([AttemptOrigin.Initial, AttemptOrigin.FrameworkRetry], read.Tests.Single(t => t.Target is not null).Attempts.Select(a => a.Origin));

        // UTF-8 without BOM, \n line ends, one element per line in the listed arrays, nothing else.
        string text = Encoding.UTF8.GetString(written);
        Assert.NotEqual(0xEF, written[0]);
        Assert.DoesNotContain("\r", text, StringComparison.Ordinal);
        Assert.DoesNotContain(" :", text, StringComparison.Ordinal);
        Assert.EndsWith("]}\n", text, StringComparison.Ordinal);
        string[] lines = text.Split('\n');
        Assert.EndsWith("\"aliases\":[", lines[0], StringComparison.Ordinal);
        Assert.Equal("{\"from\":\"fqn:Acme.Shop.Tests.CartTests.AddsItem\",\"to\":\"fp:3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93\"},", lines[1]);
        Assert.Equal("],\"tests\":[", lines[3]);
        Assert.StartsWith("{\"key\":\"fp:", lines[4], StringComparison.Ordinal);

        // Target absent sorts first; attempts sort by origin, then number.
        Assert.StartsWith("{\"key\":\"fqn:Acme.Shop.Tests.CartTests.RemovesItem\",\"outcome\":\"fail\"", lines[5], StringComparison.Ordinal);
        Assert.Contains("\"attempts\":[{\"number\":1,\"origin\":\"initial\",\"outcome\":\"timeout\",\"durationMs\":5001,", lines[6], StringComparison.Ordinal);

        string shardText = Encoding.UTF8.GetString(HistoryJson.Write(shard, 100));
        Assert.Contains("\"window\":[\n[1795860000000,\"pass\",39,1],\n", shardText, StringComparison.Ordinal);
        Assert.Contains("[1796032800000,\"fail\",null,1,{\"version\":1,\"hash\":\"9c1e8d4a4f6b9a0c\",\"dialect\":\"dotnet\",\"quality\":\"full\",\"exceptionType\":\"System.TimeoutException\",\"site\":\"testBody\"}],\n", shardText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1.05, "1.1")]
    [InlineData(0.125, "0.1")]
    [InlineData(9.94, "9.9")]
    [InlineData(9.95, "10")]
    [InlineData(12.344999, "12")]
    [InlineData(12.5, "13")]
    [InlineData(40.1, "40")]
    [InlineData(5000, "5000")]
    [InlineData(0.04, "0")]
    public void DurationsKeepATenthOfAMillisecondBelowTenAndWholeMillisecondsAbove(double durationMs, string written)
    {
        RunFile run = HistoryModels.Run() with { Tests = [new RunTest { Key = "fp:x", Outcome = RunOutcome.Pass, DurationMs = durationMs }] };

        Assert.Contains($"\"durationMs\":{written}}}", Encoding.UTF8.GetString(HistoryJson.Write(run)), StringComparison.Ordinal);
    }

    [Fact]
    public void ADeclaredTimeoutBudgetKeepsAHundredthOfAMillisecond()
    {
        RunTest test = new()
        {
            Key = "fp:x",
            Outcome = RunOutcome.Pass,
            DurationMs = 40.1,
            TimeoutBudget = TimeoutBudget.Declared(TimeSpan.FromTicks(123_456)),
        };

        string text = Encoding.UTF8.GetString(HistoryJson.Write(HistoryModels.Run() with { Tests = [test] }));

        Assert.Contains("\"durationMs\":40,\"timeoutBudget\":{\"kind\":\"declared\",\"ms\":12.35}", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TimestampsAreUtcWithMilliseconds()
    {
        var local = new DateTimeOffset(2026, 11, 30, 12, 0, 0, 123, TimeSpan.FromHours(2)).AddTicks(4567);
        string text = Encoding.UTF8.GetString(HistoryJson.Write(new HistoryMeta { CreatedAt = local, Producer = HistoryModels.Producer }));

        Assert.Contains("\"createdAt\":\"2026-11-30T10:00:00.123Z\"", text, StringComparison.Ordinal);
    }

    [Fact]
    public void NoNullIsWrittenOutsideWindowSamples()
    {
        // Every optional value absent; the empty lists that are always written stay.
        RunFile run = new()
        {
            Producer = HistoryModels.Producer,
            Run = HistoryModels.Run().Run with { Repository = null, RunAttempt = null, Branch = null },
            Environment = new SessionEnvironment
            {
                Key = "default",
                KeySource = EnvironmentKeySource.Auto,
                RunnerClass = new RunnerClass(),
                Job = new JobIdentity(),
                Runner = new RunnerInfo { Name = "build-agent-07" },
            },
            Tests = [new RunTest { Key = "fp:x", Outcome = RunOutcome.Fail, Attempts = [new RunAttempt { Number = 1, Origin = AttemptOrigin.Initial, Outcome = AttemptOutcome.Fail }] }],
        };
        StatsState state = HistoryModels.State() with { PrunedBefore = null, PrunedRuns = 0, ChangeTotals = null, Folded = [], Aliases = [] };
        StatsShard shard = new()
        {
            Entries = [new StatsEntry { Key = "fp:x", EnvironmentKey = "default", Runs = 1, FlakyRuns = 0, FinalFailures = 1, RunsSinceLastFailure = 0, FirstSeen = HistoryModels.T0, Window = [new WindowSample(HistoryModels.T0, RunOutcome.Fail, null, 1)] }],
        };

        string runText = Encoding.UTF8.GetString(HistoryJson.Write(run));
        Assert.Equal(
            "{\"schemaVersion\":\"1.0\",\"kind\":\"run\",\"producer\":{\"name\":\"xping\",\"version\":\"0.3.0\"},"
            + "\"run\":{\"provider\":\"gitHub\",\"runId\":\"12345\",\"jobAttempt\":\"3\",\"commitSha\":\"" + HistoryModels.Sha + "\","
            + "\"startedAt\":\"2026-11-27T10:00:00.000Z\",\"recordedAt\":\"2026-11-27T10:07:00.250Z\"},"
            + "\"environment\":{\"key\":\"default\",\"keySource\":\"auto\"},\"tests\":[\n"
            + "{\"key\":\"fp:x\",\"outcome\":\"fail\",\"attempts\":[{\"number\":1,\"origin\":\"initial\",\"outcome\":\"fail\"}]}\n]}\n",
            runText);
        Assert.Equal(
            "{\"schemaVersion\":\"1.0\",\"kind\":\"state\",\"producer\":{\"name\":\"xping\",\"version\":\"0.3.0\"},"
            + "\"compactedAt\":\"2026-11-29T10:00:00.000Z\",\"window\":100,\"retainDays\":90,\"prunedRuns\":0,\"folded\":[],\"aliases\":[]}\n",
            Encoding.UTF8.GetString(HistoryJson.Write(state)));
        Assert.Equal("{\"schemaVersion\":\"1.0\",\"kind\":\"shard\",\"entries\":[]}\n", Encoding.UTF8.GetString(HistoryJson.Write(new StatsShard(), 100)));

        JsonNode shardTree = JsonNode.Parse(HistoryJson.Write(shard, 100))!;
        Assert.Null(shardTree["entries"]![0]!["window"]![0]![2]);
        Assert.Equal(["entries/0/window/0/2"], Nulls(shardTree, string.Empty));
        Assert.Empty(Nulls(JsonNode.Parse(runText)!, string.Empty));
    }

    [Fact]
    public void ANewerMajorMakesHistoryUnavailable()
    {
        // Nothing else of a newer major is read: its shape may be anything.
        byte[] newer = Encoding.UTF8.GetBytes("{\"schemaVersion\":\"2.0\",\"kind\":\"whatever\",\"tests\":17}");

        HistoryRead<HistoryMeta> meta = HistoryJson.ReadMeta(newer, HistoryPaths.Meta);
        HistoryRead<RunFile> run = HistoryJson.ReadRun(newer, "runs/a.json");
        HistoryRead<StatsState> state = HistoryJson.ReadState(newer, HistoryPaths.State);
        HistoryRead<StatsShard> shard = HistoryJson.ReadShard(newer, ShardPath, 100);

        Assert.All([meta.Status, run.Status, state.Status, shard.Status], s => Assert.Equal(HistoryReadStatus.NewerMajor, s));
        Assert.Null(run.Value);
        Assert.Equal(DiagnosticCodes.HistoryVersionUnsupported, run.Diagnostic!.Code);
        Assert.Equal(DiagnosticSeverity.Warning, run.Diagnostic.Severity);
        Assert.Equal("runs/a.json", run.Diagnostic.File);
        Assert.Contains("2.0", run.Diagnostic.Message, StringComparison.Ordinal);

        // A major too long for an int is newer too; an older one is invalid.
        Assert.Equal(HistoryReadStatus.NewerMajor, HistoryJson.ReadMeta(Encoding.UTF8.GetBytes("{\"schemaVersion\":\"99999999999.0\"}"), HistoryPaths.Meta).Status);
        HistoryRead<HistoryMeta> older = HistoryJson.ReadMeta(Encoding.UTF8.GetBytes("{\"schemaVersion\":\"0.1\",\"kind\":\"meta\"}"), HistoryPaths.Meta);
        Assert.Equal(HistoryReadStatus.Invalid, older.Status);
        Assert.Equal(DiagnosticCodes.HistoryFileInvalid, older.Diagnostic!.Code);
    }

    [Fact]
    public void ANewerMinorWithUnknownPropertiesReads()
    {
        JsonObject run = JsonNode.Parse(HistoryJson.Write(HistoryModels.Run()))!.AsObject();
        run["schemaVersion"] = "1.7";
        run["findings"] = new JsonObject { ["XP001"] = 2 };
        run["run"]!["queuedAt"] = "2026-11-27T09:00:00.000Z";
        run["environment"]!["runnerClass"]!["os"] = "freebsd";
        run["environment"]!["runner"]!["type"] = "ephemeral";
        run["environment"]!["keySource"] = "inferred";
        JsonObject flaky = run["tests"]!.AsArray().Select(t => t!.AsObject()).Single(t => t["target"] is not null);
        flaky["timeoutBudget"] = new JsonObject { ["kind"] = "adaptive", ["factor"] = 2 };
        flaky["retryPolicy"] = "rerun-failed";
        JsonObject signature = flaky["attempts"]![0]!["signature"]!.AsObject();
        signature["site"] = "testDiscovery";
        signature["quality"] = "partial";
        signature["frames"] = 3;
        JsonObject other = flaky["attempts"]![1]!.AsObject();
        other["signature"] = new JsonObject { ["version"] = 1, ["hash"] = "0123456789abcdef", ["dialect"] = "rust", ["quality"] = "full" };

        HistoryRead<RunFile> read = HistoryJson.ReadRun(Encoding.UTF8.GetBytes(run.ToJsonString()), "runs/a.json");

        RunFile value = HistorySchemaTests.Valid(read);
        Assert.Null(value.Environment.RunnerClass!.Os);
        Assert.Equal(RunnerArch.X64, value.Environment.RunnerClass.Arch);
        Assert.Null(value.Environment.Runner!.Type);
        Assert.Equal(EnvironmentKeySource.Auto, value.Environment.KeySource);
        RunTest test = value.Tests.Single(t => t.Target is not null);
        Assert.Null(test.TimeoutBudget);
        Assert.Null(test.Attempts[0].Signature!.Site);
        Assert.Equal(SignatureQuality.Degraded, test.Attempts[0].Signature!.Quality);

        // A signature in a dialect this version doesn't know compares with nothing, so it is dropped.
        Assert.Null(test.Attempts[1].Signature);

        // The same in a shard's window sample.
        JsonObject shard = JsonNode.Parse(HistoryJson.Write(HistoryModels.Shard(), 100))!.AsObject();
        shard["schemaVersion"] = "1.3";
        JsonObject withTarget = shard["entries"]!.AsArray().Select(e => e!.AsObject()).Single(e => e["target"] is not null);
        withTarget["p95"] = 41.2;
        withTarget["window"]![1]![4]!["dialect"] = "rust";
        StatsShard stats = HistorySchemaTests.Valid(HistoryJson.ReadShard(Encoding.UTF8.GetBytes(shard.ToJsonString()), ShardPath, 100));
        Assert.Null(stats.Entries.Single(e => e.Target is not null).Window[1].Signature);
        Assert.NotNull(stats.Entries.Single(e => e.Target is not null).Window[2].Signature);
    }

    [Fact]
    public void AnUnknownValueInARequiredEnumMakesTheFileInvalid()
    {
        JsonObject state = JsonNode.Parse(HistoryJson.Write(HistoryModels.State()))!.AsObject();
        state["schemaVersion"] = "1.2";
        state["aliases"]![0]!["status"] = "revoked";

        HistoryRead<StatsState> read = HistoryJson.ReadState(Encoding.UTF8.GetBytes(state.ToJsonString()), HistoryPaths.State);

        Assert.Equal(HistoryReadStatus.Invalid, read.Status);
        Assert.Contains("/aliases/0/status", read.Diagnostic!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OversizedFilesAreInvalid()
    {
        // The size is checked before anything is parsed.
        byte[] oversized = new byte[HistoryJson.MaxFileBytes + 1];

        HistoryRead<RunFile> run = HistoryJson.ReadRun(oversized, "runs/a.json");
        Assert.Equal(HistoryReadStatus.Invalid, run.Status);
        Assert.Equal(DiagnosticCodes.HistoryFileInvalid, run.Diagnostic!.Code);
        Assert.Contains("67108865 bytes", run.Diagnostic.Message, StringComparison.Ordinal);
        Assert.Equal(HistoryReadStatus.Invalid, HistoryJson.ReadState(oversized, HistoryPaths.State).Status);
        Assert.Equal(HistoryReadStatus.Invalid, HistoryJson.ReadShard(oversized, ShardPath, 100).Status);

        // At the limit is fine.
        byte[] shard = HistoryJson.Write(HistoryModels.Shard(), 100);
        Assert.True(HistoryJson.ReadShard(shard, ShardPath, 100, maxBytes: shard.Length).IsValid);
        Assert.False(HistoryJson.ReadShard(shard, ShardPath, 100, maxBytes: shard.Length - 1).IsValid);
    }

    [Fact]
    public void WritersRefuseFilesReadersWouldReject()
    {
        RunFile run = HistoryModels.Run();
        int size = HistoryJson.Write(run).Length;

        HistoryWriteException tooLarge = Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(run, maxBytes: size - 1));
        Assert.Contains("over the limit", tooLarge.Message, StringComparison.Ordinal);
        Assert.Equal(size, HistoryJson.Write(run, maxBytes: size).Length);

        RunTest test = run.Tests[0];
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(run with { Run = run.Run with { CommitSha = "HEAD" } }));
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(run with { Run = run.Run with { JobAttempt = " " } }));
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(run with { Tests = [test, test] }));
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(run with { Tests = [test with { Outcome = RunOutcome.Fail }] }));
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(run with { Tests = [test with { DurationMs = double.NaN }] }));
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(run with { Tests = [test with { DurationMs = -1 }] }));
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(run with { Tests = [test with { DurationMs = 1e15 }] }));
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(run with { Tests = [test with { TimeoutBudget = new TimeoutBudget { Kind = TimeoutBudgetKind.Declared } }] }));
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(run with { Aliases = [new RunAlias("fp:a", "fqn:b")] }));

        StatsShard shard = HistoryModels.Shard();
        StatsEntry entry = shard.Entries[0];
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(shard, window: 3));
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(new StatsShard { Entries = [entry with { FinalFailures = 5 }] }, 100));
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(new StatsShard { Entries = [entry with { Window = [] }] }, 100));

        StatsState state = HistoryModels.State();
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(state with { Window = 0 }));
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(state with { Folded = [.. state.Folded, state.Folded[0]] }));
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(state with { Folded = [new FoldedRun("stats/state.json", HistoryModels.T0)] }));
    }

    public static TheoryData<string, string> BrokenEntries { get; } = new()
    {
        { "negativeCounter", "flakyRuns=-1" },
        { "failuresOverRuns", "finalFailures=5" },
        { "sinceLastFailureOverRuns", "runsSinceLastFailure=6" },
        { "windowOverRuns", "runs=3" },
        { "windowOverStateWindow", "stateWindow=3" },
        { "emptyWindow", "window=[]" },
        { "badTimestamp", "firstSeen=2026-13-01T00:00:00.000Z" },
        { "timestampWithoutZone", "firstSeen=2026-11-01T00:00:00.000" },
        { "failWithDuration", "sample2[2]=5" },
        { "passWithSignature", "sample0+signature" },
        { "sampleTooShort", "sample0=short" },
        { "duplicateEntry", "duplicate" },
        { "integerAsFraction", "runs=5.5" },
        { "durationTooLarge", "sample0[2]=1e30" },
    };

    [Theory]
    [MemberData(nameof(BrokenEntries))]
    public void AnEntryBreakingAnInvariantInvalidatesItsShard(string name, string change)
    {
        JsonObject shard = JsonNode.Parse(HistoryJson.Write(HistoryModels.Shard(), 100))!.AsObject();
        JsonArray entries = shard["entries"]!.AsArray();
        JsonObject entry = entries.Select(e => e!.AsObject()).Single(e => e["target"] is not null);
        JsonArray window = entry["window"]!.AsArray();
        int stateWindow = 100;

        switch (change)
        {
            case "flakyRuns=-1": entry["flakyRuns"] = -1; break;
            case "finalFailures=5": entry["finalFailures"] = 5; break;
            case "runsSinceLastFailure=6": entry["runsSinceLastFailure"] = 6; break;
            case "runs=3": entry["runs"] = 3; entry["runsSinceLastFailure"] = 0; break;
            case "stateWindow=3": stateWindow = 3; break;
            case "window=[]": entry["window"] = new JsonArray(); break;
            case "firstSeen=2026-13-01T00:00:00.000Z": entry["firstSeen"] = "2026-13-01T00:00:00.000Z"; break;
            case "firstSeen=2026-11-01T00:00:00.000": entry["firstSeen"] = "2026-11-01T00:00:00.000"; break;
            case "sample2[2]=5": window[2]![2] = 5; break;
            case "sample0+signature": window[0]!.AsArray().Add(window[1]![4]!.DeepClone()); break;
            case "sample0=short": window[0] = new JsonArray(1795773600000, "pass", 1); break;
            case "duplicate": entries.Add(entry.DeepClone()); break;
            case "runs=5.5": entry["runs"] = 5.5; break;
            case "sample0[2]=1e30": window[0]![2] = 1e30; break;
        }

        HistoryRead<StatsShard> read = HistoryJson.ReadShard(Encoding.UTF8.GetBytes(shard.ToJsonString()), ShardPath, stateWindow);

        Assert.True(read.Status == HistoryReadStatus.Invalid, name);
        Assert.Equal(DiagnosticCodes.HistoryFileInvalid, read.Diagnostic!.Code);
        Assert.Equal(ShardPath, read.Diagnostic.File);
    }

    public static TheoryData<string> InvalidSamples { get; } =
        [.. Directory.GetFiles(Path.Combine(HistoryModels.SamplesDirectory, "invalid"), "*.json").Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(InvalidSamples))]
    public void AnInvalidRunFileIsSkippedWithXPD013(string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        byte[] bytes = File.ReadAllBytes(Path.Combine(HistoryModels.SamplesDirectory, "invalid", file));
        string path = "runs/" + file;

        // Each sample is invalid as the kind it claims; run files are the ones readers skip.
        HistoryReadStatus status;
        Diagnostic? diagnostic;
        if (file.StartsWith("state", StringComparison.Ordinal))
            (status, diagnostic) = Outcome(HistoryJson.ReadState(bytes, path));
        else if (file.StartsWith("shard", StringComparison.Ordinal))
            (status, diagnostic) = Outcome(HistoryJson.ReadShard(bytes, path, 100));
        else
            (status, diagnostic) = Outcome(HistoryJson.ReadRun(bytes, path));

        Assert.Equal(HistoryReadStatus.Invalid, status);
        Assert.Equal(DiagnosticCodes.HistoryFileInvalid, diagnostic!.Code);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal(path, diagnostic.File);
        Assert.Contains(path, diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("test")]
    [InlineData("attempt")]
    [InlineData("timeoutBudget")]
    public void ADurationTheWriterCannotHoldMakesTheRunFileInvalid(string where)
    {
        JsonObject run = JsonNode.Parse(HistoryJson.Write(HistoryModels.Run()))!.AsObject();
        JsonObject test = run["tests"]!.AsArray().Select(t => t!.AsObject()).Single(t => t["attempts"] is not null);
        switch (where)
        {
            case "test": test["durationMs"] = 1e30; break;
            case "attempt": test["attempts"]![0]!["durationMs"] = 1e30; break;
            case "timeoutBudget": test["timeoutBudget"]!["ms"] = 1e30; break;
        }

        HistoryRead<RunFile> read = HistoryJson.ReadRun(Encoding.UTF8.GetBytes(run.ToJsonString()), "runs/a.json");

        Assert.Equal(HistoryReadStatus.Invalid, read.Status);
        Assert.Equal(DiagnosticCodes.HistoryFileInvalid, read.Diagnostic!.Code);

        // The limit itself still reads, and the writer can write what it read.
        test["durationMs"] = 100000000000000;
        test["attempts"]![0]!["durationMs"] = 100000000000000;
        test["timeoutBudget"]!["ms"] = 100000000000000;
        RunFile atLimit = HistorySchemaTests.Valid(HistoryJson.ReadRun(Encoding.UTF8.GetBytes(run.ToJsonString()), "runs/a.json"));
        Assert.NotEmpty(HistoryJson.Write(atLimit));
    }

    [Fact]
    public void AFileOfAnotherKindIsInvalid()
    {
        byte[] shard = HistoryJson.Write(HistoryModels.Shard(), 100);

        HistoryRead<RunFile> read = HistoryJson.ReadRun(shard, "runs/a.json");

        Assert.Equal(HistoryReadStatus.Invalid, read.Status);
        Assert.Contains("expected \"run\"", read.Diagnostic!.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{\"schemaVersion\":\"1.0\",\"kind\":\"meta\",\"kind\":\"meta\",\"createdAt\":\"2026-11-27T10:00:00.000Z\",\"producer\":{\"name\":\"xping\",\"version\":\"1\"}}")]
    [InlineData("[]")]
    [InlineData("{\"schemaVersion\":1,\"kind\":\"meta\"}")]
    [InlineData("{\"schemaVersion\":\"1\",\"kind\":\"meta\"}")]
    [InlineData("﻿{")]
    public void MalformedFilesAreInvalid(string json)
    {
        HistoryRead<HistoryMeta> read = HistoryJson.ReadMeta(Encoding.UTF8.GetBytes(json), HistoryPaths.Meta);

        Assert.Equal(HistoryReadStatus.Invalid, read.Status);
        Assert.Equal(DiagnosticCodes.HistoryFileInvalid, read.Diagnostic!.Code);
    }

    private static (HistoryReadStatus Status, Diagnostic? Diagnostic) Outcome<T>(HistoryRead<T> read)
        where T : class => (read.Status, read.Diagnostic);

    private static void AssertRoundTrip<T>(T model, Func<T, byte[]> write, Func<byte[], HistoryRead<T>> read)
        where T : class
    {
        byte[] written = write(model);
        T back = HistorySchemaTests.Valid(read(written));

        Assert.Equivalent(model, back, strict: true);
        Assert.Equal(written, write(back));
    }

    private static List<string> Nulls(JsonNode node, string path)
    {
        List<string> found = [];
        switch (node)
        {
            case JsonObject obj:
                foreach (KeyValuePair<string, JsonNode?> property in obj)
                {
                    string child = path.Length == 0 ? property.Key : path + "/" + property.Key;
                    if (property.Value is null)
                        found.Add(child);
                    else
                        found.AddRange(Nulls(property.Value, child));
                }

                break;
            case JsonArray array:
                for (int i = 0; i < array.Count; i++)
                {
                    string child = path + "/" + i;
                    if (array[i] is null)
                        found.Add(child);
                    else
                        found.AddRange(Nulls(array[i]!, child));
                }

                break;
        }

        return found;
    }
}
