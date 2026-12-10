// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Xping.Session.Models;
using Xping.Session.Serialization;

namespace Xping.Session.Store.Internals;

/// <summary>
/// Stores each session as its own gzipped JSON document holding one whole <see cref="TestSession"/>.
/// </summary>
/// <remarks>
/// <para>
/// One file per session is what makes the design cheap: concurrent test assemblies write disjoint
/// files so there is no locking anywhere, retention is file deletion, and the filename carries the
/// sort key so no shared index is needed.
/// </para>
/// <para>
/// A session is a single JSON document rather than JSON Lines, which is what makes a truncated file
/// <i>detectable</i>: a partial document fails to parse and is reported as unreadable, where a
/// partial JSON Lines file parses cleanly and silently under-reports its executions. A reader that
/// counts executions cannot tolerate the second failure mode.
/// </para>
/// <para>
/// <see cref="LocalSessionStore"/> wraps it with the default options; tests that set retention
/// options construct it directly.
/// </para>
/// </remarks>
internal sealed partial class JsonSessionStore
{
    private readonly LocalStoreOptions _options;
    private readonly ILogger _logger;
    private readonly Lazy<string?> _storePath;

    /// <param name="options">Retention limits for the store.</param>
    /// <param name="logger">Receives the store's diagnostics.</param>
    /// <param name="startDirectory">
    /// Where the repository walk starts. Defaults to the folder of the SDK assembly.
    /// </param>
    /// <param name="storePath">
    /// The store root, when configured explicitly. An absolute path is used as it is; a relative
    /// one is read from the repository root or project folder found from
    /// <paramref name="startDirectory"/>. Trimmed; blank is none. The directory is created on first
    /// write like any resolved root.
    /// </param>
    public JsonSessionStore(
        LocalStoreOptions options, ILogger logger, string? startDirectory = null, string? storePath = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        string? explicitPath = string.IsNullOrWhiteSpace(storePath) ? null : storePath!.Trim();
        _storePath = new Lazy<string?>(() => ResolveStorePath(startDirectory, explicitPath));
    }

    // A path that can't be resolved (invalid characters, too long, access denied) is no store, never
    // an exception: Lazy would cache one and rethrow it from every member (Spec 061 §3). A named
    // store that can't be written is no store either; it is never replaced by another location.
    private string? ResolveStorePath(string? startDirectory, string? explicitPath)
    {
        try
        {
            if (explicitPath is null)
                return LocalStorePathResolver.Resolve(startDirectory);

            string path = LocalStorePathResolver.ResolveExplicit(explicitPath, startDirectory);
            if (LocalStorePathResolver.IsWritable(path))
                return path;

            LogNotWritable(_logger, path);
            return null;
        }
        catch (Exception ex) when (StoreRetention.IsStorageFailure(ex))
        {
            LogUnavailable(_logger, ex.Message);
            return null;
        }
    }

    public bool IsAvailable => _storePath.Value != null;

    public string? StorePath => _storePath.Value;

    public string? SessionsPath =>
        _storePath.Value is { } root ? LocalStorePathResolver.GetSessionsDirectory(root) : null;

    public bool Write(TestSession session)
    {
        if (session == null)
            throw new ArgumentNullException(nameof(session));

        string? root = _storePath.Value;
        if (root == null)
            return false;

        try
        {
            LocalStorePathResolver.EnsureCreated(root);

            string directory = LocalStorePathResolver.GetSessionsDirectory(root);

            string path = Path.Combine(directory, SessionFileName.For(session, DateTime.UtcNow));

            WriteFile(path, session);
            StoreRetention.Apply(directory, _options, TagsOf, _logger);

            return true;
        }
        catch (Exception ex) when (StoreRetention.IsStorageFailure(ex))
        {
            // Never surface storage problems to the test run.
            LogWriteSkipped(_logger, ex.Message);
            return false;
        }
    }

