// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Rules.Inputs;
using Xping.History.Fold;
using Xping.History.Model;
using Xping.History.Projection;
using Xping.History.Reading;
using Xping.History.Serialization;
using Xping.History.Stores;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;

namespace Xping.History.Tests.Fold;

/// <summary>A history branch in memory: add run files, compact, read.</summary>
internal sealed class TestHistory
{
    public const string Env = "linux-x64/test";

    public static readonly DateTimeOffset Day0 = new(2026, 6, 1, 10, 0, 0, TimeSpan.Zero);

    private int _runs;
    private int _changes;

    public TestHistory()
    {
        Files[HistoryPaths.Meta] = HistoryJson.Write(HistoryModels.Meta());
    }

    public SortedDictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

    /// <summary>The repository every added run names; none by default.</summary>
    public string? Repository { get; init; }

    /// <summary>The branch every added run names; none by default.</summary>
    public string? Branch { get; init; }

    public static DateTimeOffset Day(double day) => Day0.AddDays(day);

    /// <summary>A time when every run started at or before <paramref name="lastRun"/> is eligible.</summary>
    public static DateTimeOffset After(DateTimeOffset lastRun) => lastRun + HistoryCompaction.SettleTime + TimeSpan.FromMinutes(1);

    public static RunTest Pass(string key, double ms = 10, string? target = null) =>
        new() { Key = key, Target = target, Outcome = RunOutcome.Pass, DurationMs = ms };

    public static RunTest Fail(string key, FailureSignature? signature = null, string? target = null) => new()
    {
        Key = key,
        Target = target,
        Outcome = RunOutcome.Fail,
        Attempts = [new RunAttempt { Number = 1, Origin = AttemptOrigin.Initial, Outcome = AttemptOutcome.Fail, DurationMs = 5, Signature = signature ?? HistoryModels.Signature }],
    };

    public static RunTest Flaky(string key, double ms = 20, string? target = null) => new()
    {
        Key = key,
        Target = target,
        Outcome = RunOutcome.Flaky,
        DurationMs = ms,
        Attempts =
        [
            new RunAttempt { Number = 1, Origin = AttemptOrigin.Initial, Outcome = AttemptOutcome.Fail, DurationMs = 5, Signature = HistoryModels.Signature },
            new RunAttempt { Number = 2, Origin = AttemptOrigin.FrameworkRetry, Outcome = AttemptOutcome.Pass, DurationMs = ms },
        ],
    };

    public static RunAlias Alias(string from, string to) => new(from, to);

    public string Add(DateTimeOffset startedAt, params RunTest[] tests) => Add(startedAt, Env, [], tests);

    public string Add(DateTimeOffset startedAt, string environment, IReadOnlyList<RunAlias> aliases, params RunTest[] tests)
    {
        var run = new RunFile
        {
            Producer = HistoryModels.Producer,
            Run = new RunInfo
            {
                Provider = CiProvider.GitHub,
                Repository = Repository,
                Branch = Branch,
                RunId = (++_runs).ToString("D5", System.Globalization.CultureInfo.InvariantCulture),
                JobAttempt = "1",
                CommitSha = HistoryModels.Sha,
                StartedAt = startedAt,
                RecordedAt = startedAt.AddMinutes(5),
            },
            Environment = new SessionEnvironment { Key = environment, KeySource = EnvironmentKeySource.Override },
            Aliases = aliases,
            Tests = tests,
        };

        return Add(run);
    }

    public string Add(RunFile run)
    {
        string path = RunFileNames.Path(run);
        Files[path] = HistoryJson.Write(run);
        return path;
    }

    public static ChangeFindingCount Finding(string ruleId, int count, int suppressed = 0) => new(ruleId, count, suppressed);

    /// <summary>A change file for a new commit, recorded at <paramref name="recordedAt"/>; returns its path.</summary>
    public string AddChange(DateTimeOffset recordedAt, params ChangeFindingCount[] findings)
    {
        ChangeFile change = NewChange(++_changes, recordedAt, findings);
        string path = HistoryPaths.Change(change.CommitSha);
        Files[path] = HistoryJson.Write(change);
        return path;
    }

    /// <summary>A change file whose commit SHA comes from <paramref name="seed"/>.</summary>
    public static ChangeFile NewChange(int seed, DateTimeOffset recordedAt, params ChangeFindingCount[] findings) => new(
        HistoryModels.Producer,
        Sha(seed),
        Sha(-seed),
        recordedAt,
        findings);

