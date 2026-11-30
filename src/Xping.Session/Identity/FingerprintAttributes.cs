// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Session.Identity;

/// <summary>
/// The .NET fingerprint attribute, matched by name and never by type, so nothing here references
/// the Xping SDK (Spec 002 §6.2). The source scan, the DLL metadata reader and the SDK all call
/// <see cref="IsMatch"/>.
/// </summary>
public static class FingerprintAttributes
{
    private static readonly string[] Names =
    [
        "TestFingerprint",
        "TestFingerprintAttribute",
        "XpingFingerprint",
        "XpingFingerprintAttribute",
    ];

    /// <summary>Whether an attribute name, as written or as in metadata, is the fingerprint attribute.</summary>
    /// <param name="attributeName">
    /// The name, optionally with a <c>global::</c> prefix, an alias qualifier (<c>alias::</c>) and a
    /// namespace: <c>global::Xping.Sdk.TestFingerprint</c>, <c>Fp::TestFingerprintAttribute</c>.
    /// </param>
    /// <returns>True when the simple name is one of the four spellings, compared ordinal.</returns>
    public static bool IsMatch(string? attributeName)
    {
        if (attributeName is null)
            return false;

        string name = attributeName.Trim();

        // '::' only ever follows the global or alias qualifier, and '.' separates namespaces and
        // types, so the simple name is whatever comes after the last of either.
        int alias = name.LastIndexOf("::", StringComparison.Ordinal);
        if (alias >= 0)
            name = name.Substring(alias + 2);
        name = name.Substring(name.LastIndexOf('.') + 1);

        return Array.IndexOf(Names, name) >= 0;
    }
}
