// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Xping.History.Verification;

/// <summary>
/// Git blob IDs computed in process (Spec 084 §4.3 step 4), so a replay's bytes are compared with a
/// commit's tree without writing them to git or reading the stored file.
/// </summary>
public static class HistoryBlobId
{
    /// <summary>The SHA-1 object format.</summary>
    public const string Sha1 = "sha1";

    /// <summary>The SHA-256 object format.</summary>
    public const string Sha256 = "sha256";

    /// <summary>The blob ID git gives some bytes: the hash of <c>blob &lt;length&gt;\0&lt;bytes&gt;</c>.</summary>
    /// <param name="content">The bytes.</param>
    /// <param name="objectFormat"><see cref="Sha1"/> or <see cref="Sha256"/>.</param>
    /// <returns>The ID, lowercase hex.</returns>
    /// <exception cref="ArgumentException">An unknown object format.</exception>
    public static string Compute(ReadOnlySpan<byte> content, string objectFormat)
    {
        // SHA-1 is git's object format here, not a security choice of ours (CA5350).
#pragma warning disable CA5350
        using IncrementalHash hash = objectFormat switch
        {
            Sha1 => IncrementalHash.CreateHash(HashAlgorithmName.SHA1),
            Sha256 => IncrementalHash.CreateHash(HashAlgorithmName.SHA256),
            _ => throw new ArgumentException($"Unknown object format '{objectFormat}'.", nameof(objectFormat)),
        };
#pragma warning restore CA5350

        hash.AppendData(Encoding.ASCII.GetBytes("blob " + content.Length.ToString(CultureInfo.InvariantCulture) + "\0"));
        hash.AppendData(content);
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
