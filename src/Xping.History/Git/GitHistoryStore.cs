// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.History.Git.Internals;
using Xping.History.Stores;

namespace Xping.History.Git;

/// <summary>
/// History on a branch of the customer's own repository (Spec 026). Reads fetch the tip at depth 1
/// without blobs into a temp repo, then fetch the blobs a read needs in one request; writes build
/// commits with plumbing on the fetched tip and push them without force, rebuilding on a race. The
/// checkout is never touched. One git operation at a time per instance.
/// </summary>
public sealed partial class GitHistoryStore : IHistoryStore, IAsyncDisposable
{
    private const string RemoteName = "history";
    private const string TipRef = "refs/xping/tip";
    private const int MaxMessageLength = 2000;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    private readonly IGitProcess _git;
    private readonly GitHistoryStoreOptions? _options;
    private readonly string? _localRoot;
    private readonly string _historyRef;
    private readonly string _url;
    private readonly GitHistoryLimits _limits;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<Diagnostic> _diagnostics = [];
    private readonly string[] _secrets;
    private readonly HashSet<string> _clones = new(StringComparer.Ordinal);
    private string? _root;
    private string? _repo;
    private string? _wholeTipRepo;
    private bool _filterIgnored;
    private int _cloneCount;
    private bool _disposed;

    private GitHistoryStore(IGitProcess git, GitHistoryStoreOptions? options, string? localRoot, string historyRef, GitHistoryLimits limits)
    {
        _git = git;
        _options = options;
        _localRoot = localRoot;
        _historyRef = historyRef;
        _limits = limits;
        _url = options?.Remote.Url.AbsoluteUri ?? string.Empty;
        _secrets =
        [
            .. new[] { options?.Remote.Read, options?.Remote.Write }
                .SelectMany(c => c?.SecretForms ?? [])
                .Where(s => s.Length > 0)
                .Distinct(StringComparer.Ordinal)
                .OrderByDescending(s => s.Length),
        ];
    }

    /// <summary>XPD044 when the server can't serve a partial clone; at most once per store.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics
    {
        get
        {
            lock (_diagnostics)
                return [.. _diagnostics];
        }
    }

    /// <summary>The temp partial repo, once created; for tests.</summary>
    internal string? RepositoryPath => _repo;

    private GitCredential? Credential => _options is { Writable: true } ? _options.Remote.Write : _options?.Remote.Read;

    private string HooksFolder => Path.Combine(_root!, "hooks");

    /// <summary>A store that reads and, when <see cref="GitHistoryStoreOptions.Writable"/>, writes the remote's history ref.</summary>
    /// <param name="git">Runs every git call.</param>
    /// <param name="options">The remote, the ref and the write settings.</param>
    /// <returns>The store; nothing is fetched until the first call.</returns>
    public static GitHistoryStore Remote(GitRunner git, GitHistoryStoreOptions options)
    {
        ArgumentNullException.ThrowIfNull(git);
        return Remote(new GitRunnerProcess(git), options, GitHistoryLimits.Default);
    }

    /// <summary>
    /// A read-only store over <c>refs/remotes/origin/&lt;ref&gt;</c> in the developer's own clone
    /// (Spec 026 §5.5). Never fetches; writes throw <see cref="InvalidOperationException"/>.
    /// </summary>
    /// <param name="git">Runs every git call.</param>
    /// <param name="repoRoot">The repository's folder.</param>
    /// <param name="historyRef">The branch name, without <c>refs/heads/</c>.</param>
    /// <returns>The store.</returns>
    public static GitHistoryStore LocalRef(GitRunner git, string repoRoot, string historyRef)
    {
        ArgumentNullException.ThrowIfNull(git);
        return LocalRef(new GitRunnerProcess(git), repoRoot, historyRef, GitHistoryLimits.Default);
    }

