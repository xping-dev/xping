// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Xping.Core.Diagnostics;
using Xping.History.Fold.Internals;
using Xping.History.Model;
using Xping.History.Serialization;

namespace Xping.History.Verification.Internals;

/// <summary>
/// Reads and parses blobs for the walk (Spec 084 §10): each blob is parsed at most once while it is
/// in the current tree, and a run file's validity is kept for good, so a folded run is never read
/// again. A file of a newer major stops the walk.
/// </summary>
internal sealed class ParsedBlobs(IHistoryLog log, CancellationToken cancellationToken)
{
    private readonly Dictionary<string, object> _parsed = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _runValid = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> _stateVersions = new(StringComparer.Ordinal);

    public async Task<HistoryRead<HistoryMeta>> MetaAsync(string blob) =>
        (await ReadAsync([(HistoryPaths.Meta, blob)], HistoryJson.ReadMeta).ConfigureAwait(false))[HistoryPaths.Meta];

    public async Task<HistoryRead<StatsState>> StateAsync(string blob) =>
        (await ReadAsync([(HistoryPaths.State, blob)], HistoryJson.ReadState).ConfigureAwait(false))[HistoryPaths.State];

    /// <summary>The <c>schemaVersion</c> of a valid <c>state.json</c>; this CLI's for one the walk wrote itself.</summary>
    public string? StateVersion(string blob) => _stateVersions.GetValueOrDefault(blob, HistoryJson.CurrentVersion);

    /// <summary>Shards read with any window, then checked against <paramref name="window"/>.</summary>
    public async Task<Dictionary<string, HistoryRead<StatsShard>>> ShardsAsync(
        IReadOnlyList<(string Path, string Blob)> files, int window)
    {
        Dictionary<string, HistoryRead<StatsShard>> reads =
            await ReadAsync(files, (content, path) => HistoryJson.ReadShard(content, path, int.MaxValue)).ConfigureAwait(false);
        foreach ((string path, _) in files)
            reads[path] = HistoryJson.WithWindow(reads[path], path, window);
        return reads;
    }

    public async Task<Dictionary<string, HistoryRead<RunFile>>> RunsAsync(IReadOnlyList<(string Path, string Blob)> files)
    {
        Dictionary<string, HistoryRead<RunFile>> reads = await ReadAsync(files, HistoryJson.ReadRun).ConfigureAwait(false);
        foreach ((string path, string blob) in files)
            _runValid[blob] = reads[path].IsValid;
        return reads;
    }

    /// <summary>Whether a file under <c>runs/</c> or <c>changes/</c> is valid; misnamed files are not.</summary>
    public async Task<IReadOnlySet<string>> ValidAsync(IReadOnlyList<(string Path, string Blob)> files)
    {
        var valid = new HashSet<string>(StringComparer.Ordinal);
        List<(string Path, string Blob)> unknown = [];
        foreach ((string path, string blob) in files)
        {
            // TODO(spec 083): read change files with Spec 083's reader; until it exists every one is valid.
            if (path.StartsWith(HistoryPaths.Changes, StringComparison.Ordinal))
                valid.Add(path);
            else if (!HistoryFiles.IsRun(path))
                continue;
            else if (_runValid.TryGetValue(blob, out bool known))
            {
                if (known)
                    valid.Add(path);
            }
            else
            {
                unknown.Add((path, blob));
            }
        }

        if (unknown.Count > 0)
        {
            Dictionary<string, HistoryRead<RunFile>> reads = await RunsAsync(unknown).ConfigureAwait(false);
            valid.UnionWith(reads.Where(r => r.Value.IsValid).Select(r => r.Key));
        }

        return valid;
    }

    /// <summary>Caches a file the walk wrote itself: a replay's output, equal to the stored file when they match.</summary>
    public void Seed<T>(string blob, HistoryRead<T> read)
        where T : class => _parsed[blob] = read;

    /// <summary>Drops every parsed file whose blob is not in <paramref name="keep"/>.</summary>
    public void Retain(IReadOnlySet<string> keep)
    {
        foreach (string blob in _parsed.Keys.Where(b => !keep.Contains(b)).ToList())
            _parsed.Remove(blob);
    }

    /// <summary>A parsed file, if it is cached.</summary>
    public HistoryRead<T>? Cached<T>(string blob)
        where T : class => _parsed.GetValueOrDefault(blob) as HistoryRead<T>;

    /// <summary>Raw bytes, not cached: only to describe a mismatch.</summary>
    public async Task<ReadOnlyMemory<byte>> RawAsync(string blob) => (await BlobsAsync([blob]).ConfigureAwait(false))[blob];

    private static string? SchemaVersion(ReadOnlyMemory<byte> content)
    {
        try
        {
            using var document = JsonDocument.Parse(content);
            return document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("schemaVersion", out JsonElement version)
                && version.ValueKind == JsonValueKind.String
                ? version.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private async Task<Dictionary<string, HistoryRead<T>>> ReadAsync<T>(
        IReadOnlyList<(string Path, string Blob)> files, Func<ReadOnlyMemory<byte>, string, HistoryRead<T>> parse)
        where T : class
    {
        var reads = new Dictionary<string, HistoryRead<T>>(StringComparer.Ordinal);
        List<string> missing = [.. files.Where(f => Cached<T>(f.Blob) is null).Select(f => f.Blob).Distinct(StringComparer.Ordinal)];
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> blobs = missing.Count > 0
            ? await BlobsAsync(missing).ConfigureAwait(false)
            : new Dictionary<string, ReadOnlyMemory<byte>>();

        foreach ((string path, string blob) in files)
        {
            HistoryRead<T>? read = Cached<T>(blob);
            if (read is null)
            {
                read = parse(blobs[blob], path);
                _parsed[blob] = read;

                // A state's version decides how its compaction's replay is compared (Spec 084 §4.3 step 4).
                if (read is HistoryRead<StatsState> { IsValid: true })
                    _stateVersions[blob] = SchemaVersion(blobs[blob]);
            }

            if (read.Status == HistoryReadStatus.NewerMajor)
                throw new NewerMajorException(read.Diagnostic!);
            reads[path] = read;
        }

        return reads;
    }

    private async Task<IReadOnlyDictionary<string, ReadOnlyMemory<byte>>> BlobsAsync(IReadOnlyList<string> blobIds)
    {
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> blobs = await log.ReadBlobsAsync(blobIds, cancellationToken).ConfigureAwait(false);
        string? lost = blobIds.FirstOrDefault(b => !blobs.ContainsKey(b));
        return lost is null ? blobs : throw new InvalidOperationException($"Blob {lost} is missing from the history log.");
    }
}

/// <summary>A file of a newer major: the walk stops (Spec 084 §4.6).</summary>
// Unwinds the walk from any depth and never leaves the verifier, so it needs neither the standard
// constructors (CA1032) nor to be public (CA1064).
#pragma warning disable CA1032, CA1064
internal sealed class NewerMajorException(Diagnostic diagnostic) : Exception(diagnostic.Message)
#pragma warning restore CA1032, CA1064
{
    public Diagnostic Diagnostic { get; } = diagnostic;
}
