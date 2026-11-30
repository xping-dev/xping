// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Session.Identity;

/// <summary>
/// Fingerprint values (Spec 002 §6.1): opaque strings, trimmed, compared ordinal. No format check
/// and no case folding, so hand-written slugs key a test exactly like a GUID does.
/// </summary>
public static class Fingerprints
{
    /// <summary>Normalizes a fingerprint as read from any marker or producer.</summary>
    /// <param name="value">The value as written.</param>
    /// <returns>The trimmed value, or null when it is missing, empty or whitespace.</returns>
    public static string? Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value!.Trim();
}

/// <summary>Creates new fingerprint values. <c>xping fingerprint add</c> takes one so its tests are reproducible.</summary>
public interface IFingerprintGenerator
{
    /// <summary>Creates a new fingerprint.</summary>
    /// <returns>A new, never-used value.</returns>
    string NewFingerprint();
}

/// <summary>Creates random (v4) GUIDs, lowercase and hyphenated: <c>3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93</c>.</summary>
public sealed class RandomFingerprintGenerator : IFingerprintGenerator
{
    /// <inheritdoc/>
    public string NewFingerprint() =>
        Guid.NewGuid().ToString("D", System.Globalization.CultureInfo.InvariantCulture);
}
