// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics;
using System.Globalization;
using System.Text;
using Xping.History.Fold;
using Xping.History.Model;
using Xping.History.Projection;
using Xping.History.Reading;
using Xping.History.Serialization;
using Xping.History.Stores;
using Xping.Session.Models.Environments;

namespace Xping.History.Tests.Size;

/// <summary>
/// Builds a history in a local bare repository, one commit per run and one compaction a day, through
/// the real writers and the real fold, then measures what Spec 006 §12 asks for.
/// </summary>
internal static class HistorySizeGenerator
{
    public const string Branch = "xping-history";

    // A Monday, so the first five days are weekdays.
    private static readonly DateTimeOffset Start = new(2026, 1, 5, 0, 0, 0, TimeSpan.Zero);

    /// <summary>The day after the scenario's last: a clock for reading or verifying what it wrote.</summary>
    public static DateTimeOffset End(HistorySizeScenario scenario) => Start.AddDays(scenario.Days + 1);

    public static async Task<HistorySizeReport> RunAsync(HistorySizeScenario scenario, string root, CancellationToken cancellationToken)
    {
        GeneratedHistory history = await BuildAsync(scenario, root, cancellationToken);
        return await MeasureAsync(history, cancellationToken);
    }

    /// <summary>Writes the scenario's history into <c>history.git</c> under <paramref name="root"/>.</summary>
    public static async Task<GeneratedHistory> BuildAsync(HistorySizeScenario scenario, string root, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(root);
        var git = new GitCli(root);
        string repository = Path.Combine(root, "history.git");
        await git.RunAsync(["init", "-q", "--bare", repository], cancellationToken);
        await git.RunAsync(["-C", repository, "config", "uploadpack.allowFilter", "true"], cancellationToken);

        var population = new TestPopulation(scenario.Tests, seed: 6);
        SessionEnvironment[] environments = [.. Enumerable.Range(0, scenario.Environments).Select(TestPopulation.Environment)];
        var options = new HistoryOptions { Producer = HistoryModels.Producer, Window = scenario.Window, RetainDays = scenario.RetainDays };
        var tree = new GeneratedTree();
        var generation = Stopwatch.StartNew();
        var compaction = new Stopwatch();
        int runs = 0;
        int compactions = 0;
        int rebuilt = 0;
        long runBytes = 0;

        await using (var import = new FastImport(git, repository, Branch, cancellationToken))
        {
            byte[] meta = HistoryJson.Write(new HistoryMeta { CreatedAt = Start, Producer = HistoryModels.Producer });
            tree.Apply(HistoryPaths.Meta, meta);
            await import.CommitAsync(Start, "meta", [new(HistoryPaths.Meta, meta)]);

            for (int day = 0; day < scenario.Days; day++)
            {
                DateTimeOffset date = Start.AddDays(day);

                // Compaction runs at night, before the day's jobs.
                compaction.Start();
                DateTimeOffset now = date.AddHours(2);
                CompactionPlan plan = await HistoryCompaction.PlanAsync(tree, options, now, cancellationToken);
                if (plan.Refused)
                    throw new InvalidOperationException($"Compaction refused: {string.Join("; ", plan.Diagnostics.Select(d => d.Message))}");

                IReadOnlyDictionary<string, ReadOnlyMemory<byte>?> changes = plan.Changes();
                compaction.Stop();
                if (changes.Count > 0)
                {
                    foreach (KeyValuePair<string, ReadOnlyMemory<byte>?> change in changes)
                        tree.Apply(change.Key, change.Value?.ToArray());

                    // Folded runs are never read again by the fold or the view; dropping their bytes
                    // keeps memory to the pending runs.
                    foreach (string path in plan.FoldedRuns)
                        tree.Forget(path);

                    // A late run, started before the settle time, lands between the plan and its
                    // commit: the compaction is rebuilt on the newer tip (Spec 026 §6.5 step 4), and the
                    // verifier replays it once more, from the commit it was planned on (Spec 084 §4.3 step 5).
                    if (scenario.LateRunEveryDays > 0 && day % scenario.LateRunEveryDays == 0)
                    {
                        RunFile late = population.Run(++runs, now - HistoryCompaction.SettleTime - TimeSpan.FromHours(1), environments[0]);
                        byte[] content = HistoryJson.Write(late);
                        string path = RunFileNames.Path(late);
                        runBytes += content.Length;
                        tree.Apply(path, content);
                        await import.CommitAsync(now, "record " + path, [new(path, content)]);
                        rebuilt++;
                    }

                    compactions++;
                    await import.CommitAsync(now, "compact", changes);
                }

                if (date.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday)
                    continue;

                for (int run = 0; run < scenario.RunsPerWeekday; run++)
                {
                    for (int e = 0; e < environments.Length; e++)
                    {
                        DateTimeOffset startedAt = date.AddHours(7).AddMinutes((run * 60) + e);
                        RunFile file = population.Run(++runs, startedAt, environments[e]);
                        byte[] content = HistoryJson.Write(file);
                        string path = RunFileNames.Path(file);
                        runBytes += content.Length;
                        tree.Apply(path, content);
                        await import.CommitAsync(file.Run.RecordedAt, "record " + path, [new(path, content)]);
                    }
                }
            }
        }

        generation.Stop();
        string tip = await git.TextAsync(["-C", repository, "rev-parse", "refs/heads/" + Branch], cancellationToken);
        return new GeneratedHistory(
            scenario, git, repository, tip, tree, population, runs, compactions, rebuilt, runBytes, generation.Elapsed, compaction.Elapsed);
    }

