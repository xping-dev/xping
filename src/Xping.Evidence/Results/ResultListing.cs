// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Runs;
using Xping.Evidence.Capture;

namespace Xping.Evidence.Results;

/// <summary>The files and stores the result patterns name, each file with its importer (Spec 023 §4.1–§4.3).</summary>
/// <param name="Files">The files, in file order: full path, ordinal.</param>
/// <param name="Stores">The sessions directories for store selection (Spec 022 §7), ordinal.</param>
/// <param name="Groups">The capture groups to read (Spec 080 §6.3): each group named or walked into, and each capture folder's selection.</param>
/// <param name="Diagnostics">XPD001, XPD002, XPD009, XPD033, XPD036, XPD037, XPD041 and XPD070 from listing.</param>
public sealed record ResultListing(
    IReadOnlyList<ListedFile> Files,
    IReadOnlyList<string> Stores,
    IReadOnlyList<CaptureSelection> Groups,
    IReadOnlyList<Diagnostic> Diagnostics)
{
    /// <summary>
    /// Gets whether only the newer of the groups and the store's latest run is read: locally, with no
    /// <c>--results</c> (Spec 080 §6.3).
    /// </summary>
    public bool NewerOfGroupsAndStore { get; init; }

    /// <summary>Gets whether a listed file is JUnit or TRX, so the command builds the fingerprint lookup.</summary>
    public bool HasJUnitOrTrx => Files.Any(f => f.Importer.Format is EvidenceFormat.JUnit or EvidenceFormat.Trx);
}

/// <summary>One file to import.</summary>
/// <param name="Path">The full path.</param>
/// <param name="Importer">The first importer whose <c>CanRead</c> accepted it.</param>
/// <param name="FromLiteral">Whether a command-line pattern named it as a literal path.</param>
/// <param name="FromWalk">
/// Whether only directory walks found it: then an import failure is a warning (XPD041), not an error.
/// </param>
public sealed record ListedFile(string Path, IEvidenceImporter Importer, bool FromLiteral, bool FromWalk);

/// <summary>What importing a listing gave (Spec 023 §4.4).</summary>
/// <param name="Inputs">Every session, in file order, then the capture groups', then the store selections'.</param>
/// <param name="Files">The imported and failed files, for Spec 007's <c>inputs.results[]</c>.</param>
/// <param name="Diagnostics">The listing's diagnostics, then each file's in file order, then the capture groups', then the stores'.</param>
public sealed record ResultRead(
    IReadOnlyList<RunInput> Inputs,
    IReadOnlyList<ResultFile> Files,
    IReadOnlyList<Diagnostic> Diagnostics)
{
    /// <summary>Gets whether any diagnostic is an error: the command exits 2 (Spec 001 §7).</summary>
    public bool HasErrors => Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);
}

/// <summary>One file read, for Spec 007's <c>inputs.results[]</c>.</summary>
/// <param name="Path">Repository-relative with <c>/</c> when under the repository root, else the full path.</param>
/// <param name="Format">The format it was read as.</param>
/// <param name="State">Whether its import gave an error.</param>
/// <param name="Sessions">How many sessions it gave.</param>
/// <param name="Executions">How many executions those sessions hold.</param>
public sealed record ResultFile(string Path, EvidenceFormat Format, ResultFileState State, int Sessions, int Executions);

/// <summary>How a results file was read.</summary>
public enum ResultFileState
{
    /// <summary>Imported without an error.</summary>
    Imported,

    /// <summary>Its import gave an error (or, for a walked file, XPD041).</summary>
    Failed,
}
