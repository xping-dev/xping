// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Xping.Core.Diagnostics;
using Xping.History.Model;
using Xping.History.Serialization.Internals;

namespace Xping.History.Serialization;

/// <summary>
/// Reads and writes history files (Spec 006 §2–§6, §9.3). Writers emit the canonical form: the same
/// model gives the same bytes. Readers treat every file as untrusted: over the size limit, not JSON,
/// against the schema or breaking an invariant, it is invalid (<c>XPD013</c>); of a newer major, it
/// makes the history unavailable (<c>XPD014</c>). Reading never throws for bad content.
/// </summary>
public static partial class HistoryJson
{
    /// <summary>The <c>schemaVersion</c> writers emit.</summary>
    public const string CurrentVersion = "1.0";

    /// <summary>The only major this build reads.</summary>
    public const int CurrentMajor = 1;

    /// <summary>The largest file readers accept and writers write: 64 MiB.</summary>
    public const int MaxFileBytes = 64 * 1024 * 1024;

    private static readonly JsonNodeOptions NodeOptions = new() { PropertyNameCaseInsensitive = false };

    // A repeated property is refused, not silently resolved: a forged file could otherwise show the
    // schema one value and the model another.
    private static readonly JsonDocumentOptions DocumentOptions = new() { AllowDuplicateProperties = false };

    /// <summary>Writes <c>meta.json</c>.</summary>
    /// <param name="meta">The file.</param>
    /// <returns>UTF-8 without BOM, ending with a newline.</returns>
    /// <exception cref="HistoryWriteException">Readers would reject the file.</exception>
    public static byte[] Write(HistoryMeta meta) => Write(meta, MaxFileBytes);

    /// <summary>Writes a run file.</summary>
    /// <param name="run">The file.</param>
    /// <returns>UTF-8 without BOM, ending with a newline.</returns>
    /// <exception cref="HistoryWriteException">Readers would reject the file: over the size limit or invalid.</exception>
    public static byte[] Write(RunFile run) => Write(run, MaxFileBytes);

    /// <summary>Writes <c>stats/state.json</c>.</summary>
    /// <param name="state">The file.</param>
    /// <returns>UTF-8 without BOM, ending with a newline.</returns>
    /// <exception cref="HistoryWriteException">Readers would reject the file.</exception>
    public static byte[] Write(StatsState state) => Write(state, MaxFileBytes);

    /// <summary>Writes a stats shard.</summary>
    /// <param name="shard">The file.</param>
    /// <param name="window">The <c>window</c> of the <c>state.json</c> written with it.</param>
    /// <returns>UTF-8 without BOM, ending with a newline.</returns>
    /// <exception cref="HistoryWriteException">Readers would reject the file.</exception>
    public static byte[] Write(StatsShard shard, int window) => Write(shard, window, MaxFileBytes);

    /// <summary>Writes a change file (Spec 083 §5.3), to be stored at <see cref="HistoryPaths.Change"/>.</summary>
    /// <param name="change">The file.</param>
    /// <returns>UTF-8 without BOM, ending with a newline.</returns>
    /// <exception cref="HistoryWriteException">Readers would reject the file.</exception>
    public static byte[] Write(ChangeFile change) => Write(change, MaxFileBytes);

    /// <summary>Reads <c>meta.json</c>.</summary>
    /// <param name="content">The file's bytes.</param>
    /// <param name="path">Its path, for the diagnostic.</param>
    /// <returns>The file, or why it can't be used.</returns>
    public static HistoryRead<HistoryMeta> ReadMeta(ReadOnlyMemory<byte> content, string path) =>
        ReadMeta(content, path, MaxFileBytes);

    /// <summary>Reads a run file.</summary>
    /// <param name="content">The file's bytes.</param>
    /// <param name="path">Its path, for the diagnostic.</param>
    /// <returns>The file, or why it can't be used.</returns>
    public static HistoryRead<RunFile> ReadRun(ReadOnlyMemory<byte> content, string path) =>
        ReadRun(content, path, MaxFileBytes);

    /// <summary>Reads <c>stats/state.json</c>.</summary>
    /// <param name="content">The file's bytes.</param>
    /// <param name="path">Its path, for the diagnostic.</param>
    /// <returns>The file, or why it can't be used.</returns>
    public static HistoryRead<StatsState> ReadState(ReadOnlyMemory<byte> content, string path) =>
        ReadState(content, path, MaxFileBytes);