    internal static GitHistoryStore Remote(IGitProcess git, GitHistoryStoreOptions options, GitHistoryLimits limits)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrEmpty(options.HistoryRef);
        ArgumentNullException.ThrowIfNull(options.Remote);
        if (!options.Remote.Url.IsAbsoluteUri || !string.IsNullOrEmpty(options.Remote.Url.UserInfo))
            throw new ArgumentException("The history URL must be absolute and hold no user name or token.", nameof(options));

        return new GitHistoryStore(git, options, null, options.HistoryRef, limits);
    }

    internal static GitHistoryStore LocalRef(IGitProcess git, string repoRoot, string historyRef, GitHistoryLimits limits)
    {
        ArgumentException.ThrowIfNullOrEmpty(repoRoot);
        ArgumentException.ThrowIfNullOrEmpty(historyRef);
        return new GitHistoryStore(git, null, repoRoot, historyRef, limits);
    }

    /// <inheritdoc/>
    public async Task<IHistorySnapshot?> OpenAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _localRoot is null ? OpenRemote(cancellationToken) : OpenLocal(_localRoot, cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Fetches the whole ref, every commit and blob, into a fresh bare repo that is neither shallow
    /// nor partial (Spec 026 §5.6).
    /// </summary>
    /// <param name="cancellationToken">Cancels the fetch.</param>
    /// <returns>The clone; null when the ref doesn't exist.</returns>
    /// <exception cref="InvalidOperationException">A <see cref="LocalRef(GitRunner, string, string)"/> store: no remote.</exception>
    /// <exception cref="HistoryStoreException">The fetch failed.</exception>
    public async Task<GitHistoryClone?> FetchFullAsync(CancellationToken cancellationToken)
    {
        RequireRemote();
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureRepo(cancellationToken);
            _cloneCount++;
            string path = CreateBareRepo(string.Create(CultureInfo.InvariantCulture, $"full-{_cloneCount}.git"), partial: false, cancellationToken);
            _clones.Add(path);
            string? tip = FetchFullInto(path, cancellationToken);
            return tip is null ? null : new GitHistoryClone(path, tip);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Fetches new commits of the ref into a clone from <see cref="FetchFullAsync"/> (Spec 084 §11).</summary>
    /// <param name="clone">A clone this store made.</param>
    /// <param name="cancellationToken">Cancels the fetch.</param>
    /// <returns>The clone at the new tip; null when the ref is gone.</returns>
    /// <exception cref="ArgumentException"><paramref name="clone"/> wasn't made by this store.</exception>
    /// <exception cref="HistoryStoreException">The fetch failed.</exception>
    public async Task<GitHistoryClone?> RefreshFullAsync(GitHistoryClone clone, CancellationToken cancellationToken)
    {
        RequireRemote();
        RequireClone(clone);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            string? tip = FetchFullInto(clone.Path, cancellationToken);
            return tip is null ? null : clone with { Tip = tip };
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Deletes the temp repos. A failed delete is ignored.</summary>
    /// <returns>A completed task.</returns>
    public ValueTask DisposeAsync()
    {
        if (_disposed)
            return ValueTask.CompletedTask;

        _disposed = true;
        if (_root is not null)
            DeleteFolder(_root);
        _gate.Dispose();
        return ValueTask.CompletedTask;
    }

    private static void DeleteFolder(string folder)
    {
        try
        {
            // git writes its objects read-only, which Windows refuses to delete.
            foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // A temp folder left behind is harmless.
        }
        catch (UnauthorizedAccessException)
        {
            // A temp folder left behind is harmless.
        }
    }

    private static ImmutableSortedDictionary<string, string> ParseFiles(ReadOnlySpan<byte> output, int maxEntries, out int entries)
    {
        ImmutableSortedDictionary<string, string>.Builder files = ImmutableSortedDictionary.CreateBuilder<string, string>(StringComparer.Ordinal);
        entries = 0;
        foreach (TreeEntry entry in TreeEntry.Parse(output))
        {
            if (++entries > maxEntries)
                return files.ToImmutable();

            // Only regular files: symlinks, submodules and other entries in a forged tree are ignored (§2).
            if (entry.IsRegularFile)
                files[entry.Name] = entry.Id;
        }

        return files.ToImmutable();
    }

    private Snapshot? OpenRemote(CancellationToken cancellationToken)
    {
        string repo = EnsureRepo(cancellationToken);
        string readFrom = _wholeTipRepo ?? repo;
        Fetch fetch = FetchRef(readFrom, shallow: true, filter: _wholeTipRepo is null, _limits.FetchTimeout, cancellationToken);
        if (fetch.Failure is { } failure)
            throw Fail(failure, $"Fetching {_historyRef} from {_url} failed", fetch.Error);
        if (fetch.Tip is not { } tip)
            return null;

        return new Snapshot(this, tip, ListFiles(readFrom, tip, cancellationToken), StatsTree(readFrom, tip, cancellationToken), local: false);
    }

    private Snapshot? OpenLocal(string repoRoot, CancellationToken cancellationToken)
    {
        GitResult resolved = Run(
            repoRoot, ["rev-parse", "--verify", "--quiet", $"refs/remotes/origin/{_historyRef}^{{commit}}"], LocalOptions(), cancellationToken);
        if (!resolved.Succeeded)
            return null;

        string tip = resolved.FirstLine;
        return new Snapshot(this, tip, ListFiles(repoRoot, tip, cancellationToken), statsTree: null, local: true);
    }

    private ImmutableSortedDictionary<string, string> ListFiles(string repo, string tip, CancellationToken cancellationToken)
    {
        GitResult listed = Run(
            repo, ["ls-tree", "-r", "-z", "--full-tree", tip], LocalOptions() with { MaxOutputBytes = _limits.MaxTreeOutputBytes }, cancellationToken);
        if (listed.OutputLimitReached)
        {
            throw Fail(HistoryStoreFailure.Unreadable, string.Create(
                CultureInfo.InvariantCulture,
                $"The history tree at {tip} lists more than {_limits.MaxTreeOutputBytes} bytes; history is untrusted and limited to {_limits.MaxTreeEntries} files"));
        }

        if (!listed.Succeeded)
            throw Fail(HistoryStoreFailure.Unreadable, $"Listing the history tree at {tip} failed", listed.Error);

        ImmutableSortedDictionary<string, string> files = ParseFiles(listed.Output.Span, _limits.MaxTreeEntries, out int entries);
        if (entries > _limits.MaxTreeEntries)
        {
            throw Fail(HistoryStoreFailure.Unreadable, string.Create(
                CultureInfo.InvariantCulture,
                $"The history tree at {tip} has more than {_limits.MaxTreeEntries} entries; history is untrusted and limited to that"));
        }

        return files;
    }

    private string? StatsTree(string repo, string commit, CancellationToken cancellationToken)
    {
        GitResult stats = Run(repo, ["rev-parse", "--verify", "--quiet", commit + ":stats"], LocalOptions(), cancellationToken);
        return stats.Succeeded ? stats.FirstLine : null;
    }

    private async Task<IReadOnlyDictionary<string, ReadOnlyMemory<byte>>> ReadManyAsync(
        Snapshot snapshot, IReadOnlyList<string> paths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        Dictionary<string, string> idsByPath = new(StringComparer.Ordinal);
        foreach (string path in paths)
        {
            ArgumentNullException.ThrowIfNull(path, nameof(paths));
            if (snapshot.Files.TryGetValue(path, out string? id))
                idsByPath[path] = id;
        }

        if (idsByPath.Count == 0)
            return new Dictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Dictionary<string, ReadOnlyMemory<byte>> contents = ReadBlobs(snapshot, [.. idsByPath.Values.Distinct(StringComparer.Ordinal)], cancellationToken);
            return idsByPath.ToDictionary(p => p.Key, p => contents[p.Value], StringComparer.Ordinal);
        }
        finally
        {
            _gate.Release();
        }
    }

    private Dictionary<string, ReadOnlyMemory<byte>> ReadBlobs(Snapshot snapshot, string[] ids, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        string repo = snapshot.Local ? _localRoot! : _wholeTipRepo ?? _repo!;
        // The whole-tip repo may have been filled after this snapshot was opened, at a later tip:
        // MissingObjects' rev-list dies on a commit the repo lacks (git 2.43), so bring it first.
        if (repo == _wholeTipRepo)
            EnsureCommit(repo, snapshot.Version, cancellationToken);
        Dictionary<string, long> sizes = BlobSizes(repo, snapshot.Version, ids, cancellationToken);
        if (sizes.Count < ids.Length)
        {
            if (snapshot.Local)
            {
                throw Fail(HistoryStoreFailure.Unreadable, string.Create(
                    CultureInfo.InvariantCulture,
                    $"This clone lacks {ids.Length - sizes.Count} file(s) of refs/remotes/origin/{_historyRef} (a blobless clone). Run `git fetch --refetch --no-filter origin {_historyRef}` (git 2.36 or later; on older git, make a fresh full clone)"));
            }

            repo = FetchBlobs(repo, [.. ids.Where(id => !sizes.ContainsKey(id))], cancellationToken);
            if (repo == _wholeTipRepo)
                EnsureCommit(repo, snapshot.Version, cancellationToken);
            sizes = BlobSizes(repo, snapshot.Version, ids, cancellationToken);
            if (sizes.Count < ids.Length)
            {
                throw Fail(HistoryStoreFailure.Unreadable, string.Create(
                    CultureInfo.InvariantCulture,
                    $"{ids.Length - sizes.Count} file(s) of {snapshot.Version} could not be fetched from {_url}"));
            }
        }

        long total = sizes.Values.Where(s => s <= _limits.MaxBlobBytes).Sum();
        if (total > _limits.MaxReadBytes)
        {
            throw Fail(HistoryStoreFailure.Unreadable, string.Create(
                CultureInfo.InvariantCulture,
                $"One read of {ids.Length} history files is {total} bytes, over the {_limits.MaxReadBytes}-byte limit"));
        }

        Dictionary<string, ReadOnlyMemory<byte>> contents = new(StringComparer.Ordinal);
        List<string> chunk = [];
        long chunkBytes = 0;
        foreach (string id in ids)
        {
            long size = sizes[id];

            // Never read: empty content, which HistoryJson rejects as invalid (Spec 006 §9.3).
            if (size > _limits.MaxBlobBytes)
            {
                contents[id] = ReadOnlyMemory<byte>.Empty;
                continue;
            }

            if (chunk.Count > 0 && chunkBytes + size > _limits.MaxBatchBytes)
            {
                CatFile(repo, chunk, contents, cancellationToken);
                chunk.Clear();
                chunkBytes = 0;
            }

            chunk.Add(id);
            chunkBytes += size;
        }

        if (chunk.Count > 0)
            CatFile(repo, chunk, contents, cancellationToken);
        return contents;
    }

    // The sizes of the blobs this repo holds; a blob it lacks has none. cat-file only gets the blobs
    // that are here: with lazy fetching off, git before 2.4x (Ubuntu's 2.43.0 in the .NET SDK image)
    // dies on a promised blob instead of answering "missing" (Spec 026 §5.3).
    private Dictionary<string, long> BlobSizes(string repo, string commit, string[] ids, CancellationToken cancellationToken)
    {
        HashSet<string> absent = MissingObjects(repo, commit, cancellationToken);
        string[] present = [.. ids.Where(id => !absent.Contains(id))];
        Dictionary<string, long> sizes = new(StringComparer.Ordinal);
        if (present.Length == 0)
            return sizes;

        GitResult checkedIds = RunChecked(repo, ["cat-file", "--batch-check"], LocalOptions() with { Input = Lines(present) }, cancellationToken);
        foreach (string line in checkedIds.OutputText.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = line.Split(' ');
            if (parts.Length == 3 && parts[1] == "blob" && long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out long size))
                sizes[parts[0]] = size;
        }

        return sizes;
    }

    // `rev-list --missing=print` marks each object of the commit's tree that isn't here with "?" and
    // never fetches it, on every git the store supports. A blob ID given to rev-list directly would
    // die as cat-file does, so the walk starts at the commit, whose trees a blobless fetch brings.
    // No object names: a path holding a line break can't forge a line.
    private HashSet<string> MissingObjects(string repo, string commit, CancellationToken cancellationToken)
    {
        GitResult listed = Run(
            repo,
            ["rev-list", "--objects", "--no-object-names", "--no-walk", "--missing=print", commit],
            LocalOptions() with { MaxOutputBytes = _limits.MaxTreeOutputBytes },
            cancellationToken);
        if (listed.OutputLimitReached)
        {
            throw Fail(HistoryStoreFailure.Unreadable, string.Create(
                CultureInfo.InvariantCulture,
                $"The history tree at {commit} lists more than {_limits.MaxTreeOutputBytes} bytes; history is untrusted and limited to {_limits.MaxTreeEntries} files"));
        }

        if (!listed.Succeeded)
            throw Fail(HistoryStoreFailure.Unreadable, $"Listing the objects of the history tree at {commit} failed", listed.Error);

        HashSet<string> missing = new(StringComparer.Ordinal);
        foreach (string line in listed.OutputText.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line[0] == '?')
                missing.Add(line[1..]);
        }

        return missing;
    }

    private void CatFile(string repo, List<string> ids, Dictionary<string, ReadOnlyMemory<byte>> contents, CancellationToken cancellationToken)
    {
        GitResult read = RunChecked(repo, ["cat-file", "--batch"], LocalOptions() with { Input = Lines(ids) }, cancellationToken);
        ReadOnlyMemory<byte> output = read.Output;
        int position = 0;
        while (position < output.Length)
        {
            int end = output.Span[position..].IndexOf((byte)'\n');
            if (end < 0)
                break;

            string[] header = Utf8.GetString(output.Span.Slice(position, end)).Split(' ');
            position += end + 1;
            if (header.Length != 3 || !int.TryParse(header[2], NumberStyles.None, CultureInfo.InvariantCulture, out int size))
                continue;

            contents[header[0]] = output.Slice(position, size).ToArray();
            position += size + 1;
        }

        foreach (string id in ids.Where(id => !contents.ContainsKey(id)))
            throw Fail(HistoryStoreFailure.Unreadable, $"git cat-file did not return blob {id}");
    }

    // One request for every missing blob, as git fills a partial clone itself (§5.3). Returns the
    // repo to read from: another one when the server refuses blobs by ID.
    private string FetchBlobs(string repo, string[] missing, CancellationToken cancellationToken)
    {
        if (_filterIgnored || _wholeTipRepo is not null)
            return repo;

        GitRunOptions options = NetworkOptions(_limits.FetchTimeout) with
        {
            Input = Lines(missing),
            Config = [new("fetch.negotiationAlgorithm", "noop")],
        };
        (GitResult? fetched, bool timedOut, string error) = TryRun(
            repo, ["fetch", "--no-tags", "--no-write-fetch-head", "--recurse-submodules=no", "--filter=blob:none", "--stdin", RemoteName], options, cancellationToken);
        string what = string.Create(CultureInfo.InvariantCulture, $"Fetching {missing.Length} history file(s) from {_url} failed");
        if (fetched is null)
            throw Fail(timedOut ? HistoryStoreFailure.Timeout : HistoryStoreFailure.Unreachable, what, error);
        if (fetched.Succeeded)
            return repo;
        if (!GitOutput.IsRefusedById(fetched.Error))
            throw Fail(GitOutput.IsAuthFailure(fetched.Error) ? HistoryStoreFailure.AuthenticationFailed : HistoryStoreFailure.Unreachable, what, fetched.Error);

        // In the partial repo the configured filter would apply again and, with the tip already
        // local, nothing would arrive: a fresh repo that isn't a partial clone takes the whole tip.
        string whole = CreateBareRepo("whole-tip.git", partial: false, cancellationToken);
        Fetch tip = FetchRef(whole, shallow: true, filter: false, _limits.FetchTimeout, cancellationToken);
        if (tip.Failure is { } failure)
            throw Fail(failure, $"Fetching {_historyRef} from {_url} failed", tip.Error);

        _wholeTipRepo = whole;
        Note("refused to send history files by ID");
        return whole;
    }

    // The whole-tip repo holds the tip as it was when it was filled. A snapshot opened before the
    // ref moved is pinned to its own commit (§5.4): history only fast-forwards, so that commit is
    // an ancestor of the new tip, and deepening the repo brings it with its blobs.
    private void EnsureCommit(string repo, string commit, CancellationToken cancellationToken)
    {
        if (HasCommit(repo, commit, cancellationToken))
            return;

        bool shallow = RunChecked(repo, ["rev-parse", "--is-shallow-repository"], LocalOptions(), cancellationToken).FirstLine == "true";
        Fetch fetch = FetchRef(repo, shallow: false, filter: false, _limits.FullFetchTimeout, cancellationToken, unshallow: shallow);
        if (fetch.Failure is { } failure)
            throw Fail(failure, $"Fetching all of {_historyRef} from {_url} failed", fetch.Error);
        if (!HasCommit(repo, commit, cancellationToken))
        {
            throw Fail(
                HistoryStoreFailure.Unreadable,
                $"refs/heads/{_historyRef} at {_url} moved to {fetch.Tip ?? "nothing"} and no longer holds {commit}, and the server refuses to send history files by ID");
        }
    }

    private bool HasCommit(string repo, string commit, CancellationToken cancellationToken) =>
        Run(repo, ["cat-file", "-e", commit + "^{commit}"], LocalOptions(), cancellationToken).Succeeded;

    private Fetch FetchRef(string repo, bool shallow, bool filter, TimeSpan timeout, CancellationToken cancellationToken, bool unshallow = false)
    {
        List<string> arguments = ["fetch", "--no-tags", "--no-write-fetch-head", "--recurse-submodules=no"];
        if (shallow)
            arguments.Add("--depth=1");
        if (unshallow)
            arguments.Add("--unshallow");
        if (filter)
            arguments.Add("--filter=blob:none");
        arguments.AddRange([RemoteName, $"+refs/heads/{_historyRef}:{TipRef}"]);

        (GitResult? fetched, bool timedOut, string error) = TryRun(repo, arguments, NetworkOptions(timeout), cancellationToken);
        if (fetched is null)
            return new Fetch(null, timedOut ? HistoryStoreFailure.Timeout : HistoryStoreFailure.Unreachable, error);
        if (!fetched.Succeeded)
        {
            if (GitOutput.IsMissingRef(fetched.Error))
                return new Fetch(null, null, fetched.Error);

            HistoryStoreFailure failure = GitOutput.IsAuthFailure(fetched.Error) ? HistoryStoreFailure.AuthenticationFailed : HistoryStoreFailure.Unreachable;
            return new Fetch(null, failure, fetched.Error);
        }

        if (filter && GitOutput.IsFilterIgnored(fetched.Error))
        {
            _filterIgnored = true;
            Note("ignored the blob filter");
        }

        string tip = RunChecked(repo, ["rev-parse", "--verify", TipRef + "^{commit}"], LocalOptions(), cancellationToken).FirstLine;
        return new Fetch(tip, null, string.Empty);
    }

    private string? FetchFullInto(string path, CancellationToken cancellationToken)
    {
        Fetch fetch = FetchRef(path, shallow: false, filter: false, _limits.FullFetchTimeout, cancellationToken);
        return fetch.Failure is { } failure ? throw Fail(failure, $"Fetching all of {_historyRef} from {_url} failed", fetch.Error) : fetch.Tip;
    }

    private void Note(string reason)
    {
        lock (_diagnostics)
        {
            if (_diagnostics.Any(d => d.Code == DiagnosticCodes.HistoryPartialCloneUnsupported))
                return;

            _diagnostics.Add(DiagnosticCodes.Create(
                DiagnosticCodes.HistoryPartialCloneUnsupported,
                $"The history server {_url} {reason}, so reads download the whole history tip. A shorter history.retainDays keeps it small (7 to 10 days stays under about 20 MB)."));
        }
    }

    private string EnsureRepo(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_repo is not null)
            return _repo;

        if (_root is null)
        {
            string root = Path.Combine(Path.GetTempPath(), "xping-history-" + Guid.NewGuid().ToString("N")[..12]);
            Directory.CreateDirectory(Path.Combine(root, "hooks"));
            _root = root;
        }

        _repo = CreateBareRepo("tip.git", partial: true, cancellationToken);
        return _repo;
    }

    private string CreateBareRepo(string name, bool partial, CancellationToken cancellationToken)
    {
        string path = Path.Combine(_root!, name);
        // init itself updates HEAD, which would run a reference-transaction hook from global config.
        RunChecked(_root!, ["init", "--bare", "-q", path], LocalOptions() with { Config = [new("core.hooksPath", HooksFolder)] }, cancellationToken);

        List<KeyValuePair<string, string>> config = partial
            ?
            [
                new("core.repositoryformatversion", "1"),
                new("remote.history.url", _url),
                new("remote.history.promisor", "true"),
                new("remote.history.partialclonefilter", "blob:none"),
                new("extensions.partialClone", RemoteName),
            ]
            : [new("remote.history.url", _url)];

        // No hook from global config runs, and no background gc starts (§5.1).
        config.Add(new("core.hooksPath", HooksFolder));
        config.Add(new("gc.auto", "0"));
        config.Add(new("maintenance.auto", "false"));
        foreach ((string key, string value) in config)
            RunChecked(path, ["config", key, value], LocalOptions(), cancellationToken);

        // url.<base>.insteadOf and pushInsteadOf in system or global config could send the
        // traffic, and the header, elsewhere (§4.3).
        string fetchUrl = RunChecked(path, ["ls-remote", "--get-url", RemoteName], LocalOptions(), cancellationToken).FirstLine;
        string pushUrl = RunChecked(path, ["remote", "get-url", "--push", RemoteName], LocalOptions(), cancellationToken).FirstLine;
        foreach (string rewritten in new[] { fetchUrl, pushUrl }.Where(u => !string.Equals(u, _url, StringComparison.Ordinal)))
        {
            throw Fail(
                HistoryStoreFailure.Unreachable,
                $"git config rewrites the history URL {_url} to {rewritten} (url.<base>.insteadOf or pushInsteadOf); history is only read from and written to the URL itself");
        }

        return path;
    }

    private void RequireRemote()
    {
        if (_options is null)
            throw new InvalidOperationException("A local history ref has no remote to fetch from.");
    }

    private void RequireClone(GitHistoryClone clone)
    {
        ArgumentNullException.ThrowIfNull(clone);
        if (!_clones.Contains(clone.Path))
            throw new ArgumentException("The clone was not made by this store.", nameof(clone));
    }

    // Every call in the store's own repos drops inherited environment config (§4.3), never asks
    // for a password and never fetches lazily. The developer's repo keeps its environment config
    // (a container's safe.directory), as Spec 011 §9 does.
    private GitRunOptions LocalOptions() => new()
    {
        NoLazyFetch = true,
        DropInheritedConfigEnvironment = _localRoot is null,
        Environment = new Dictionary<string, string>(StringComparer.Ordinal) { ["GIT_ASKPASS"] = string.Empty },
    };

    // The header goes in through the environment, scoped to the exact URL: first an empty value,
    // which clears every header collected so far, then ours. credential.helper empty comes last,
    // so no helper from any config file is asked (§4.3).
    private GitRunOptions NetworkOptions(TimeSpan timeout)
    {
        string key = "http." + _url + ".extraHeader";
        List<KeyValuePair<string, string>> config = [new(key, string.Empty)];
        if (Credential is { } credential)
            config.Add(new(key, credential.Header));
        config.Add(new("credential.helper", string.Empty));
        return LocalOptions() with { ConfigEnvironment = config, Timeout = timeout };
    }

    private GitResult Run(string directory, List<string> arguments, GitRunOptions options, CancellationToken cancellationToken)
    {
        (GitResult? result, bool timedOut, string error) = TryRun(directory, arguments, options, cancellationToken);
        return result ?? throw Fail(timedOut ? HistoryStoreFailure.Timeout : HistoryStoreFailure.Unreadable, $"git {arguments[0]} failed", error);
    }

    private GitResult RunChecked(string directory, List<string> arguments, GitRunOptions options, CancellationToken cancellationToken)
    {
        GitResult result = Run(directory, arguments, options, cancellationToken);
        return result.Succeeded ? result : throw Fail(HistoryStoreFailure.Unreadable, $"git {arguments[0]} failed ({result.ExitCode})", result.Error);
    }

    private (GitResult? Result, bool TimedOut, string Error) TryRun(
        string directory, List<string> arguments, GitRunOptions options, CancellationToken cancellationToken)
    {
        try
        {
            return (_git.Run(directory, arguments, options, cancellationToken), false, string.Empty);
        }
        catch (GitException ex)
        {
            return (null, ex.TimedOut, ex.Message);
        }
    }

    private HistoryStoreException Fail(HistoryStoreFailure failure, string message, string? error = null)
    {
        string text = string.IsNullOrWhiteSpace(error) ? message + "." : message + ": " + Scrub(error.Trim());
        return new HistoryStoreException(failure, text.Length <= MaxMessageLength ? text : text[..MaxMessageLength]);
    }

    private string Scrub(string text)
    {
        foreach (string secret in _secrets)
            text = text.Replace(secret, "***", StringComparison.Ordinal);
        return text;
    }

    private static byte[] Lines(IEnumerable<string> lines)
    {
        StringBuilder text = new();
        foreach (string line in lines)
            text.Append(line).Append('\n');
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private readonly record struct Fetch(string? Tip, HistoryStoreFailure? Failure, string Error);

    private sealed class Snapshot(GitHistoryStore store, string version, ImmutableSortedDictionary<string, string> files, string? statsTree, bool local)
        : IHistorySnapshot
    {
        public GitHistoryStore Store { get; } = store;

        public string Version { get; } = version;

        public ImmutableSortedDictionary<string, string> Files { get; } = files;

        public string? StatsTree { get; } = statsTree;

        public bool Local { get; } = local;

        public IReadOnlyList<string> List(string prefix)
        {
            ArgumentNullException.ThrowIfNull(prefix);
            return [.. Files.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal))];
        }

        public async Task<ReadOnlyMemory<byte>?> ReadAsync(string path, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(path);
            IReadOnlyDictionary<string, ReadOnlyMemory<byte>> read = await ReadManyAsync([path], cancellationToken).ConfigureAwait(false);
            // The cast matters: null would otherwise convert to an empty ReadOnlyMemory through byte[].
            return read.TryGetValue(path, out ReadOnlyMemory<byte> content) ? (ReadOnlyMemory<byte>?)content : null;
        }

        public Task<IReadOnlyDictionary<string, ReadOnlyMemory<byte>>> ReadManyAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken) =>
            Store.ReadManyAsync(this, paths, cancellationToken);
    }
}
