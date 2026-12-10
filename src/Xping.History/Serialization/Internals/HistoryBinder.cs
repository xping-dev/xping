// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.Json.Nodes;
using Xping.Core.Rules.Inputs;
using Xping.History.Model;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;

namespace Xping.History.Serialization.Internals;

/// <summary>
/// Binds a document that passed the schema to the model. The schema has checked shapes and types,
/// so a value that still doesn't fit (an integer written as 1.0, a 13th month) throws
/// <see cref="FormatException"/> or <see cref="InvalidOperationException"/>, and the file is invalid.
/// </summary>
internal static class HistoryBinder
{
    public static HistoryMeta Meta(JsonObject root) => new()
    {
        CreatedAt = Timestamp(root, "createdAt"),
        Producer = Producer(root),
    };

    public static RunFile Run(JsonObject root) => new()
    {
        Producer = Producer(root),
        Run = RunInfo(Object(root, "run")),
        Backfilled = root["backfilled"] is not null,
        Environment = Environment(Object(root, "environment")),
        Aliases = [.. Objects(root["aliases"]).Select(a => new RunAlias(String(a, "from"), String(a, "to")))],
        Tests = [.. Objects(root["tests"]).Select(Test)],
    };

    public static StatsState State(JsonObject root) => new()
    {
        Producer = Producer(root),
        CompactedAt = Timestamp(root, "compactedAt"),
        Window = Int(root, "window"),
        RetainDays = Int(root, "retainDays"),
        PrunedBefore = OptionalTimestamp(root, "prunedBefore"),
        PrunedRuns = Node(root, "prunedRuns").GetValue<long>(),
        ChangeTotals = root["changeTotals"] is JsonObject totals ? ChangeTotals(totals) : null,
        Folded = [.. Objects(root["folded"]).Select(f => new FoldedRun(String(f, "path"), Timestamp(f, "startedAt")))],
        Aliases =
        [
            .. Objects(root["aliases"]).Select(a => new AliasRecord(
                String(a, "from"),
                String(a, "to"),
                String(a, "firstSeen"),
                Timestamp(a, "firstSeenAt"),
                WireNames<AliasStatus>.Parse(String(a, "status")))),
        ],
    };

    public static StatsShard Shard(JsonObject root) => new()
    {
        Entries = [.. Objects(root["entries"]).Select(Entry)],
    };

    public static ChangeFile Change(JsonObject root) => new(
        Producer(root),
        String(root, "commitSha"),
        String(root, "parentSha"),
        Timestamp(root, "recordedAt"),
        Findings(root));

    private static ChangeTotals ChangeTotals(JsonObject totals) => new(
        Int(totals, "analyzed"),
        Int(totals, "withFindings"),
        Timestamp(totals, "firstRecordedAt"),
        Timestamp(totals, "lastRecordedAt"),
        Findings(totals));

    private static ChangeFindingCount[] Findings(JsonObject owner) =>
        [.. Objects(owner["findings"]).Select(f => new ChangeFindingCount(String(f, "ruleId"), Int(f, "count"), Int(f, "suppressed")))];

    private static HistoryProducer Producer(JsonObject root)
    {
        JsonObject producer = Object(root, "producer");
        return new HistoryProducer(String(producer, "name"), String(producer, "version"));
    }

    private static RunInfo RunInfo(JsonObject run) => new()
    {
        Provider = WireNames<CiProvider>.Parse(String(run, "provider")),
        Repository = OptionalString(run, "repository"),
        RunId = String(run, "runId"),
        RunAttempt = OptionalInt(run, "runAttempt"),
        JobAttempt = String(run, "jobAttempt"),
        CommitSha = String(run, "commitSha"),
        Branch = OptionalString(run, "branch"),
        StartedAt = Timestamp(run, "startedAt"),
        RecordedAt = Timestamp(run, "recordedAt"),
    };

    private static SessionEnvironment Environment(JsonObject environment)
    {
        JsonObject? runnerClass = environment["runnerClass"] as JsonObject;
        JsonObject? job = environment["job"] as JsonObject;
        JsonObject? runner = environment["runner"] as JsonObject;

        return new SessionEnvironment
        {
            Key = String(environment, "key"),
            KeySource = WireNames<EnvironmentKeySource>.Parse(String(environment, "keySource")),
            RunnerClass = runnerClass is null ? null : new RunnerClass
            {
                Os = OptionalEnum<RunnerOs>(runnerClass, "os"),
                Arch = OptionalEnum<RunnerArch>(runnerClass, "arch"),
                Image = OptionalString(runnerClass, "image"),
                Pool = OptionalString(runnerClass, "pool"),
                Tags = runnerClass["tags"] is JsonArray tags ? [.. tags.Select(t => t!.GetValue<string>())] : null,
            },
            Job = job is null ? null : new JobIdentity
            {
                Name = OptionalString(job, "name"),
                MatrixLeg = OptionalString(job, "matrixLeg"),
            },

            // runner.name is never read: it is sensitive, and the schema refuses a file that has it.
            Runner = runner is null ? null : new RunnerInfo
            {
                Type = OptionalEnum<RunnerType>(runner, "type"),
                CpuCount = OptionalInt(runner, "cpuCount"),
            },
        };
    }

