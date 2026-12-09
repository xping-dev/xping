// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using Xping.Core.Git;
using Xping.History.Git.Internals;
using Xping.History.Verification;

namespace Xping.History.Git;

/// <summary>
/// The commits of a full clone of the history ref (Spec 026 §5.6), for the verifier (Spec 084 §11).
/// Reads only: the chain, one tree per commit, blobs in batches. Every call is local and never
/// fetches lazily: the clone holds every object.
/// </summary>
public sealed class GitHistoryLog : IHistoryLog
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    private readonly IGitProcess _git;
    private readonly string _repo;
    private readonly GitHistoryLimits _limits;
    private readonly Lazy<string> _objectFormat;

    /// <summary>A log over <paramref name="clone"/>.</summary>
    /// <param name="git">Runs every git call.</param>
    /// <param name="clone">A full clone from <see cref="GitHistoryStore.FetchFullAsync"/>.</param>
    public GitHistoryLog(GitRunner git, GitHistoryClone clone)
        : this(new GitRunnerProcess(git ?? throw new ArgumentNullException(nameof(git))), clone, GitHistoryLimits.Default)
    {
    }

    internal GitHistoryLog(IGitProcess git, GitHistoryClone clone, GitHistoryLimits limits)
    {
        ArgumentNullException.ThrowIfNull(clone);
        _git = git;
        _repo = clone.Path;
        _limits = limits;
        _objectFormat = new Lazy<string>(ReadObjectFormat);
    }

    /// <inheritdoc/>
    /// <exception cref="HistoryStoreException">git failed.</exception>
    public string ObjectFormat => _objectFormat.Value;

    /// <inheritdoc/>
    /// <exception cref="HistoryStoreException">git failed.</exception>
    public Task<IReadOnlyList<HistoryCommit>> ChainAsync(string upTo, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(upTo);
        string[] shas = Lines(RunChecked(["rev-list", "--first-parent", "--reverse", "--end-of-options", upTo], cancellationToken));

        // With --first-parent, --parents lists only the first parent, so a merge would read as linear:
        // the parents are counted from the commit objects themselves.
        Dictionary<string, int> parents = ParentCounts(shas, cancellationToken);
        IReadOnlyList<HistoryCommit> chain = [.. shas.Select(sha => new HistoryCommit(sha, parents[sha]))];
        return Task.FromResult(chain);
    }

    /// <inheritdoc/>
    /// <exception cref="HistoryStoreException">git failed, or the tree is over the store's limits.</exception>
    public Task<IReadOnlyDictionary<string, string>> TreeAsync(string commit, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(commit);
        GitResult listed = Run(
            ["ls-tree", "-r", "-z", "--full-tree", commit], Options() with { MaxOutputBytes = _limits.MaxTreeOutputBytes }, cancellationToken);
        if (listed.OutputLimitReached)
        {
            throw Fail(string.Create(
                CultureInfo.InvariantCulture,
                $"The history tree at {commit} lists more than {_limits.MaxTreeOutputBytes} bytes; history is untrusted and limited to {_limits.MaxTreeEntries} files"));
        }

        if (!listed.Succeeded)
            throw Fail($"Listing the history tree at {commit} failed: {listed.Error.Trim()}");

        Dictionary<string, string> tree = new(StringComparer.Ordinal);
        int entries = 0;
        foreach (TreeEntry entry in TreeEntry.Parse(listed.Output.Span))
        {
            if (++entries > _limits.MaxTreeEntries)
            {
                throw Fail(string.Create(
                    CultureInfo.InvariantCulture,
                    $"The history tree at {commit} has more than {_limits.MaxTreeEntries} entries; history is untrusted and limited to that"));
            }

            // As the store reads (Spec 026 §2): only regular files, and only history paths (Spec 084 §2).
            if (entry.IsRegularFile && HistoryPaths.IsHistoryPath(entry.Name))
                tree[entry.Name] = entry.Id;
        }

        return Task.FromResult<IReadOnlyDictionary<string, string>>(tree.ToImmutableDictionary(StringComparer.Ordinal));
    }

    /// <inheritdoc/>
    /// <remarks>A blob over the store's per-file limit is returned empty, never read, as the store does: the reader rejects it.</remarks>
    /// <exception cref="HistoryStoreException">git failed, a blob is missing from the clone, or the read is over the store's total limit.</exception>
    public Task<IReadOnlyDictionary<string, ReadOnlyMemory<byte>>> ReadBlobsAsync(
        IReadOnlyList<string> blobIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(blobIds);
        string[] ids = [.. blobIds.Distinct(StringComparer.Ordinal)];
        Dictionary<string, ReadOnlyMemory<byte>> contents = new(StringComparer.Ordinal);
        if (ids.Length == 0)
            return Task.FromResult<IReadOnlyDictionary<string, ReadOnlyMemory<byte>>>(contents);

        Dictionary<string, long> sizes = ObjectSizes(ids, "blob", cancellationToken);
        if (ids.FirstOrDefault(id => !sizes.ContainsKey(id)) is { } missing)
            throw Fail($"Blob {missing} is not in the history clone");

        // The store's per-read cap: every blob under the per-file limit is held in memory at once.
        long total = sizes.Values.Where(s => s <= _limits.MaxBlobBytes).Sum();
        if (total > _limits.MaxReadBytes)
        {
            throw Fail(string.Create(
                CultureInfo.InvariantCulture,
                $"One read of {ids.Length} history files is {total} bytes, over the {_limits.MaxReadBytes}-byte limit"));
        }

        List<string> chunk = [];
        long chunkBytes = 0;
        foreach (string id in ids)
        {
            long size = sizes[id];
            if (size > _limits.MaxBlobBytes)
            {
                contents[id] = ReadOnlyMemory<byte>.Empty;
                continue;
            }

            if (chunk.Count > 0 && chunkBytes + size > _limits.MaxBatchBytes)
            {
                CatFile(chunk, contents, cancellationToken);
                chunk.Clear();
                chunkBytes = 0;
            }

            chunk.Add(id);
            chunkBytes += size;
        }

        if (chunk.Count > 0)
            CatFile(chunk, contents, cancellationToken);
        return Task.FromResult<IReadOnlyDictionary<string, ReadOnlyMemory<byte>>>(contents);
    }

    private string ReadObjectFormat()
    {
        string format = RunChecked(["rev-parse", "--show-object-format"], CancellationToken.None).FirstLine;
        return format is HistoryBlobId.Sha1 or HistoryBlobId.Sha256 ? format : throw Fail($"Unknown object format '{format}'");
    }

    private Dictionary<string, int> ParentCounts(string[] shas, CancellationToken cancellationToken)
    {
        Dictionary<string, int> counts = new(StringComparer.Ordinal);
        if (shas.Length == 0)
            return counts;

        // History is untrusted: each commit's size is checked before it is read, and the reads are
        // batched, so a huge commit message can't fill memory.
        Dictionary<string, long> sizes = ObjectSizes(shas, "commit", cancellationToken);
        if (shas.FirstOrDefault(sha => !sizes.ContainsKey(sha)) is { } missing)
            throw Fail($"Commit {missing} is not in the history clone");
        if (shas.FirstOrDefault(sha => sizes[sha] > _limits.MaxCommitBytes) is { } huge)
        {
            throw Fail(string.Create(
                CultureInfo.InvariantCulture,
                $"Commit {huge} is {sizes[huge]} bytes; history is untrusted and a commit is limited to {_limits.MaxCommitBytes} bytes"));
        }

        List<string> chunk = [];
        long chunkBytes = 0;
        foreach (string sha in shas)
        {
            if (chunk.Count > 0 && chunkBytes + sizes[sha] > _limits.MaxBatchBytes)
            {
                CountParents(chunk, counts, cancellationToken);
                chunk.Clear();
                chunkBytes = 0;
            }

            chunk.Add(sha);
            chunkBytes += sizes[sha];
        }

        if (chunk.Count > 0)
            CountParents(chunk, counts, cancellationToken);

        if (shas.FirstOrDefault(sha => !counts.ContainsKey(sha)) is { } unread)
            throw Fail($"git cat-file did not return commit {unread}");
        return counts;
    }

    private void CountParents(List<string> shas, Dictionary<string, int> counts, CancellationToken cancellationToken)
    {
        ReadOnlyMemory<byte> output = RunChecked(["cat-file", "--batch"], cancellationToken, Input(shas)).Output;
        foreach ((string id, ReadOnlyMemory<byte> body) in Objects(output))
        {
            ReadOnlySpan<byte> rest = body.Span;
            int parents = 0;
            while (!rest.IsEmpty)
            {
                int end = rest.IndexOf((byte)'\n');
                ReadOnlySpan<byte> line = end < 0 ? rest : rest[..end];

                // The header ends at the first empty line; the message after it is free text.
                if (line.IsEmpty)
                    break;
                if (line.StartsWith("parent "u8))
                    parents++;
                rest = end < 0 ? [] : rest[(end + 1)..];
            }

            counts[id] = parents;
        }
    }

    private Dictionary<string, long> ObjectSizes(string[] ids, string type, CancellationToken cancellationToken)
    {
        GitResult checkedIds = RunChecked(["cat-file", "--batch-check"], cancellationToken, Input(ids));
        Dictionary<string, long> sizes = new(StringComparer.Ordinal);
        foreach (string line in Lines(checkedIds))
        {
            string[] parts = line.Split(' ');
            if (parts.Length == 3 && parts[1] == type && long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out long size))
                sizes[parts[0]] = size;
        }

        return sizes;
    }

    private void CatFile(List<string> ids, Dictionary<string, ReadOnlyMemory<byte>> contents, CancellationToken cancellationToken)
    {
        ReadOnlyMemory<byte> output = RunChecked(["cat-file", "--batch"], cancellationToken, Input(ids)).Output;
        foreach ((string id, ReadOnlyMemory<byte> body) in Objects(output))
            contents[id] = body.ToArray();

        if (ids.FirstOrDefault(id => !contents.ContainsKey(id)) is { } missing)
            throw Fail($"git cat-file did not return blob {missing}");
    }

    // `cat-file --batch` output: "<id> <type> <size>\n<bytes>\n" per object; "<id> missing" is skipped.
    private static IEnumerable<(string Id, ReadOnlyMemory<byte> Body)> Objects(ReadOnlyMemory<byte> output)
    {
        int position = 0;
        while (position < output.Length)
        {
            int end = output.Span[position..].IndexOf((byte)'\n');
            if (end < 0)
                yield break;

            string[] header = Utf8.GetString(output.Span.Slice(position, end)).Split(' ');
            position += end + 1;
            if (header.Length != 3 || !int.TryParse(header[2], NumberStyles.None, CultureInfo.InvariantCulture, out int size))
                continue;

            yield return (header[0], output.Slice(position, size));
            position += size + 1;
        }
    }

    // The clone is the store's own: no inherited config, no prompt, never a lazy fetch (Spec 026 §4.3).
    private static GitRunOptions Options() => new()
    {
        NoLazyFetch = true,
        DropInheritedConfigEnvironment = true,
        Environment = new Dictionary<string, string>(StringComparer.Ordinal) { ["GIT_ASKPASS"] = string.Empty },
    };

    private GitResult RunChecked(List<string> arguments, CancellationToken cancellationToken, byte[]? input = null)
    {
        GitResult result = Run(arguments, Options() with { Input = input }, cancellationToken);
        return result.Succeeded ? result : throw Fail($"git {arguments[0]} failed ({result.ExitCode.ToString(CultureInfo.InvariantCulture)}): {result.Error.Trim()}");
    }

    private GitResult Run(List<string> arguments, GitRunOptions options, CancellationToken cancellationToken)
    {
        try
        {
            return _git.Run(_repo, arguments, options, cancellationToken);
        }
        catch (GitException ex)
        {
            throw new HistoryStoreException(
                ex.TimedOut ? HistoryStoreFailure.Timeout : HistoryStoreFailure.Unreadable, $"git {arguments[0]} failed: {ex.Message}");
        }
    }

    private static HistoryStoreException Fail(string message) =>
        new(HistoryStoreFailure.Unreadable, message.EndsWith('.') ? message : message + ".");

    private static string[] Lines(GitResult result) =>
        result.OutputText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static byte[] Input(IEnumerable<string> lines)
    {
        StringBuilder text = new();
        foreach (string line in lines)
            text.Append(line).Append('\n');
        return Encoding.UTF8.GetBytes(text.ToString());
    }
}
