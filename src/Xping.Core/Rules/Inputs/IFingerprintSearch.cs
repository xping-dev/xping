// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Core.Rules.Inputs;

/// <summary>
/// Finds fingerprint uses on head (Spec 004 §7.6, owner Spec 033 §4.1). Read-only and
/// deterministic for one commit or working tree, so a rule stays a pure function of its context.
/// </summary>
public interface IFingerprintSearch
{
    /// <summary>
    /// Test declarations on head, as the language's reader sees them, whose fingerprint markers hold
    /// <paramref name="fingerprint"/>. The test that carries the value in the diff is in the list
    /// too. A reader sees one file, so a test disabled through another file can be listed: the rules
    /// drop those.
    /// </summary>
    /// <param name="fingerprint">The normalized fingerprint; a blank one is a bug.</param>
    /// <param name="cancellationToken">The rule's token: the search may run git.</param>
    /// <returns>The uses, in path, then span start, then name order.</returns>
    /// <exception cref="ArgumentException">The value is blank.</exception>
    /// <exception cref="FingerprintTooCommonException">The value matches too many files (Spec 033 §4.4).</exception>
    IReadOnlyList<FingerprintUse> Find(string fingerprint, CancellationToken cancellationToken);
}

/// <summary>One test on head with a fingerprint marker holding a value (Spec 033 §4.1).</summary>
/// <param name="Path">The repo-relative path.</param>
/// <param name="TestName">The test's declaring name, as the facts' <c>name</c>.</param>
/// <param name="Span">The declaration, as the facts' <c>span</c>.</param>
/// <param name="Resolved">
/// The value is the test's resolved fingerprint (Spec 002 §6.2), not only a raw marker value (a
/// comment losing to a native marker with another value).
/// </param>
public sealed record FingerprintUse(string Path, string TestName, Span Span, bool Resolved);

/// <summary>
/// A fingerprint value matches too many files to look up (Spec 033 §4.4): a hand-written slug such
/// as <c>Test</c>. The rules catch it per value.
/// </summary>
public sealed class FingerprintTooCommonException : Exception
{
    /// <summary>Creates the exception for a value.</summary>
    /// <param name="fingerprint">The value.</param>
    /// <param name="files">How many files it matched, when known.</param>
    public FingerprintTooCommonException(string fingerprint, int? files)
        : base($"The fingerprint value matches too many files ({files?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "over the cap"}).")
    {
        Fingerprint = fingerprint;
        Files = files;
    }

    /// <summary>Creates the exception.</summary>
    public FingerprintTooCommonException()
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    /// <param name="message">The message.</param>
    public FingerprintTooCommonException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and a cause.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public FingerprintTooCommonException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>The value; null when not given.</summary>
    public string? Fingerprint { get; }

    /// <summary>How many files it matched; null when not known.</summary>
    public int? Files { get; }
}
