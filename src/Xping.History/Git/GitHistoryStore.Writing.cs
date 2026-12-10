// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using Xping.Core.Git;
using Xping.History.Git.Internals;
using Xping.History.Model;
using Xping.History.Serialization;
using Xping.History.Stores;
using Xping.History.Verification;

namespace Xping.History.Git;

// The write path (Spec 026 §6): commits built with plumbing on the fetched tip, never in a
// working tree, pushed without force, rebuilt on the new tip after a race.
// TODO(spec 087): the outputs overload of AppendRunsAsync and output writes in compactions
// (Spec 087 §6.3), with outputs in the landed check. IHistoryStore has none yet (Spec 026 §16).
public sealed partial class GitHistoryStore
{
    private const string AuthorName = "xping";
    private const string AuthorEmail = "history@xping.invalid";
    private const string StatsFolder = "stats";

    private static readonly TimeSpan BackOffStart = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan BackOffCap = TimeSpan.FromSeconds(4);

    // Tree IDs name their content, so a listing never goes stale.
    private readonly Dictionary<string, IReadOnlyList<TreeEntry>> _trees = new(StringComparer.Ordinal);

    /// <inheritdoc/>
    public async Task<AppendResult> AppendRunAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        return (await AppendRunsAsync([new(path, content)], cancellationToken).ConfigureAwait(false))[0];
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">The store isn't writable.</exception>
    /// <exception cref="HistoryStoreException">The write failed (Spec 026 §6.4).</exception>
    public async Task<IReadOnlyList<AppendResult>> AppendRunsAsync(
        IReadOnlyList<KeyValuePair<string, ReadOnlyMemory<byte>>> files, CancellationToken cancellationToken)
    {
        KeyValuePair<string, ReadOnlyMemory<byte>>[] batch = StorePaths.CheckAppend(files, nameof(files));
        RequireWritable();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureRepo(cancellationToken);
            string[] blobs = [.. batch.Select(f => HashObject(f.Value, cancellationToken))];
            string? lastCommit = null;
            AppendResult[]? lastResults = null;

            return await WriteAsync<IReadOnlyList<AppendResult>>(
                (tip, root, mayHaveLanded) =>
                {
                    TreeEntry?[] existing = [.. batch.Select(f => root is null ? null : Lookup(root, f.Key, cancellationToken))];

                    // A push whose status never came back may have landed (§6.4).
                    if (mayHaveLanded && lastResults is not null
                        && (tip == lastCommit || Enumerable.Range(0, batch.Length).All(i => lastResults[i] != AppendResult.Added || existing[i]?.Id == blobs[i])))
                    {
                        return new WriteStep<IReadOnlyList<AppendResult>>(null, lastResults);
                    }

                    AppendResult[] results = [.. existing.Select(e => e is null ? AppendResult.Added : AppendResult.AlreadyExists)];
                    string[] added = [.. Enumerable.Range(0, batch.Length).Where(i => results[i] == AppendResult.Added).Select(i => batch[i].Key)];
                    if (added.Length == 0)
                        return new WriteStep<IReadOnlyList<AppendResult>>(null, results);

                    List<KeyValuePair<string, string?>> edits = [.. Enumerable.Range(0, batch.Length)
                        .Where(i => results[i] == AppendResult.Added)
                        .Select(i => new KeyValuePair<string, string?>(batch[i].Key, blobs[i]))];
                    if (tip is null)
                        edits.Add(new(HistoryPaths.Meta, HashObject(NewMeta(), cancellationToken)));

                    lastCommit = Commit(_repo!, tip, BuildTree(root, edits, cancellationToken), AppendMessage(added), cancellationToken);
                    lastResults = results;
                    return new WriteStep<IReadOnlyList<AppendResult>>(lastCommit, results);
                },
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    // Spec 026 §6.2: one run file by name, several by count; change files by name after them.
    private static string AppendMessage(string[] added)
    {
        string[] runs = [.. added.Where(p => !p.StartsWith(HistoryPaths.Changes, StringComparison.Ordinal))];
        List<string> parts = [.. added.Where(p => p.StartsWith(HistoryPaths.Changes, StringComparison.Ordinal))];
        if (runs.Length == 1)
            parts.Insert(0, runs[0]);
        else if (runs.Length > 1)
            parts.Insert(0, string.Create(CultureInfo.InvariantCulture, $"{runs.Length} run files"));
        return $"xping record: {string.Join(", ", parts)} [skip ci]";
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">The store isn't writable.</exception>
    /// <exception cref="HistoryStoreException">The write failed (Spec 026 §6.4).</exception>
    public async Task<CompactResult> CommitCompactionAsync(
        IHistorySnapshot basedOn, IReadOnlyDictionary<string, ReadOnlyMemory<byte>?> changes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(basedOn);
        if (basedOn is not Snapshot snapshot || !ReferenceEquals(snapshot.Store, this))
            throw new ArgumentException("The snapshot was not opened from this store.", nameof(basedOn));

        KeyValuePair<string, ReadOnlyMemory<byte>?>[] requested = StorePaths.CheckCompaction(changes, nameof(changes));
        RequireWritable();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureRepo(cancellationToken);
            List<KeyValuePair<string, string?>> edits =
            [
                .. requested.Select(c => new KeyValuePair<string, string?>(c.Key, c.Value is { } content ? HashObject(content, cancellationToken) : null)),
            ];
            // Runs and change files: the stats tree alone can't show these deletes landed (§6.4).
            string[] deletedRuns = [.. requested.Where(c => c.Value is null && !c.Key.StartsWith(StatsFolder + "/", StringComparison.Ordinal)).Select(c => c.Key)];
            string? lastCommit = null;
            string? lastStats = null;

            return await WriteAsync(
                (tip, root, mayHaveLanded) =>
                {
                    // The ref can't be deleted on a protected branch; if it is gone, another
                    // writer changed everything since the snapshot.
                    if (tip is null || root is null)
                        return new WriteStep<CompactResult>(null, CompactResult.Conflict);

                    string? tipStats = Lookup(root, StatsFolder, cancellationToken) is { IsTree: true } stats ? stats.Id : null;
                    if (mayHaveLanded && lastCommit is not null
                        && (tip == lastCommit || (tipStats == lastStats && deletedRuns.All(p => Lookup(root, p, cancellationToken) is null))))
                    {
                        return new WriteStep<CompactResult>(null, CompactResult.Committed);
                    }

                    // Exact: a changed, added or deleted file under stats/ changes the tree ID (§6.5).
                    if (!string.Equals(tipStats, snapshot.StatsTree, StringComparison.Ordinal))
                        return new WriteStep<CompactResult>(null, CompactResult.Conflict);

                    string tree = BuildTree(root, edits, cancellationToken);
                    lastStats = Lookup(tree, StatsFolder, cancellationToken) is { IsTree: true } built ? built.Id : null;
                    lastCommit = Commit(_repo!, tip, tree, "xping compact [skip ci]", cancellationToken);
                    return new WriteStep<CompactResult>(lastCommit, CompactResult.Committed);
                },
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Pushes Spec 084's rollback commit from a clone: one fast-forward push from
    /// <see cref="GitHistoryClone.Tip"/>, no retry (Spec 084 §11).
    /// </summary>
    /// <param name="clone">A clone from <see cref="FetchFullAsync"/> or <see cref="RefreshFullAsync"/>.</param>
    /// <param name="commit">A commit in the clone that descends from the clone's tip.</param>
    /// <param name="cancellationToken">Cancels the push.</param>
    /// <returns>True when it landed; false when the ref moved meanwhile.</returns>
    /// <exception cref="InvalidOperationException">The store isn't writable.</exception>
    /// <exception cref="ArgumentException">The clone wasn't made here, or the commit doesn't descend from its tip.</exception>
    /// <exception cref="HistoryStoreException">The commit has no <c>meta.json</c>, or the push failed.</exception>
    public async Task<bool> PushFromCloneAsync(GitHistoryClone clone, string commit, CancellationToken cancellationToken)
    {
        RequireClone(clone);
        ArgumentException.ThrowIfNullOrEmpty(commit);
        RequireWritable();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!Run(clone.Path, ["merge-base", "--is-ancestor", clone.Tip, commit], LocalOptions(), cancellationToken).Succeeded)
                throw new ArgumentException($"{commit} does not descend from the clone's tip {clone.Tip}.", nameof(commit));

            // The pushed commit, not the tip: a rollback may restore a deleted meta.json (§6.6).
            if (!Run(clone.Path, ["cat-file", "-e", commit + ":" + HistoryPaths.Meta], LocalOptions(), cancellationToken).Succeeded)
                throw NotHistory();

            Pushed pushed = Push(clone.Path, commit, cancellationToken);
            return pushed.Status switch
            {
                PushStatus.Done => true,
                PushStatus.Race => false,
                _ => throw PushFailure(pushed),
            };
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Builds Spec 084's rollback commit in a clone (§6 step 6): the clone's tip with the plan's paths
    /// changed, through a temporary index, with the store's identity. Every blob is already in the
    /// clone. Nothing is pushed.
    /// </summary>
    /// <param name="clone">A clone from <see cref="FetchFullAsync"/> or <see cref="RefreshFullAsync"/>.</param>
    /// <param name="plan">The rollback, planned on the clone's tip.</param>
    /// <param name="cancellationToken">Cancels the git calls.</param>
    /// <returns>The new commit, whose parent is the clone's tip.</returns>
    /// <exception cref="ArgumentException">The clone wasn't made here.</exception>
    /// <exception cref="HistoryStoreException">git failed.</exception>
    public async Task<string> CommitRollbackAsync(GitHistoryClone clone, HistoryRollbackPlan plan, CancellationToken cancellationToken)
    {
        RequireRemote();
        RequireClone(clone);
        ArgumentNullException.ThrowIfNull(plan);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        string index = Path.Combine(_root!, "rollback-" + Guid.NewGuid().ToString("N")[..12] + ".index");
        try
        {
            GitRunOptions options = LocalOptions();
            options = options with
            {
                Environment = new Dictionary<string, string>(options.Environment, StringComparer.Ordinal) { ["GIT_INDEX_FILE"] = index },
            };
            RunChecked(clone.Path, ["read-tree", clone.Tip], options, cancellationToken);

            // Mode 0 removes a path; the ID is then ignored but must have the repository's length.
            string none = new('0', clone.Tip.Length);
            StringBuilder entries = new();
            foreach (KeyValuePair<string, string?> path in plan.Paths.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                entries.Append(path.Value is null ? "0 " + none : TreeEntry.FileMode + " " + path.Value)
                    .Append('\t').Append(path.Key).Append('\0');
            }

            RunChecked(clone.Path, ["update-index", "-z", "--index-info"], options with { Input = Encoding.UTF8.GetBytes(entries.ToString()) }, cancellationToken);
            string tree = RunChecked(clone.Path, ["write-tree"], options, cancellationToken).FirstLine;
            string message = $"xping history repair: roll back to {HistoryMismatch.ShortSha(plan.Target)} [skip ci]";
            return Commit(clone.Path, clone.Tip, tree, message, cancellationToken);
        }
        finally
        {
            File.Delete(index);
            _gate.Release();
        }
    }

    /// <summary>Waits before the next push after a lost race, with Spec 026 §6.4's capped, jittered back-off.</summary>
    /// <param name="attempt">The push about to be made: 2 for the first retry.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns>A task that completes after the delay.</returns>
    public Task BackOffAsync(int attempt, CancellationToken cancellationToken)
    {
        RequireRemote();
        return _options!.Delay(BackOff(Math.Max(attempt, 2)), cancellationToken);
    }

    private async Task<T> WriteAsync<T>(Func<string?, string?, bool, WriteStep<T>> build, CancellationToken cancellationToken)
    {
        HistoryStoreException? last = null;
        bool mayHaveLanded = false;
        for (int attempt = 1; attempt <= _limits.MaxTries; attempt++)
        {
            if (attempt > 1)
                await _options!.Delay(BackOff(attempt), cancellationToken).ConfigureAwait(false);

            Fetch fetch = FetchRef(_repo!, shallow: true, filter: true, _limits.FetchTimeout, cancellationToken);
            if (fetch.Failure is { } failure)
            {
                last = Fail(failure, $"Fetching {_historyRef} from {_url} failed", fetch.Error);
                if (failure == HistoryStoreFailure.AuthenticationFailed)
                    throw last;
                continue;
            }

            string? root = fetch.Tip is { } tip ? TreeOf(tip, cancellationToken) : null;
            if (root is not null && !ListFolder(root, cancellationToken).Any(e => e.Key == HistoryPaths.Meta && e.IsRegularFile))
                throw NotHistory();

            WriteStep<T> step = build(fetch.Tip, root, mayHaveLanded);
            if (step.Commit is null)
                return step.Result;

            Pushed pushed = Push(_repo!, step.Commit, cancellationToken);
            switch (pushed.Status)
            {
                case PushStatus.Done:
                    return step.Result;
                case PushStatus.Race:
                    mayHaveLanded = false;
                    last = Fail(
                        HistoryStoreFailure.PushRetriesExhausted,
                        string.Create(CultureInfo.InvariantCulture, $"Other writers moved refs/heads/{_historyRef} at {_url} during each of {_limits.MaxTries} tries"),
                        pushed.Detail);
                    continue;
                case PushStatus.Refused:
                case PushStatus.AuthenticationFailed:
                    throw PushFailure(pushed);
                default:
                    mayHaveLanded = true;
                    last = PushFailure(pushed);
                    continue;
            }
        }

        throw last!;
    }

    private TimeSpan BackOff(int attempt)
    {
        TimeSpan delay = BackOffStart * Math.Pow(2, attempt - 2);
        double jitter = Math.Clamp(_options!.Jitter(), 0.5, 1.0);
        return (delay < BackOffCap ? delay : BackOffCap) * jitter;
    }

    private Pushed Push(string repo, string commit, CancellationToken cancellationToken)
    {
        string refName = "refs/heads/" + _historyRef;
        // --no-thin: a thin pack deltas against the server's copy of a changed file, whose blob
        // this blobless repo doesn't have (and must not fetch); the push would die on it.
        List<string> arguments = ["push", "--porcelain", "--no-verify", "--no-thin"];
        foreach (string option in _options!.Remote.PushOptions)
            arguments.AddRange(["-o", option]);
        arguments.AddRange([RemoteName, $"{commit}:{refName}"]);

        (GitResult? pushed, bool timedOut, string error) = TryRun(repo, arguments, NetworkOptions(_limits.PushTimeout), cancellationToken);
        if (pushed is null)
            return new Pushed(PushStatus.Unknown, timedOut, error);

        PushStatus status = GitOutput.ReadPush(pushed.OutputText, refName, out string summary);
        if (status == PushStatus.Unknown && summary.Length == 0 && GitOutput.IsAuthFailure(pushed.Error))
            status = PushStatus.AuthenticationFailed;
        return new Pushed(status, false, summary.Length > 0 ? summary + "\n" + pushed.Error : pushed.Error);
    }

    private HistoryStoreException PushFailure(Pushed pushed) => pushed.Status switch
    {
        PushStatus.Refused => Fail(
            HistoryStoreFailure.RefProtected,
            $"The server refused the push to refs/heads/{_historyRef} at {_url}. Let the writer credential push to that branch (see the history setup steps of xping init)",
            pushed.Detail),
        PushStatus.AuthenticationFailed => Fail(
            HistoryStoreFailure.AuthenticationFailed, $"Pushing to {_url} was refused: the writer credential is wrong, expired or lacks rights", pushed.Detail),
        _ => Fail(
            pushed.TimedOut ? HistoryStoreFailure.Timeout : HistoryStoreFailure.Unreachable, $"Pushing to {_url} failed", pushed.Detail),
    };

    private HistoryStoreException NotHistory() => Fail(
        HistoryStoreFailure.NotHistory,
        $"refs/heads/{_historyRef} at {_url} has no meta.json: it isn't Xping history, and Xping never writes into it. Check history.ref");

    private void RequireWritable()
    {
        if (_options is not { Writable: true })
            throw new InvalidOperationException("This history store is read-only.");
    }

    private byte[] NewMeta() => HistoryJson.Write(new HistoryMeta { CreatedAt = _options!.Time.GetUtcNow(), Producer = _options.Producer });

    private string HashObject(ReadOnlyMemory<byte> content, CancellationToken cancellationToken) =>
        RunChecked(_repo!, ["hash-object", "-w", "--stdin"], LocalOptions() with { Input = content.ToArray() }, cancellationToken).FirstLine;

    private string TreeOf(string commit, CancellationToken cancellationToken) =>
        RunChecked(_repo!, ["rev-parse", "--verify", commit + "^{tree}"], LocalOptions(), cancellationToken).FirstLine;

    private IReadOnlyList<TreeEntry> ListFolder(string tree, CancellationToken cancellationToken)
    {
        if (_trees.TryGetValue(tree, out IReadOnlyList<TreeEntry>? cached))
            return cached;

        GitResult listed = RunChecked(_repo!, ["ls-tree", "-z", tree], LocalOptions(), cancellationToken);
        List<TreeEntry> entries = TreeEntry.Parse(listed.Output.Span);
        _trees[tree] = entries;
        return entries;
    }

    private TreeEntry? Lookup(string root, string path, CancellationToken cancellationToken)
    {
        string[] segments = path.Split('/');
        string tree = root;
        for (int i = 0; i < segments.Length; i++)
        {
            string key = TreeEntry.KeyOf(segments[i]);
            TreeEntry? entry = ListFolder(tree, cancellationToken).FirstOrDefault(e => e.Key == key);
            if (entry is null || i == segments.Length - 1)
                return entry;
            if (!entry.IsTree)
                return null;

            tree = entry.Id;
        }

        return null;
    }

    // Bottom-up: each changed folder is listed, changed and written with mktree --missing, since
    // the tip's blobs aren't local and git must not check (or fetch) them (§6.1).
    private string BuildTree(string? root, IReadOnlyList<KeyValuePair<string, string?>> edits, CancellationToken cancellationToken) =>
        BuildFolder(root, edits, cancellationToken) ?? MakeTree([], cancellationToken);

    private string? BuildFolder(string? tree, IReadOnlyList<KeyValuePair<string, string?>> edits, CancellationToken cancellationToken)
    {
        // Keyed by the raw name: every entry of a changed folder is written again, byte for byte (§6.6).
        Dictionary<string, TreeEntry> entries = tree is null
            ? new(StringComparer.Ordinal)
            : ListFolder(tree, cancellationToken).ToDictionary(e => e.Key, StringComparer.Ordinal);

        foreach (IGrouping<string, KeyValuePair<string, string?>> group in edits.GroupBy(e => e.Key.Split('/', 2)[0], StringComparer.Ordinal))
        {
            string name = group.Key;
            string key = TreeEntry.KeyOf(name);
            foreach (KeyValuePair<string, string?> leaf in group.Where(e => !e.Key.Contains('/', StringComparison.Ordinal)))
            {
                if (leaf.Value is { } blob)
                    entries[key] = TreeEntry.Named(TreeEntry.FileMode, "blob", blob, name);
                else if (entries.TryGetValue(key, out TreeEntry? existing) && !existing.IsTree)
                    entries.Remove(key);
            }

            List<KeyValuePair<string, string?>> nested = [.. group
                .Where(e => e.Key.Contains('/', StringComparison.Ordinal))
                .Select(e => new KeyValuePair<string, string?>(e.Key[(name.Length + 1)..], e.Value))];
            if (nested.Count == 0)
                continue;

            string? childBase = entries.TryGetValue(key, out TreeEntry? folder) && folder.IsTree ? folder.Id : null;
            if (BuildFolder(childBase, nested, cancellationToken) is { } child)
                entries[key] = TreeEntry.Named("040000", "tree", child, name);
            else if (childBase is not null)
                entries.Remove(key);
        }

        // Folders that become empty are dropped (§6.5).
        return entries.Count == 0 ? null : MakeTree([.. entries.Values], cancellationToken);
    }

    private string MakeTree(IReadOnlyList<TreeEntry> entries, CancellationToken cancellationToken)
    {
        string tree = RunChecked(
            _repo!, ["mktree", "-z", "--missing"], LocalOptions() with { Input = TreeEntry.Format(entries) }, cancellationToken).FirstLine;
        _trees.TryAdd(tree, entries);
        return tree;
    }

    private string Commit(string repo, string? parent, string tree, string message, CancellationToken cancellationToken)
    {
        string date = _options!.Time.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture) + " +0000";
        Dictionary<string, string> environment = new(LocalOptions().Environment, StringComparer.Ordinal)
        {
            ["GIT_AUTHOR_NAME"] = AuthorName,
            ["GIT_AUTHOR_EMAIL"] = AuthorEmail,
            ["GIT_AUTHOR_DATE"] = date,
            ["GIT_COMMITTER_NAME"] = AuthorName,
            ["GIT_COMMITTER_EMAIL"] = AuthorEmail,
            ["GIT_COMMITTER_DATE"] = date,
        };

        List<string> arguments = ["commit-tree", "--no-gpg-sign"];
        if (parent is not null)
            arguments.AddRange(["-p", parent]);
        arguments.AddRange(["-m", message, tree]);
        return RunChecked(repo, arguments, LocalOptions() with { Environment = environment }, cancellationToken).FirstLine;
    }

    private readonly record struct WriteStep<T>(string? Commit, T Result);

    private readonly record struct Pushed(PushStatus Status, bool TimedOut, string Detail);
}
