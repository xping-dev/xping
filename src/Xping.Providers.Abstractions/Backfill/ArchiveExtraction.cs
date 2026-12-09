// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Providers.Backfill;

/// <summary>What <see cref="BackfillArchive"/> did with an archive (Spec 052 §7.3).</summary>
/// <param name="Extracted">Whether every file was written; when <see langword="false"/> the directory was emptied.</param>
/// <param name="Files">The files written; 0 when refused.</param>
/// <param name="Bytes">The bytes written, as counted; 0 when refused.</param>
/// <param name="Refusal">Why it was refused; <see langword="null"/> when extracted.</param>
/// <param name="Reason">The rule broken, for the verbose log; <see langword="null"/> when extracted.</param>
public sealed record ArchiveExtraction(bool Extracted, int Files, long Bytes, ArchiveRefusal? Refusal, string? Reason);

/// <summary>Why an archive was refused.</summary>
public enum ArchiveRefusal
{
    /// <summary>A size or count limit.</summary>
    Limit,

    /// <summary>Anything else: a bad entry, header, CRC, truncation, or nothing in it.</summary>
    Corrupt,
}
