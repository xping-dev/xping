// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;

namespace Xping.History.Verification;

/// <summary>
/// A history ref's commits held in memory (Spec 084 §11), for tests. Commit IDs are derived from
/// the content, parents and order of commits, so building the same history twice gives the same IDs.
/// </summary>
public sealed class InMemoryHistoryLog : IHistoryLog
{
    private readonly Dictionary<string, Commit> _commits = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> _blobs = new(StringComparer.Ordinal);

    /// <summary>Creates an empty log.</summary>
    /// <param name="objectFormat"><see cref="HistoryBlobId.Sha1"/> or <see cref="HistoryBlobId.Sha256"/>.</param>
    public InMemoryHistoryLog(string objectFormat = HistoryBlobId.Sha1)
    {
        _ = HistoryBlobId.Compute([], objectFormat);
        ObjectFormat = objectFormat;
    }

    /// <inheritdoc/>
    public string ObjectFormat { get; }

    /// <summary>Adds a commit.</summary>
    /// <param name="files">Every file of the commit's tree, history paths or not.</param>
    /// <param name="parents">Its parents, first parent first; none for a root.</param>
    /// <returns>The commit's ID.</returns>
    /// <exception cref="ArgumentException">A parent isn't in the log.</exception>
    public string Add(IReadOnlyDictionary<string, byte[]> files, params string[] parents)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(parents);
        foreach (string parent in parents)
        {
            if (!_commits.ContainsKey(parent))
                throw new ArgumentException($"Parent {parent} is not in the log.", nameof(parents));
        }

        var tree = new SortedDictionary<string, string>(StringComparer.Ordinal);
        var text = new StringBuilder();
        foreach (KeyValuePair<string, byte[]> file in files.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            string blob = HistoryBlobId.Compute(file.Value, ObjectFormat);
            _blobs[blob] = file.Value.ToArray();
            tree[file.Key] = blob;
            text.Append(file.Key).Append(' ').Append(blob).Append('\n');
        }

        foreach (string parent in parents)
            text.Append("parent ").Append(parent).Append('\n');
        text.Append("order ").Append(_commits.Count.ToString(CultureInfo.InvariantCulture));

        string sha = HistoryBlobId.Compute(Encoding.UTF8.GetBytes(text.ToString()), ObjectFormat);
        _commits[sha] = new Commit(parents, tree);
        return sha;
    }

    /// <inheritdoc/>
    public Task<IReadOnlyList<HistoryCommit>> ChainAsync(string upTo, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(upTo);
        cancellationToken.ThrowIfCancellationRequested();

        var chain = new List<HistoryCommit>();
        for (string? sha = upTo; sha is not null;)
        {
            Commit commit = Get(sha);
            chain.Add(new HistoryCommit(sha, commit.Parents.Count));
            sha = commit.Parents.Count > 0 ? commit.Parents[0] : null;
        }

        chain.Reverse();
        return Task.FromResult<IReadOnlyList<HistoryCommit>>(chain);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyDictionary<string, string>> TreeAsync(string commit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commit);
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyDictionary<string, string> tree = Get(commit).Tree
            .Where(e => HistoryPaths.IsHistoryPath(e.Key))
            .ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal);
        return Task.FromResult(tree);
    }

    /// <inheritdoc/>
    public Task<IReadOnlyDictionary<string, ReadOnlyMemory<byte>>> ReadBlobsAsync(
        IReadOnlyList<string> blobIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(blobIds);
        cancellationToken.ThrowIfCancellationRequested();

        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> blobs = blobIds
            .Distinct(StringComparer.Ordinal)
            .Where(_blobs.ContainsKey)
            .ToDictionary(b => b, b => (ReadOnlyMemory<byte>)_blobs[b], StringComparer.Ordinal);
        return Task.FromResult(blobs);
    }

    private Commit Get(string sha) =>
        _commits.TryGetValue(sha, out Commit? commit)
            ? commit
            : throw new ArgumentException($"Commit {sha} is not in the log.", nameof(sha));

    private sealed record Commit(IReadOnlyList<string> Parents, IReadOnlyDictionary<string, string> Tree);
}