    private static void WriteFile(string path, TestSession session)
    {
        JsonSerializerOptions options = XpingSerializerOptions.FileOptions;

        // Write to a temporary file and move into place, so a crash mid-write cannot leave a
        // half-written file under a name the reader will trust.
        string tempPath = path + SessionFileName.TempSuffix;

        try
        {
            WriteThenMove(tempPath, path, session, options);
        }
        catch (Exception ex) when (StoreRetention.IsStorageFailure(ex))
        {
            // A caught failure (a full disk, a locked destination) must not leave its temp file behind.
            // Retention only runs after a write succeeds, so on a full disk nothing else would ever
            // remove it, and every failed run would add another.
            TryDeleteTemp(tempPath);
            throw;
        }
    }

    private static void WriteThenMove(string tempPath, string path, TestSession session, JsonSerializerOptions options)
    {
        using (var file = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var gzip = new GZipStream(file, CompressionLevel.Optimal))
        using (var writer = new StreamWriter(gzip, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)))
        {
            writer.Write(JsonSerializer.Serialize(session, options));
        }

        // The filename carries fresh ticks and a fresh id, so the destination almost never exists.
        // When it does (the same session written twice within one tick), put the file in place in
        // one step rather than deleting the destination and moving after: the two-step form leaves a
        // window in which the old file is already gone and its replacement is not yet in place, and a
        // process killed inside that window loses the run outright.
        //
        // Two calls rather than File.Move's overwrite overload, which netstandard2.0 does not have:
        // Replace needs the destination to exist and Move needs it not to. Both are atomic, and the
        // race between the check and the call throws IOException, which the caller already treats as
        // "the write did not happen".
        if (File.Exists(path))
            File.Replace(tempPath, path, destinationBackupFileName: null);
        else
            File.Move(tempPath, path);
    }

    private static void TryDeleteTemp(string tempPath)
    {
        try
        {
            File.Delete(tempPath);
        }
        catch (Exception ex) when (StoreRetention.IsStorageFailure(ex))
        {
            // Left for the retention sweep, which removes orphaned temp files once they are old.
        }
    }

    /// <summary>
    /// Returns the keys retention counts a session file under: its name's tags, or, for an untagged
    /// name, the tags of the assemblies its executions name.
    /// </summary>
    /// <remarks>
    /// An unreadable file covers none, and is counted with the other runs that name no assembly.
    /// </remarks>
    private IReadOnlyList<string> TagsOf(FileInfo file) =>
        SessionFileName.ParseTags(file.Name)
        ?? (ReadAssemblies(file.FullName) ?? []).Select(SessionFileName.Tag).ToList();

    /// <summary>
    /// Returns the assemblies a session file's executions name, or <see langword="null"/> when the
    /// file can't be read.
    /// </summary>
    private IReadOnlyList<string>? ReadAssemblies(string path) =>
        TryReadFile(path) is { } session ? SessionAssemblies.Of(session) : null;

    private TestSession? TryReadFile(string path) => TryReadDocument(path)?.Session;

    private SessionReadResult? TryReadDocument(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var gzip = new GZipStream(file, CompressionMode.Decompress);
            using var reader = new StreamReader(gzip, Encoding.UTF8);

            string content = reader.ReadToEnd();
            if (content.Length == 0)
                return null;

            // Through SessionDocument, so the version is checked and unknown values handled.
            SessionReadResult read = SessionDocument.Read(content);
            if (read.Skipped.Count > 0)
                LogSkippedExecutions(_logger, read.Skipped.Count, path);

            return read;
        }
        // JsonException covers a truncated or malformed document, InvalidDataException a corrupt
        // gzip container. Without these a single damaged file would abort retention instead of
        // costing one file's attribution.
        catch (Exception ex) when (
            StoreRetention.IsStorageFailure(ex) || ex is InvalidDataException or JsonException or UnsupportedSchemaVersionException)
        {
            LogUnreadableFile(_logger, path, ex.Message);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Local session store '{Path}' is not writable.")]
    private static partial void LogNotWritable(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Local session store unavailable: {Message}")]
    private static partial void LogUnavailable(ILogger logger, string message);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Local session store write skipped: {Message}")]
    private static partial void LogWriteSkipped(ILogger logger, string message);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped {Count} unreadable executions in session file '{Path}'.")]
    private static partial void LogSkippedExecutions(ILogger logger, int count, string path);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipping unreadable session file '{Path}': {Message}")]
    private static partial void LogUnreadableFile(ILogger logger, string path, string message);
}