    private static async Task<HistorySizeReport> MeasureAsync(GeneratedHistory history, CancellationToken cancellationToken)
    {
        (HistorySizeScenario scenario, GitCli git, string repository, _, GeneratedTree tree, TestPopulation population, int runs, _, _, long runBytes, _, _) = history;
        string root = git.Root;
        StatsState state = HistoryJson.ReadState(tree.Bytes(HistoryPaths.State), HistoryPaths.State).Value
            ?? throw new InvalidOperationException("No valid state.json.");
        var folded = new HashSet<string>(state.Folded.Select(f => f.Path), StringComparer.Ordinal);
        string[] retained = [.. tree.List(HistoryPaths.Runs)];
        string[] pending = [.. retained.Where(p => !folded.Contains(p))];
        string[] declarations = [.. Enumerable.Range(0, scenario.DeclarationsRead).Select(i => population.Keys[i * population.Keys.Length / scenario.DeclarationsRead])];
        string[] shards = [.. tree.List(HistoryPaths.Shards)];
        string[] checkReads = [HistoryPaths.State, .. declarations.Select(HistoryPaths.Shard).Distinct(StringComparer.Ordinal), .. pending];

        (TimeSpan loadAll, HistoryView all) = await TimeLoadAsync(tree, scenario.Window, null, cancellationToken);
        (TimeSpan loadSome, HistoryView some) = await TimeLoadAsync(tree, scenario.Window, declarations, cancellationToken);

        // The objects a fetch of the current tree would send, by kind.
        Dictionary<string, string> blobs = await BlobsAsync(git, repository, cancellationToken);
        string depth1 = Path.Combine(root, "depth1.git");
        await git.RunAsync(["clone", "-q", "--bare", "--depth=1", "--branch", Branch, GitCli.Url(repository), depth1], cancellationToken);
        string blobless = Path.Combine(root, "blobless.git");
        await git.RunAsync(["clone", "-q", "--bare", "--depth=1", "--filter=blob:none", "--branch", Branch, GitCli.Url(repository), blobless], cancellationToken);

        // fast-import only deltas a blob against the previous version at its own path, and plain gc
        // reuses those deltas. A full delta search across paths gives what one commit per run plus a
        // thorough repack would (git-fast-import(1) recommends this after an import).
        await git.RunAsync(["-C", repository, "repack", "-q", "-a", "-d", "-f", "--window=250", "--depth=50"], cancellationToken);
        HistorySizeSplit split = await SplitAsync(git, repository, cancellationToken);

        return new HistorySizeReport
        {
            Scenario = scenario,
            RunFiles = runs,
            RunFilesPlainBytes = runBytes,
            RetainedRuns = retained.Length,
            PendingRuns = pending.Length,
            Entries = all.Entries.Count,
            ViewDiagnostics = all.Diagnostics.Count + some.Diagnostics.Count,
            DeclarationEntries = some.Entries.Count,
            ShardsPlainBytes = shards.Sum(s => (long)tree.Bytes(s).Length),
            RetainedRunsPlainBytes = retained.Where(p => !folded.Contains(p)).Sum(p => (long)tree.Bytes(p).Length)
                + retained.Count(folded.Contains) * (runs == 0 ? 0 : runBytes / runs),
            Depth1PackBytes = GitCli.PackBytes(depth1),
            Depth1ShardBytes = await PackAsync(git, repository, shards.Append(HistoryPaths.State).Select(p => blobs[p]), cancellationToken),
            Depth1RunBytes = await PackAsync(git, repository, retained.Select(p => blobs[p]), cancellationToken),
            BloblessPackBytes = GitCli.PackBytes(blobless),
            CheckBlobBytes = await PackAsync(git, repository, checkReads.Select(p => blobs[p]), cancellationToken),
            CheckBlobPlainBytes = checkReads.Sum(p => (long)tree.Bytes(p).Length),
            RepackedRepositoryBytes = GitCli.PackBytes(repository),
            Split = split,
            LoadAllShards = loadAll,
            LoadDeclarations = loadSome,
            Generation = history.Generation,
            Compaction = history.Compaction,
        };
    }

