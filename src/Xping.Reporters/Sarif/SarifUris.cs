// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;

namespace Xping.Reporters.Sarif;

/// <summary>Repo-relative paths as SARIF URI references (Spec 037 §6.3).</summary>
internal static class SarifUris
{
    /// <summary>
    /// Percent-encodes <paramref name="path"/> per RFC 3986, segment by segment: every UTF-8 byte
    /// that isn't unreserved or a sub-delim becomes <c>%XX</c>, and <c>/</c> stays. <c>:</c> and
    /// <c>@</c> are encoded too: a first segment with <c>:</c> would read as a scheme.
    /// </summary>
    /// <param name="path">A repo-relative path with <c>/</c> separators.</param>
    /// <returns>The relative URI reference.</returns>
    public static string Encode(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        byte[] bytes = Encoding.UTF8.GetBytes(path);
        StringBuilder encoded = new(bytes.Length + 8);
        foreach (byte b in bytes)
        {
            if (Kept(b))
                encoded.Append((char)b);
            else
                encoded.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
        }

        return encoded.ToString();
    }

    private static bool Kept(byte b) =>
        b is (>= (byte)'A' and <= (byte)'Z') or (>= (byte)'a' and <= (byte)'z') or (>= (byte)'0' and <= (byte)'9')
            or (byte)'-' or (byte)'.' or (byte)'_' or (byte)'~'
            or (byte)'!' or (byte)'$' or (byte)'&' or (byte)'\'' or (byte)'(' or (byte)')'
            or (byte)'*' or (byte)'+' or (byte)',' or (byte)';' or (byte)'='
            or (byte)'/';
}
