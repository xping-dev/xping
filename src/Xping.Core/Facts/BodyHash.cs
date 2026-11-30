// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Xping.Core.Facts;

/// <summary>The hash of a test body's tokens (Spec 003 §6.1). Equal hash means equal body.</summary>
public static class BodyHash
{
    /// <summary>
    /// SHA-256 over the UTF-8 of the tokens, each written <c>&lt;length&gt;:&lt;token&gt;</c> so no
    /// token runs into the next; the first 16 lowercase hex characters.
    /// </summary>
    /// <param name="tokens">The body's tokens.</param>
    /// <returns>The hash.</returns>
    public static string Of(IEnumerable<string> tokens)
    {
        ArgumentNullException.ThrowIfNull(tokens);

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(Delimited(tokens)));
        return Convert.ToHexStringLower(hash, 0, 8);
    }

    // Also the shingle key of BodySimilarity: the same framing keeps ["ab","c"] and ["a","bc"] apart.
    internal static string Delimited(IEnumerable<string> tokens)
    {
        StringBuilder text = new();
        foreach (string token in tokens)
            text.Append(token.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(token);
        return text.ToString();
    }
}
