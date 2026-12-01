// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections.Immutable;
using System.Globalization;
using Xping.History.Model;
using Xping.History.Serialization;

namespace Xping.History.Stores;

/// <summary>
/// A history held in memory (Spec 006 §11), for tests. Each snapshot holds an immutable tree, so a
/// change never reaches a snapshot opened before it.
/// </summary>
public sealed class InMemoryHistoryStore : IHistoryStore
{
    private const string Stats = "stats/";

    private readonly HistoryProducer _producer;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private Tree _tree = new(0, ImmutableSortedDictionary.Create<string, byte[]>(StringComparer.Ordinal));

    /// <summary>Creates an empty store: no history until the first append.</summary>
    /// <param name="producer">The Xping CLI written into <c>meta.json</c> by the first append.</param>
    /// <param name="timeProvider">The clock for <c>meta.json</c>'s <c>createdAt</c>; the system clock when null.</param>
    public InMemoryHistoryStore(HistoryProducer producer, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(producer);
        _producer = producer;
        _time = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public Task<IHistorySnapshot?> OpenAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Tree tree = Volatile.Read(ref _tree);
        return Task.FromResult<IHistorySnapshot?>(tree.Files.IsEmpty ? null : new Snapshot(this, tree));
    }

    /// <inheritdoc/>
    public Task<AppendResult> AppendRunAsync(string path, ReadOnlyMemory<byte> content, CancellationToken cancellationToken)
    {
        RequireUnder(path, HistoryPaths.Runs, nameof(path));
        cancellationToken.ThrowIfCancellationRequested();

        byte[] bytes = content.ToArray();
        lock (_gate)
        {
            if (_tree.Files.ContainsKey(path))
                return Task.FromResult(AppendResult.AlreadyExists);

            ImmutableSortedDictionary<string, byte[]> files = _tree.Files.Add(path, bytes);
            if (!files.ContainsKey(HistoryPaths.Meta))
                files = files.Add(HistoryPaths.Meta, HistoryJson.Write(new HistoryMeta { CreatedAt = _time.GetUtcNow(), Producer = _producer }));

            Volatile.Write(ref _tree, new Tree(_tree.Version + 1, files));
            return Task.FromResult(AppendResult.Added);
        }
    }

    /// <inheritdoc/>
    public Task<CompactResult> CommitCompactionAsync(
        IHistorySnapshot basedOn,
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>?> changes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(basedOn);
        ArgumentNullException.ThrowIfNull(changes);
        if (basedOn is not Snapshot snapshot || !ReferenceEquals(snapshot.Store, this))
            throw new ArgumentException("The snapshot was not opened from this store.", nameof(basedOn));

        // Copied before validating, so a caller changing its dictionary can't slip a path past the check.
        KeyValuePair<string, ReadOnlyMemory<byte>?>[] requested = [.. changes];
        foreach (KeyValuePair<string, ReadOnlyMemory<byte>?> change in requested)
        {
            if (change.Value is null && IsUnder(change.Key, HistoryPaths.Runs))
                continue;

            RequireUnder(change.Key, Stats, nameof(changes));
        }

        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!SameStats(snapshot.Tree.Files, _tree.Files))
                return Task.FromResult(CompactResult.Conflict);

            ImmutableSortedDictionary<string, byte[]>.Builder files = _tree.Files.ToBuilder();
            foreach (KeyValuePair<string, ReadOnlyMemory<byte>?> change in requested)
            {
                if (change.Value is { } content)
                    files[change.Key] = content.ToArray();
                else
                    files.Remove(change.Key);
            }

            Volatile.Write(ref _tree, new Tree(_tree.Version + 1, files.ToImmutable()));
            return Task.FromResult(CompactResult.Committed);
        }
    }

    private static bool SameStats(ImmutableSortedDictionary<string, byte[]> before, ImmutableSortedDictionary<string, byte[]> now)
    {
        KeyValuePair<string, byte[]>[] a = [.. before.Where(f => f.Key.StartsWith(Stats, StringComparison.Ordinal))];
        KeyValuePair<string, byte[]>[] b = [.. now.Where(f => f.Key.StartsWith(Stats, StringComparison.Ordinal))];
        if (a.Length != b.Length)
            return false;

        for (int i = 0; i < a.Length; i++)
        {
            if (!string.Equals(a[i].Key, b[i].Key, StringComparison.Ordinal) || !a[i].Value.AsSpan().SequenceEqual(b[i].Value))
                return false;
        }

        return true;
    }

    private static void RequireUnder(string path, string folder, string parameter)
    {
        ArgumentNullException.ThrowIfNull(path, parameter);
        if (!IsUnder(path, folder))
            throw new ArgumentException($"'{path}' is not a file under {folder}.", parameter);
    }

    // A normalized relative path: no empty, '.' or '..' segment, no backslash, so a change can't
    // escape its folder.
    private static bool IsUnder(string path, string folder) =>
        path.StartsWith(folder, StringComparison.Ordinal)
        && path.Length > folder.Length
        && !path.Contains('\\', StringComparison.Ordinal)
        && path.Split('/').All(segment => segment.Length > 0 && segment is not "." and not "..");

    private sealed record Tree(long Version, ImmutableSortedDictionary<string, byte[]> Files);

    private sealed class Snapshot(InMemoryHistoryStore store, Tree tree) : IHistorySnapshot
    {
        public InMemoryHistoryStore Store { get; } = store;

        public Tree Tree { get; } = tree;

        public string Version { get; } = tree.Version.ToString(CultureInfo.InvariantCulture);

        public IReadOnlyList<string> List(string prefix)
        {
            ArgumentNullException.ThrowIfNull(prefix);
            return [.. Tree.Files.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal))];
        }

        public Task<ReadOnlyMemory<byte>?> ReadAsync(string path, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(path);
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Tree.Files.TryGetValue(path, out byte[]? content) ? (ReadOnlyMemory<byte>?)content : null);
        }

        public Task<IReadOnlyDictionary<string, ReadOnlyMemory<byte>>> ReadManyAsync(
            IReadOnlyList<string> paths, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(paths);
            cancellationToken.ThrowIfCancellationRequested();

            var result = new Dictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal);
            foreach (string path in paths)
            {
                if (Tree.Files.TryGetValue(path, out byte[]? content))
                    result[path] = content;
            }

            return Task.FromResult<IReadOnlyDictionary<string, ReadOnlyMemory<byte>>>(result);
        }
    }
}