    /// <summary>Reads a stats shard.</summary>
    /// <param name="content">The file's bytes.</param>
    /// <param name="path">Its path, for the diagnostic.</param>
    /// <param name="window">
    /// The stored <c>state.window</c>, never the configured one: no entry's window may be longer.
    /// </param>
    /// <returns>The file, or why it can't be used.</returns>
    public static HistoryRead<StatsShard> ReadShard(ReadOnlyMemory<byte> content, string path, int window) =>
        ReadShard(content, path, window, MaxFileBytes);

    /// <summary>
    /// Reads a change file (Spec 083 §5.3). Beyond the schema, its path must be
    /// <c>changes/&lt;xx&gt;/&lt;commitSha&gt;.json</c> for its own <c>commitSha</c>.
    /// </summary>
    /// <param name="content">The file's bytes.</param>
    /// <param name="path">Its path on the branch: checked, and named in the diagnostic.</param>
    /// <returns>The file, or why it can't be used.</returns>
    public static HistoryRead<ChangeFile> ReadChange(ReadOnlyMemory<byte> content, string path) =>
        ReadChange(content, path, MaxFileBytes);

    internal static byte[] Write(ChangeFile change, int maxBytes)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(change.CommitSha);

        // The path the file will have, so the reader's path check passes for a valid SHA and fails
        // for any other.
        string path = change.CommitSha.Length >= 2 ? HistoryPaths.Change(change.CommitSha) : HistoryPaths.Changes;
        return Checked(() => HistoryWriter.Change(change), maxBytes, (bytes, limit) => ReadChange(bytes, path, limit));
    }

    internal static HistoryRead<ChangeFile> ReadChange(ReadOnlyMemory<byte> content, string path, int maxBytes) =>
        Read(content, path, maxBytes, HistoryKinds.Change, HistoryBinder.Change, change => HistoryInvariants.Of(change, path));

    internal static byte[] Write(HistoryMeta meta, int maxBytes)
    {
        ArgumentNullException.ThrowIfNull(meta);
        return Checked(() => HistoryWriter.Meta(meta), maxBytes, (bytes, limit) => ReadMeta(bytes, HistoryPaths.Meta, limit));
    }

    internal static byte[] Write(RunFile run, int maxBytes)
    {
        ArgumentNullException.ThrowIfNull(run);
        return Checked(() => HistoryWriter.Run(run), maxBytes, (bytes, limit) => ReadRun(bytes, HistoryPaths.Runs, limit));
    }

    internal static byte[] Write(StatsState state, int maxBytes)
    {
        ArgumentNullException.ThrowIfNull(state);
        return Checked(() => HistoryWriter.State(state), maxBytes, (bytes, limit) => ReadState(bytes, HistoryPaths.State, limit));
    }

    internal static byte[] Write(StatsShard shard, int window, int maxBytes)
    {
        ArgumentNullException.ThrowIfNull(shard);
        return Checked(() => HistoryWriter.Shard(shard), maxBytes, (bytes, limit) => ReadShard(bytes, HistoryPaths.Shards, window, limit));
    }

    internal static HistoryRead<HistoryMeta> ReadMeta(ReadOnlyMemory<byte> content, string path, int maxBytes) =>
        Read(content, path, maxBytes, HistoryKinds.Meta, HistoryBinder.Meta, _ => null);

    internal static HistoryRead<RunFile> ReadRun(ReadOnlyMemory<byte> content, string path, int maxBytes) =>
        Read(content, path, maxBytes, HistoryKinds.Run, HistoryBinder.Run, HistoryInvariants.Of);

    internal static HistoryRead<StatsState> ReadState(ReadOnlyMemory<byte> content, string path, int maxBytes) =>
        Read(content, path, maxBytes, HistoryKinds.State, HistoryBinder.State, HistoryInvariants.Of);

    internal static HistoryRead<StatsShard> ReadShard(ReadOnlyMemory<byte> content, string path, int window, int maxBytes) =>
        Read(content, path, maxBytes, HistoryKinds.Shard, HistoryBinder.Shard, shard => HistoryInvariants.Of(shard, window));

    /// <summary>
    /// Checks a shard read with any window (<see cref="int.MaxValue"/>) against a stored window, so
    /// one parse serves every window (Spec 084 §10).
    /// </summary>
    internal static HistoryRead<StatsShard> WithWindow(HistoryRead<StatsShard> read, string path, int window) =>
        read.IsValid && HistoryInvariants.Of(read.Value, window) is { } broken ? Invalid<StatsShard>(path, broken) : read;

    private static byte[] Checked<T>(Func<string> write, int maxBytes, Func<byte[], int, HistoryRead<T>> read)
        where T : class
    {
        string text;
        try
        {
            text = write();
        }
        catch (OverflowException ex)
        {
            throw new HistoryWriteException("A duration is not a finite number of milliseconds a history file can hold.", ex);
        }

        byte[] bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length > maxBytes)
            throw new HistoryWriteException($"Readers would reject the file: {TooLarge(bytes.Length, maxBytes)}.");

        // The writer runs the reader's own checks, so nothing is written that readers would skip.
        HistoryRead<T> check = read(bytes, maxBytes);
        return check.IsValid
            ? bytes
            : throw new HistoryWriteException($"Readers would reject the file: {check.Reason}.");
    }

    private static HistoryRead<T> Read<T>(
        ReadOnlyMemory<byte> content, string path, int maxBytes, string kind, Func<JsonObject, T> bind, Func<T, string?> invariants)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(path);

        if (content.Length > maxBytes)
            return Invalid<T>(path, TooLarge(content.Length, maxBytes));

        JsonObject root;
        try
        {
            if (JsonNode.Parse(content.Span, NodeOptions, DocumentOptions) is not JsonObject parsed)
                return Invalid<T>(path, "it is not a JSON object");
            root = parsed;
        }
        catch (JsonException ex)
        {
            return Invalid<T>(path, "it is not valid JSON: " + ex.Message);
        }

        string? version = root["schemaVersion"] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;
        Match match = version is null ? Match.Empty : VersionPattern().Match(version);
        if (!match.Success)
            return Invalid<T>(path, $"its schemaVersion is {(version is null ? "missing or not a string" : $"'{version}'")}, not \"major.minor\"");

        // Digits only, so a major too long for int is a newer one.
        bool newer = !int.TryParse(match.Groups["major"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int major) || major > CurrentMajor;
        if (newer)
        {
            return new HistoryRead<T>(
                HistoryReadStatus.NewerMajor,
                null,
                DiagnosticCodes.Create(
                    DiagnosticCodes.HistoryVersionUnsupported,
                    $"History file {path} has schemaVersion {version}; this Xping reads history {CurrentMajor}.x only, so it reads no history. Upgrade Xping.",
                    path));
        }

        if (major < CurrentMajor)
            return Invalid<T>(path, $"its schemaVersion {version} is older than {CurrentMajor}.x");

        if (root["kind"] is not JsonValue kindValue || kindValue.GetValueKind() != JsonValueKind.String
            || !string.Equals(kindValue.GetValue<string>(), kind, StringComparison.Ordinal))
        {
            return Invalid<T>(path, $"its kind is {root["kind"]?.ToJsonString() ?? "missing"}, expected \"{kind}\"");
        }

        HistoryUnknownValues.Apply(root, kind);

        string? schemaError = HistorySchema.Check(JsonSerializer.SerializeToElement(root));
        if (schemaError is not null)
            return Invalid<T>(path, schemaError);

        T value;
        try
        {
            value = bind(root);
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException or OverflowException or ArgumentException)
        {
            return Invalid<T>(path, ex.Message);
        }

        string? broken = invariants(value);
        return broken is null
            ? new HistoryRead<T>(HistoryReadStatus.Valid, value, null)
            : Invalid<T>(path, broken);
    }

    private static HistoryRead<T> Invalid<T>(string path, string reason)
        where T : class =>
        new(
            HistoryReadStatus.Invalid,
            null,
            DiagnosticCodes.Create(DiagnosticCodes.HistoryFileInvalid, $"History file {path} is invalid and is not used: {reason}.", path))
        {
            Reason = reason,
        };

    private static string TooLarge(long length, int limit) =>
        $"it is {length} bytes, over the limit of {limit} bytes";

    [GeneratedRegex(@"^(?<major>0|[1-9][0-9]*)\.(?<minor>0|[1-9][0-9]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();
}
