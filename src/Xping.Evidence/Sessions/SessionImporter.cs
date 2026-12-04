// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Xping.Core.Diagnostics;
using Xping.Session.Models;
using Xping.Session.Serialization;

namespace Xping.Evidence.Sessions;

/// <summary>
/// Reads one Xping session file, plain or gzip-compressed JSON, into one session (Spec 022 §4, §5).
/// </summary>
/// <remarks>
/// <para>
/// Identity is stored, never rebuilt: keys, case IDs, fingerprints and failure signatures are taken
/// as written, so <see cref="ImportContext.Fingerprints"/> and <see cref="ImportContext.RepositoryRoot"/>
/// are not used. The file's <c>sessionId</c> is kept. Only <c>run</c> and <c>environment</c> are
/// stamped (<see cref="SessionStamping"/>).
/// </para>
/// <para>
/// Pure and deterministic: no environment variables, no clock, no network. Errors are diagnostics;
/// exceptions are only for bugs and cancellation.
/// </para>
/// </remarks>
public sealed class SessionImporter : IEvidenceImporter
{
    // How much of a cut-off gzip head CanRead inflates. The two properties come first (Spec 001
    // §3.1); the cap only stops a small head that inflates to a lot.
    private const int MaxInflatedHead = 64 * 1024;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <inheritdoc/>
    public EvidenceFormat Format => EvidenceFormat.XpingSession;

    /// <inheritdoc/>
    /// <remarks>
    /// <see langword="true"/> when the head is a JSON object whose top level has both
    /// <c>schemaVersion</c> and <c>sessionId</c>, in any case. A gzip head is inflated as far as it
    /// goes. The path and extension are not used.
    /// </remarks>
    public bool CanRead(string path, ReadOnlyMemory<byte> head)
    {
        try
        {
            ReadOnlySpan<byte> json = IsGzip(head.Span) ? InflateHead(head) : head.Span;
            return HasSessionProperties(json);
        }
        catch (Exception e) when (e is JsonException or InvalidDataException or InvalidOperationException or ArgumentException or IOException)
        {
            return false;
        }
    }

    /// <inheritdoc/>
    /// <remarks>Does not call <see cref="CanRead"/>: anything given is read as a session.</remarks>
    public async Task<ImportResult> ImportAsync(string path, ImportContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        ImportResult read = await ReadAsync(path, cancellationToken).ConfigureAwait(false);
        if (read.Sessions.Count == 0)
            return read;

        // TODO(spec 082): §5's admission check on the file's runAttempt (no higher attempt, no other
        // commit or repository; XPD084) belongs with the stamping once Spec 082 lands.
        TestSession session = SessionStamping.Stamp(read.Sessions[0], context);
        List<Diagnostic> diagnostics = [.. read.Diagnostics];
        if (ImportDiagnostics.TestsWithoutFingerprint(path, [session]) is { } unfingerprinted)
            diagnostics.Add(unfingerprinted);

        return new ImportResult([session], diagnostics);
    }

    /// <summary>
    /// Reads a session file as written, before stamping (Spec 022 §4.2): store selection needs the
    /// file's own <c>run</c> (§7).
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>
    /// The session and an XPD004 per skipped execution, or no session and the XPD002 or XPD003.
    /// </returns>
    internal static async Task<ImportResult> ReadAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            byte[] bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);
            if (IsGzip(bytes))
                bytes = await InflateAsync(bytes, cancellationToken).ConfigureAwait(false);

            SessionReadResult read = SessionDocument.Read(StrictUtf8.GetString(WithoutBom(bytes)));
            return new ImportResult([read.Session], ImportDiagnostics.Skipped(path, read));
        }
        catch (Exception e) when (ImportDiagnostics.FromException(path, e) is { } diagnostic)
        {
            return ImportResult.Failed(diagnostic);
        }
    }

    private static ReadOnlySpan<byte> Bom => [0xEF, 0xBB, 0xBF];

    private static bool IsGzip(ReadOnlySpan<byte> bytes) => bytes.Length >= 2 && bytes[0] == 0x1f && bytes[1] == 0x8b;

    private static ReadOnlySpan<byte> WithoutBom(ReadOnlySpan<byte> bytes) => bytes.StartsWith(Bom) ? bytes[Bom.Length..] : bytes;

    private static async Task<byte[]> InflateAsync(byte[] bytes, CancellationToken cancellationToken)
    {
        using var compressed = new MemoryStream(bytes, writable: false);
        using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
        using var inflated = new MemoryStream();
        await gzip.CopyToAsync(inflated, cancellationToken).ConfigureAwait(false);
        return inflated.ToArray();
    }

    // A head is usually cut off mid-stream: keep what inflated before the stream ran out or broke.
    private static byte[] InflateHead(ReadOnlyMemory<byte> head)
    {
        using var compressed = new MemoryStream(head.ToArray(), writable: false);
        using var gzip = new GZipStream(compressed, CompressionMode.Decompress);
        byte[] buffer = new byte[MaxInflatedHead];
        int length = 0;
        try
        {
            int read;
            while (length < buffer.Length && (read = gzip.Read(buffer, length, buffer.Length - length)) > 0)
                length += read;
        }
        catch (Exception e) when (e is InvalidDataException or IOException)
        {
            // The cut: what inflated so far is the head.
        }

        return buffer[..length];
    }

    private static bool HasSessionProperties(ReadOnlySpan<byte> json)
    {
        var reader = new Utf8JsonReader(WithoutBom(json), isFinalBlock: false, state: default);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            return false;

        bool version = false;
        bool id = false;
        while (reader.Read())
        {
            if (reader.CurrentDepth != 1 || reader.TokenType != JsonTokenType.PropertyName)
                continue;

            string? name = reader.GetString();
            version |= string.Equals(name, "schemaVersion", StringComparison.OrdinalIgnoreCase);
            id |= string.Equals(name, "sessionId", StringComparison.OrdinalIgnoreCase);
            if (version && id)
                return true;
        }

        return false;
    }
}
