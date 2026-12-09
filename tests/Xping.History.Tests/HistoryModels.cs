// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.Inputs;
using Xping.History.Model;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;
using Xping.Testing;

namespace Xping.History.Tests;

/// <summary>Models with every property set, and the sample history's paths.</summary>
internal static class HistoryModels
{
    public const string Fingerprinted = "fp:3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93";
    public const string RemovesItem = "fqn:Acme.Shop.Tests.CartTests.RemovesItem";
    public const string AddsItem = "fqn:Acme.Shop.Tests.CartTests.AddsItem";
    public const string Sha = "1a2b3c4d5e6f708192a3b4c5d6e7f8091a2b3c4d";

    public static readonly HistoryProducer Producer = new("xping", "0.3.0");

    public static readonly DateTimeOffset T0 = new(2026, 11, 27, 10, 0, 0, TimeSpan.Zero);

    public static string SamplesDirectory { get; } = RepositoryPaths.Combine("samples", "history");

    public static FailureSignature Signature { get; } = new()
    {
        Version = 1,
        Hash = "9c1e8d4a4f6b9a0c",
        Dialect = SignatureDialect.DotNet,
        Quality = SignatureQuality.Full,
        ExceptionType = "System.TimeoutException",
        Site = FailureSite.TestBody,
    };

    public static HistoryMeta Meta() => new() { CreatedAt = T0, Producer = Producer };

    public static RunFile Run() => new()
    {
        Producer = Producer,
        Run = new RunInfo
        {
            Provider = CiProvider.GitHub,
            Repository = "acme/shop",
            RunId = "12345",
            RunAttempt = 2,
            JobAttempt = "3",
            CommitSha = Sha,
            Branch = "main",
            StartedAt = T0,
            RecordedAt = T0.AddMinutes(7).AddMilliseconds(250),
        },
        Backfilled = true,
        Environment = new SessionEnvironment
        {
            Key = "linux-x64/test",
            KeySource = EnvironmentKeySource.Override,
            RunnerClass = new RunnerClass { Os = RunnerOs.Linux, Arch = RunnerArch.X64, Image = "ubuntu24", Pool = "default", Tags = ["docker", "big"] },
            Job = new JobIdentity { Name = "test", MatrixLeg = "net8" },
            Runner = new RunnerInfo { Type = RunnerType.Hosted, CpuCount = 4 },
        },
        Aliases = [new RunAlias("fqn:Z.T.M", "fp:z"), new RunAlias(AddsItem, Fingerprinted)],
        Tests =
        [
            new RunTest
            {
                Key = RemovesItem,
                Target = "net8.0",
                Outcome = RunOutcome.Flaky,
                DurationMs = 40.1,
                TimeoutBudget = TimeoutBudget.Declared(TimeSpan.FromSeconds(5)),
                Attempts =
                [
                    new RunAttempt { Number = 2, Origin = AttemptOrigin.FrameworkRetry, Outcome = AttemptOutcome.Pass, DurationMs = 40.1 },
                    new RunAttempt { Number = 1, Origin = AttemptOrigin.Initial, Outcome = AttemptOutcome.Timeout, DurationMs = 5001, Signature = Signature, Excerpt = "expected <n> but was <n>" },
                ],
            },
            new RunTest { Key = RemovesItem, Outcome = RunOutcome.Fail, TimeoutBudget = TimeoutBudget.Infinite },
            new RunTest { Key = Fingerprinted, Outcome = RunOutcome.Pass, DurationMs = 12.5 },
        ],
    };

    public static StatsState State() => new()
    {
        Producer = Producer,
        CompactedAt = T0.AddDays(2),
        Window = 100,
        RetainDays = 90,
        PrunedBefore = T0.AddDays(-90),
        PrunedRuns = 12,
        ChangeTotals = new ChangeTotals(
            3,
            1,
            T0.AddDays(-100),
            T0.AddDays(-91),
            [new ChangeFindingCount("XP003", 0, 1), new ChangeFindingCount("XP001", 2, 0)]),
        Folded =
        [
            new FoldedRun("runs/b.json", T0.AddDays(1)),
            new FoldedRun("runs/a.json", T0),
        ],
        Aliases =
        [
            new AliasRecord(AddsItem, Fingerprinted, "runs/b.json", T0.AddDays(1), AliasStatus.Applied),
            new AliasRecord(AddsItem, "fp:other", "runs/c.json", T0.AddDays(3), AliasStatus.Superseded),
        ],
    };

    public static StatsShard Shard() => new()
    {
        Entries =
        [
            new StatsEntry
            {
                Key = RemovesItem,
                EnvironmentKey = "linux-x64/test",
                Target = "net8.0",
                Runs = 5,
                FlakyRuns = 1,
                FinalFailures = 1,
                RunsSinceLastFailure = 1,
                FirstSeen = T0,
                LastFailure = T0.AddDays(3),
                Window =
                [
                    new WindowSample(T0.AddDays(1), RunOutcome.Pass, 38.75, 1),
                    new WindowSample(T0.AddDays(2), RunOutcome.Flaky, 40.1, 2, Signature),
                    new WindowSample(T0.AddDays(3), RunOutcome.Fail, null, 1, Signature),
                    new WindowSample(T0.AddDays(4), RunOutcome.Pass, null, 1),
                ],
            },
            new StatsEntry
            {
                Key = RemovesItem,
                EnvironmentKey = "linux-x64/test",
                Runs = 1,
                FlakyRuns = 0,
                FinalFailures = 0,
                RunsSinceLastFailure = 1,
                FirstSeen = T0,
                Window = [new WindowSample(T0, RunOutcome.Pass, 1, 1)],
            },
        ],
    };
}