    private static async Task<(TimeSpan Time, HistoryView View)> TimeLoadAsync(
        IHistorySnapshot snapshot, int window, IReadOnlyCollection<string>? declarations, CancellationToken cancellationToken)
    {
        var options = new HistoryReadOptions { Window = window, DeclarationKeys = declarations };
        HistoryView view = await HistoryView.LoadAsync(snapshot, options, cancellationToken);
        TimeSpan best = TimeSpan.MaxValue;
        for (int i = 0; i < 3; i++)
        {
            var watch = Stopwatch.StartNew();
            view = await HistoryView.LoadAsync(snapshot, options, cancellationToken);
            best = watch.Elapsed < best ? watch.Elapsed : best;
        }

        return (best, view);
    }

    private static async Task<Dictionary<string, string>> BlobsAsync(GitCli git, string repository, CancellationToken cancellationToken)
    {
        string listing = await git.TextAsync(["-C", repository, "ls-tree", "-r", Branch], cancellationToken);
        var blobs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string line in listing.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            // "<mode> blob <sha>\t<path>"
            string[] parts = line.Split('\t');
            blobs[parts[1]] = parts[0].Split(' ')[2];
        }

        return blobs;
    }

    /// <summary>
    /// The packed bytes of every object of the repository by what it holds (FU-006-0001): the bytes each
    /// object takes in the pack, deltas included, so the parts add up to the repository's size.
    /// </summary>
    private static async Task<HistorySizeSplit> SplitAsync(GitCli git, string repository, CancellationToken cancellationToken)
    {
        // "<oid> <path>" for blobs and trees (the first path that reaches the object), "<oid>" for commits.
        var paths = new Dictionary<string, string>(StringComparer.Ordinal);
        string objects = await git.TextAsync(["-C", repository, "rev-list", "--objects", "--all"], cancellationToken);
        foreach (string line in objects.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            int space = line.IndexOf(' ', StringComparison.Ordinal);
            if (space > 0)
                paths[line[..space]] = line[(space + 1)..];
        }

        long runs = 0, shards = 0, state = 0, otherBlobs = 0, trees = 0, commits = 0;
        string sizes = await git.TextAsync(
            ["-C", repository, "cat-file", "--batch-all-objects", "--batch-check=%(objectname) %(objecttype) %(objectsize:disk)"],
            cancellationToken);
        foreach (string line in sizes.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = line.Split(' ');
            long size = long.Parse(parts[2], CultureInfo.InvariantCulture);
            string path = paths.GetValueOrDefault(parts[0], string.Empty);
            if (parts[1] == "commit")
                commits += size;
            else if (parts[1] == "tree")
                trees += size;
            else if (path.StartsWith(HistoryPaths.Runs, StringComparison.Ordinal))
                runs += size;
            else if (path.StartsWith(HistoryPaths.Shards, StringComparison.Ordinal))
                shards += size;
            else if (path == HistoryPaths.State)
                state += size;
            else
                otherBlobs += size;
        }

        return new HistorySizeSplit(runs, shards, state, otherBlobs, trees, commits);
    }

    /// <summary>The size of a pack of just these objects, deltified as a fetch would send them.</summary>
    private static async Task<long> PackAsync(GitCli git, string repository, IEnumerable<string> objects, CancellationToken cancellationToken)
    {
        byte[] list = Encoding.ASCII.GetBytes(string.Concat(objects.Distinct(StringComparer.Ordinal).Select(o => o + "\n")));
        byte[] pack = await git.RunAsync(
            ["-C", repository, "pack-objects", "--stdout", "-q"],
            cancellationToken,
            async stdin => await stdin.WriteAsync(list, cancellationToken));
        return pack.Length;
    }

    /// <summary>The generator's working tree; folded runs keep their path but drop their bytes.</summary>
    internal sealed class GeneratedTree : IHistorySnapshot
    {
        private readonly SortedDictionary<string, byte[]?> _files = new(StringComparer.Ordinal);

        public string Version => "generated";

        public void Apply(string path, byte[]? content)
        {
            if (content is null)
                _files.Remove(path);
            else
                _files[path] = content;
        }

        public void Forget(string path)
        {
            if (_files.ContainsKey(path))
                _files[path] = null;
        }

        public byte[] Bytes(string path) =>
            _files[path] ?? throw new InvalidOperationException($"{path} was folded and its bytes dropped.");

        public IReadOnlyList<string> List(string prefix) =>
            [.. _files.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal))];

        public Task<ReadOnlyMemory<byte>?> ReadAsync(string path, CancellationToken cancellationToken) =>
            Task.FromResult(_files.ContainsKey(path) ? (ReadOnlyMemory<byte>?)Bytes(path) : null);

        public Task<IReadOnlyDictionary<string, ReadOnlyMemory<byte>>> ReadManyAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken)
        {
            IReadOnlyDictionary<string, ReadOnlyMemory<byte>> result = paths
                .Where(_files.ContainsKey)
                .Distinct(StringComparer.Ordinal)
                .ToDictionary(p => p, p => (ReadOnlyMemory<byte>)Bytes(p), StringComparer.Ordinal);
            return Task.FromResult(result);
        }
    }
}