    private static RunTest Test(JsonObject test) => new()
    {
        Key = String(test, "key"),
        Target = OptionalString(test, "target"),
        Outcome = WireNames<RunOutcome>.Parse(String(test, "outcome")),
        DurationMs = OptionalDouble(test, "durationMs"),
        TimeoutBudget = test["timeoutBudget"] is JsonObject budget ? Budget(budget) : null,
        Attempts =
        [
            .. Objects(test["attempts"]).Select(a => new RunAttempt
            {
                Number = Int(a, "number"),
                Origin = WireNames<AttemptOrigin>.Parse(String(a, "origin")),
                Outcome = WireNames<AttemptOutcome>.Parse(String(a, "outcome")),
                DurationMs = OptionalDouble(a, "durationMs"),
                Signature = a["signature"] is JsonObject signature ? Signature(signature) : null,
                Excerpt = OptionalString(a, "excerpt"),
            }),
        ],
    };

    private static TimeoutBudget Budget(JsonObject budget) =>
        WireNames<TimeoutBudgetKind>.Parse(String(budget, "kind")) == TimeoutBudgetKind.Infinite
            ? TimeoutBudget.Infinite
            : TimeoutBudget.Declared(TimeSpan.FromTicks(checked((long)Math.Round(
                Node(budget, "ms").GetValue<decimal>() * TimeSpan.TicksPerMillisecond, MidpointRounding.AwayFromZero))));

    private static StatsEntry Entry(JsonObject entry) => new()
    {
        Key = String(entry, "key"),
        EnvironmentKey = String(entry, "environmentKey"),
        Target = OptionalString(entry, "target"),
        Runs = Int(entry, "runs"),
        FlakyRuns = Int(entry, "flakyRuns"),
        FinalFailures = Int(entry, "finalFailures"),
        RunsSinceLastFailure = Int(entry, "runsSinceLastFailure"),
        FirstSeen = Timestamp(entry, "firstSeen"),
        LastFailure = OptionalTimestamp(entry, "lastFailure"),
        Window = [.. ((JsonArray)Node(entry, "window")).Select(s => Sample((JsonArray)s!))],
    };

    private static WindowSample Sample(JsonArray sample) => new(
        DateTimeOffset.FromUnixTimeMilliseconds(sample[0]!.GetValue<long>()),
        WireNames<RunOutcome>.Parse(sample[1]!.GetValue<string>()),
        sample[2]?.GetValue<double>(),
        sample[3]!.GetValue<int>(),
        sample.Count > 4 && sample[4] is JsonObject signature ? Signature(signature) : null);

    private static FailureSignature Signature(JsonObject signature) => new()
    {
        Version = Int(signature, "version"),
        Hash = String(signature, "hash"),
        Dialect = WireNames<SignatureDialect>.Parse(String(signature, "dialect")),
        Quality = WireNames<SignatureQuality>.Parse(String(signature, "quality")),
        ExceptionType = OptionalString(signature, "exceptionType"),
        Site = OptionalEnum<FailureSite>(signature, "site"),
    };

    private static JsonNode Node(JsonObject owner, string name) =>
        owner[name] ?? throw new FormatException($"'{name}' is missing.");

    private static JsonObject Object(JsonObject owner, string name) => (JsonObject)Node(owner, name);

    private static IEnumerable<JsonObject> Objects(JsonNode? array) =>
        array is JsonArray items ? items.Select(i => (JsonObject)i!) : [];

    private static string String(JsonObject owner, string name) => Node(owner, name).GetValue<string>();

    private static string? OptionalString(JsonObject owner, string name) => owner[name]?.GetValue<string>();

    private static int Int(JsonObject owner, string name) => Node(owner, name).GetValue<int>();

    private static int? OptionalInt(JsonObject owner, string name) => owner[name]?.GetValue<int>();

    private static double? OptionalDouble(JsonObject owner, string name) => owner[name]?.GetValue<double>();

    private static TEnum? OptionalEnum<TEnum>(JsonObject owner, string name)
        where TEnum : struct, Enum =>
        OptionalString(owner, name) is { } value ? WireNames<TEnum>.Parse(value) : null;

    private static DateTimeOffset Timestamp(JsonObject owner, string name) => ParseTimestamp(String(owner, name));

    private static DateTimeOffset? OptionalTimestamp(JsonObject owner, string name) =>
        OptionalString(owner, name) is { } value ? ParseTimestamp(value) : null;

    // The schema has checked the shape (UTC, Z suffix); this checks the date itself exists.
    private static DateTimeOffset ParseTimestamp(string text) =>
        DateTimeOffset.Parse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
