// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Xping.Session.Models.Environments;

namespace Xping.Evidence;

/// <summary>
/// Gives a session a stable id (Spec 001 §7). Never random at import. The JUnit and TRX importers
/// always derive it: TRX's own <c>TestRun id</c> is not read (Spec 021 §9).
/// </summary>
/// <remarks>
/// A UUIDv5 (RFC 9562) in <see cref="Namespace"/> over the UTF-8 name made of five fields, each
/// written as <c>&lt;length in UTF-16 code units&gt;:&lt;value&gt;</c>, so no value can run into the
/// next: the file's SHA-256 (lowercase hex), the session's index, <c>run.runId</c>,
/// <c>run.runAttempt</c> and <c>environment.key</c>. Absent values are empty, all from the context. The key is the context's environment key
/// after the key rule (an override as it is). Importing one file twice gives one id;
/// byte-identical files from two matrix legs or shards still get two, because their environment
/// keys or runs differ.
/// </remarks>
public static class SessionIds
{
    /// <summary>The fixed namespace every derived session id is in.</summary>
    public static readonly Guid Namespace = new("cfa6ccb7-1d86-4bc5-9c7f-ff6b6263deeb");

    /// <summary>Derives the id of one session in a file.</summary>
    /// <param name="file">The file's bytes.</param>
    /// <param name="index">The session's position in the file, from 0.</param>
    /// <param name="context">The import context.</param>
    /// <returns>The id.</returns>
    public static Guid Derive(ReadOnlySpan<byte> file, int index, ImportContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentOutOfRangeException.ThrowIfNegative(index);

        string name = string.Concat(new[]
        {
            Convert.ToHexStringLower(SHA256.HashData(file)),
            index.ToString(CultureInfo.InvariantCulture),
            context.Run?.RunId ?? string.Empty,
            context.Run?.RunAttempt?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            // Built from the parts, as stamping will build it: an auto key passed in may be stale,
            // and two matrix legs that differ only in their job would then share an id.
            EnvironmentKey.Rebuild(context.Environment).Key,
        }.Select(v => string.Create(CultureInfo.InvariantCulture, $"{v.Length}:{v}")));

        return Version5(Namespace, name);
    }

    /// <summary>Builds a name-based UUID, version 5 (RFC 9562 §5.5).</summary>
    [SuppressMessage(
        "Security",
        "CA5350:Do Not Use Weak Cryptographic Algorithms",
        Justification = "RFC 9562 defines UUIDv5 over SHA-1. The id is a stable name, not a security control.")]
    internal static Guid Version5(Guid @namespace, string name)
    {
        Span<byte> input = stackalloc byte[16];
        @namespace.TryWriteBytes(input, bigEndian: true, out _);

        byte[] hash = SHA1.HashData([.. input, .. Encoding.UTF8.GetBytes(name)]);

        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);

        return new Guid(hash.AsSpan(0, 16), bigEndian: true);
    }
}
