// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Identity;

namespace Xping.Core.Facts;

/// <summary>
/// Reads every test file of a repo into Spec 002's fingerprint lookup (Spec 012 §9): which run names
/// a test is reported under, its declaring name and its fingerprint.
/// </summary>
public interface IIdentityScanner
{
    /// <summary>The languages this scanner reads, as in <see cref="FileFacts.Language"/>.</summary>
    IReadOnlyList<string> Languages { get; }

    /// <summary>
    /// Scans the whole set at once, because inheritance crosses files. Pure and deterministic, like
    /// <see cref="IStaticAnalyzer"/>: no IO, and the same files in any order give the same scan.
    /// </summary>
    /// <param name="files">The test files of this scanner's languages.</param>
    /// <param name="cancellationToken">Stops the scan.</param>
    /// <returns>The scan.</returns>
    IdentityScan Scan(IReadOnlyList<SourceFile> files, CancellationToken cancellationToken);
}

/// <summary>One file of an identity scan, read from the working tree (Spec 012 §9.2).</summary>
/// <param name="Path">The repo-relative path.</param>
/// <param name="Text">The decoded text (Spec 011 §7.4).</param>
public sealed record SourceFile(string Path, string Text);

/// <summary>What an <see cref="IIdentityScanner"/> found (Spec 012 §9.3).</summary>
/// <param name="Entries">
/// One per test and concrete class it runs on, ordered by run name, declaring name, fingerprint
/// (none first) and parameterized; distinct.
/// </param>
/// <param name="FilesRead">How many files the scan was given.</param>
/// <param name="Tests">How many test declarations it found.</param>
/// <param name="Unparsed">The paths with syntax errors, which give no entries; ordinal.</param>
public sealed record IdentityScan(
    IReadOnlyList<IdentityScanEntry> Entries,
    int FilesRead,
    int Tests,
    IReadOnlyList<string> Unparsed);

/// <summary>One pair for <see cref="FingerprintLookup.From"/>.</summary>
/// <param name="RunName">The name a runner reports the test under on one concrete class.</param>
/// <param name="Entry">What the source says about the test; its fingerprint may be null.</param>
public sealed record IdentityScanEntry(string RunName, FingerprintEntry Entry);