/// <summary>
/// A history the generator wrote: the bare repository and its tip, the final tree (folded runs keep
/// their path, not their bytes), and what was written.
/// </summary>
/// <param name="Rebuilt">Compactions rebuilt over a late run (Spec 084 §10).</param>
internal sealed record GeneratedHistory(
    HistorySizeScenario Scenario,
    GitCli Git,
    string Repository,
    string Tip,
    HistorySizeGenerator.GeneratedTree Tree,
    TestPopulation Population,
    int Runs,
    int Compactions,
    int Rebuilt,
    long RunBytes,
    TimeSpan Generation,
    TimeSpan Compaction);

/// <summary>The repacked repository's bytes by what the objects hold (FU-006-0001).</summary>
internal sealed record HistorySizeSplit(long Runs, long Shards, long State, long OtherBlobs, long Trees, long Commits)
{
    public long Total => Runs + Shards + State + OtherBlobs + Trees + Commits;
}

/// <summary>What the generator measured (Spec 006 §12).</summary>
internal sealed record HistorySizeReport
{
    public required HistorySizeScenario Scenario { get; init; }

    public required int RunFiles { get; init; }

    public required long RunFilesPlainBytes { get; init; }

    public required int RetainedRuns { get; init; }

    public required int PendingRuns { get; init; }

