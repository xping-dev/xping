// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Facts;

/// <summary>
/// Reads the fingerprint markers of one test file on head (Spec 033 §4.2), for the fingerprint
/// search. One per language; <c>Xping.Core</c> can't reference an analyzer, so the search goes
/// through this.
/// </summary>
public interface IFingerprintMarkerReader
{
    /// <summary>The languages this reader reads, as in <see cref="FileFacts.Language"/>.</summary>
    IReadOnlyList<string> Languages { get; }

    /// <summary>
    /// The live test declarations of one file, each with every marker value it carries. Pure: no IO.
    /// </summary>
    /// <param name="file">The file, decoded (Spec 011 §7.4).</param>
    /// <param name="cancellationToken">Stops the parse.</param>
    /// <returns>The tests in source order; empty for a file that doesn't parse.</returns>
    IReadOnlyList<MarkedTest> Read(SourceFile file, CancellationToken cancellationToken);
}

/// <summary>One live test declaration and its fingerprint markers (Spec 033 §4.2).</summary>
/// <param name="Name">The facts' <c>name</c> for the test (Spec 012 §8.1).</param>
/// <param name="Span">The facts' <c>span</c> for the test.</param>
/// <param name="Fingerprint">The resolved fingerprint (Spec 012 §6.3); null when there is none.</param>
/// <param name="Values">
/// Every raw marker value, native and comment, both sides of a conflict included: normalized, blanks
/// dropped, without repeats, ordinal. A non-literal native marker has no value.
/// </param>
public sealed record MarkedTest(string Name, Span Span, string? Fingerprint, IReadOnlyList<string> Values);
