// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.History.Model;
using Xping.History.Serialization;
using Xping.History.Tests.Fold;
using Xping.History.Verification;
using Xping.Session.Models.Executions;

namespace Xping.History.Tests.Verification;

/// <summary>
/// A history ref built commit by commit in an <see cref="InMemoryHistoryLog"/>: appends and real
/// compactions through <see cref="TestHistory"/>, and hand edits, with a fixed clock.
/// </summary>
internal sealed class HistoryLogBuilder
{
    /// <summary>The verification's clock.</summary>
    public static readonly DateTimeOffset Now = TestHistory.Day(400);

    public InMemoryHistoryLog Log { get; } = new();

    public TestHistory History { get; } = new();

    public SortedDictionary<string, byte[]> Files => History.Files;

    public List<string> Commits { get; } = [];

    public string Tip => Commits[^1];

    /// <summary>Commits the current files on the tip.</summary>
    public string Commit()
    {
        string sha = Commits.Count == 0 ? Log.Add(Files) : Log.Add(Files, Tip);
        Commits.Add(sha);
        return sha;
    }

    /// <summary>Edits the files, then commits them.</summary>
    public string Commit(Action<SortedDictionary<string, byte[]>> edit)
    {
        edit(Files);
        return Commit();
    }

    /// <summary>Commits the current files with the tip and <paramref name="other"/> as parents.</summary>
    public string Merge(string other)
    {
        string sha = Log.Add(Files, Tip, other);
        Commits.Add(sha);
        return sha;
    }

    /// <summary>Adds a run file and commits it; returns its path.</summary>
    public string Append(DateTimeOffset startedAt, params RunTest[] tests)
    {
        string path = History.Add(startedAt, tests);
        Commit();
        return path;
    }

    /// <summary>Adds a run file with aliases and commits it; returns its path.</summary>
    public string Append(DateTimeOffset startedAt, IReadOnlyList<RunAlias> aliases, params RunTest[] tests)
    {
        string path = History.Add(startedAt, TestHistory.Env, aliases, tests);
        Commit();
        return path;
    }

    /// <summary>Adds a change file and commits it; returns its path.</summary>
    public string AppendChange(DateTimeOffset recordedAt, params ChangeFindingCount[] findings)
    {
        string path = History.AddChange(recordedAt, findings);
        Commit();
        return path;
    }

    /// <summary>Runs a real compaction and commits it.</summary>
    public async Task<string> CompactAsync(DateTimeOffset now, int window = 100, int retainDays = 3650)
    {
        await History.CompactAsync(now, window, retainDays);
        return Commit();
    }

    /// <summary>The files as they are now, to restore later.</summary>
    public SortedDictionary<string, byte[]> Save() => new(Files, StringComparer.Ordinal);

    /// <summary>Replaces the files with a saved set.</summary>
    public void Restore(IReadOnlyDictionary<string, byte[]> files)
    {
        Files.Clear();
        foreach (KeyValuePair<string, byte[]> file in files)
            Files[file.Key] = file.Value;
    }

    /// <summary>Rewrites a run file, still valid.</summary>
    public void EditRun(string path, Func<RunFile, RunFile> edit) =>
        Files[path] = HistoryJson.Write(edit(HistoryJson.ReadRun(Files[path], path).Value!));

    /// <summary>Rewrites a run file with another recordedAt, still valid.</summary>
    public void TouchRun(string path) =>
        EditRun(path, r => r with { Run = r.Run with { RecordedAt = r.Run.RecordedAt.AddMinutes(1) } });

    /// <summary>Rewrites a shard, still valid, with the stored window.</summary>
    public void EditShard(string path, Func<StatsShard, StatsShard> edit)
    {
        int window = History.State!.Window;
        Files[path] = HistoryJson.Write(edit(HistoryJson.ReadShard(Files[path], path, window).Value!), window);
    }

    /// <summary>Rewrites <c>state.json</c>, still valid.</summary>
    public void EditState(Func<StatsState, StatsState> edit) =>
        Files[HistoryPaths.State] = HistoryJson.Write(edit(History.State!));

    public Task<HistoryVerification> VerifyAsync(string? upTo = null, IHistoryLog? log = null) =>
        HistoryVerifier.VerifyAsync(log ?? Log, Tip, upTo, Now, TestContext.Current.CancellationToken);
}