    public required int Entries { get; init; }

    public required int DeclarationEntries { get; init; }

    public required int ViewDiagnostics { get; init; }

    public required long ShardsPlainBytes { get; init; }

    /// <summary>Pending runs exactly; folded retained runs at the average run size, since their bytes were dropped.</summary>
    public required long RetainedRunsPlainBytes { get; init; }

    public required long Depth1PackBytes { get; init; }

    public required long Depth1ShardBytes { get; init; }

    public required long Depth1RunBytes { get; init; }

    public required long BloblessPackBytes { get; init; }

    public required long CheckBlobBytes { get; init; }

    public required long CheckBlobPlainBytes { get; init; }

    public required long RepackedRepositoryBytes { get; init; }

    public required HistorySizeSplit Split { get; init; }

    public required TimeSpan LoadAllShards { get; init; }

    public required TimeSpan LoadDeclarations { get; init; }

    public required TimeSpan Generation { get; init; }

    public required TimeSpan Compaction { get; init; }

    public string ToMarkdown()
    {
        HistorySizeScenario s = Scenario;
        var text = new StringBuilder();
        Line($"Scenario: {s.Tests} tests × {s.Environments} environments, {s.RunsPerWeekday} runs per weekday per environment, window {s.Window}, retainDays {s.RetainDays}, {s.Days} days, {s.DeclarationsRead} declarations read.");
        Line("");
        Line("| Measure | Value |");
        Line("|---|---|");
        Line($"| Run files written | {RunFiles}, {Mb(RunFilesPlainBytes)} plain, {Kb(RunFiles == 0 ? 0 : RunFilesPlainBytes / RunFiles)} each |");
        Line($"| Run files on the branch at the end | {RetainedRuns} ({PendingRuns} pending), ~{Mb(RetainedRunsPlainBytes)} plain |");
        Line($"| Entries | {Entries}, {Mb(ShardsPlainBytes)} plain in shards, {Kb(Entries == 0 ? 0 : ShardsPlainBytes / Entries)} each |");
        Line($"| Fetch `--depth=1` (received pack) | {Mb(Depth1PackBytes)} |");
        Line($"| … of which shards and `state.json` (packed alone) | {Mb(Depth1ShardBytes)} |");
        Line($"| … of which run files (packed alone) | {Mb(Depth1RunBytes)} |");
        Line($"| Blobless fetch `--depth=1 --filter=blob:none` | {Mb(BloblessPackBytes)} |");
        Line($"| Blobs `check` reads (`state.json`, {s.DeclarationsRead} declarations' shards, pending runs) | {Mb(CheckBlobBytes)} packed, {Mb(CheckBlobPlainBytes)} plain |");
        Line($"| Blobless total for `check` | {Mb(BloblessPackBytes + CheckBlobBytes)} |");
        Line($"| Load all shards and pending runs (`HistoryView`, best of 3) | {Ms(LoadAllShards)} |");
        Line($"| Load {s.DeclarationsRead} declarations and pending runs | {Ms(LoadDeclarations)} |");
        Line($"| Repository after `git repack -a -d -f --window=250 --depth=50` (every commit of the period) | {Mb(RepackedRepositoryBytes)} |");
        Line($"| … run files / shards / `state.json` | {Mb(Split.Runs)} / {Mb(Split.Shards)} / {Mb(Split.State)} |");
        Line($"| … trees / commits / other files | {Mb(Split.Trees)} / {Mb(Split.Commits)} / {Mb(Split.OtherBlobs)} |");
        Line($"| Generation (all), of which compaction | {Ms(Generation)}, {Ms(Compaction)} |");
        return text.ToString();

        void Line(string line) => text.Append(line).Append('\n');
    }

    private static string Mb(long bytes) => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1_000_000.0:0.0} MB");

    private static string Kb(long bytes) => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1_000.0:0.0} KB");

    private static string Ms(TimeSpan time) => string.Create(CultureInfo.InvariantCulture, $"{time.TotalMilliseconds:0} ms");
}