    /// <summary>A distinct 40-character lowercase hex SHA per seed.</summary>
    public static string Sha(int seed) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(BitConverter.GetBytes(seed)), 0, 20);

    public MemorySnapshot Snapshot() => new(Files);

    public async Task<CompactionPlan> CompactAsync(DateTimeOffset now, int window = 100, int retainDays = 3650)
    {
        CompactionPlan plan = await HistoryCompaction.PlanAsync(
            Snapshot(),
            new HistoryOptions { Producer = HistoryModels.Producer, Window = window, RetainDays = retainDays },
            now,
            TestContext.Current.CancellationToken);

        Assert.False(plan.Refused, string.Join("; ", plan.Diagnostics.Select(d => d.Message)));
        foreach (KeyValuePair<string, ReadOnlyMemory<byte>?> change in plan.Changes())
        {
            if (change.Value is { } content)
                Files[change.Key] = content.ToArray();
            else
                Files.Remove(change.Key);
        }

        return plan;
    }

    public Task<HistoryView> ViewAsync(int window = 100, IReadOnlyCollection<string>? declarationKeys = null) =>
        ViewAsync(Snapshot(), window, declarationKeys);

    public static Task<HistoryView> ViewAsync(IHistorySnapshot snapshot, int window = 100, IReadOnlyCollection<string>? declarationKeys = null) =>
        HistoryView.LoadAsync(
            snapshot,
            new HistoryReadOptions { Window = window, DeclarationKeys = declarationKeys },
            TestContext.Current.CancellationToken);

    public StatsState? State =>
        Files.TryGetValue(HistoryPaths.State, out byte[]? state) ? HistoryJson.ReadState(state, HistoryPaths.State).Value : null;

    /// <summary>Every stored entry, by key, environment key, then target.</summary>
    public IReadOnlyList<StatsEntry> Entries =>
    [
        .. Files
            .Where(f => f.Key.StartsWith(HistoryPaths.Shards, StringComparison.Ordinal))
            .SelectMany(f => HistoryJson.ReadShard(f.Value, f.Key, State!.Window).Value!.Entries)
            .OrderBy(e => e.Key, StringComparer.Ordinal)
            .ThenBy(e => e.EnvironmentKey, StringComparer.Ordinal)
            .ThenBy(e => e.Target, StringComparer.Ordinal),
    ];

    public StatsEntry? Entry(string key, string environment = Env, string? target = null) =>
        Entries.SingleOrDefault(e => e.Key == key && e.EnvironmentKey == environment && e.Target == target);

    public IReadOnlyList<string> Runs => [.. Files.Keys.Where(k => k.StartsWith(HistoryPaths.Runs, StringComparison.Ordinal))];

    public IReadOnlyList<string> Changes => [.. Files.Keys.Where(k => k.StartsWith(HistoryPaths.Changes, StringComparison.Ordinal))];

    public IReadOnlyList<string> ShardFiles => [.. Files.Keys.Where(k => k.StartsWith(HistoryPaths.Shards, StringComparison.Ordinal))];

    /// <summary>An entry as its canonical JSON, to compare entries by value.</summary>
    public static string Text(StatsEntry entry) =>
        Encoding.UTF8.GetString(HistoryJson.Write(new StatsShard { Entries = [entry] }, int.MaxValue));

    public static IReadOnlyList<string> Texts(IEnumerable<StatsEntry> entries) => [.. entries.Select(Text)];
}

/// <summary>A snapshot over a copy of some files, counting batch reads.</summary>
internal sealed class MemorySnapshot(IReadOnlyDictionary<string, byte[]> files) : IHistorySnapshot
{
    private readonly Dictionary<string, byte[]> _files = new(files, StringComparer.Ordinal);

    public string Version => "memory";

    public List<IReadOnlyList<string>> Batches { get; } = [];

    public IReadOnlyList<string> List(string prefix) =>
        [.. _files.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal)];

    public Task<ReadOnlyMemory<byte>?> ReadAsync(string path, CancellationToken cancellationToken) =>
        Task.FromResult(_files.TryGetValue(path, out byte[]? content) ? (ReadOnlyMemory<byte>?)content : null);

    public Task<IReadOnlyDictionary<string, ReadOnlyMemory<byte>>> ReadManyAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        Batches.Add(paths);
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> result = paths
            .Where(_files.ContainsKey)
            .Distinct(StringComparer.Ordinal)
            .ToDictionary(p => p, p => (ReadOnlyMemory<byte>)_files[p], StringComparer.Ordinal);
        return Task.FromResult(result);
    }
}
