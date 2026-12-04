// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;

namespace Xping.Evidence;

/// <summary>
/// Turns one test-results file into sessions (Spec 001 §7).
/// </summary>
/// <remarks>
/// <para>
/// An importer is a pure mapping: the same file and context always give the same sessions. It never
/// reads environment variables; everything it knows about the run comes from
/// <see cref="ImportContext"/>. Identity keys and signatures come from the Session builders, so every
/// importer produces the same values for the same test.
/// </para>
/// <para>
/// Errors are diagnostics, not exceptions. An unknown format, a truncated file or a newer major gives
/// no sessions and an <see cref="DiagnosticSeverity.Error"/>; a bad execution is skipped with a
/// <see cref="DiagnosticSeverity.Warning"/>. Exceptions are for bugs and cancellation only.
/// <see cref="ImportDiagnostics.FromException"/> does the mapping.
/// </para>
/// </remarks>
public interface IEvidenceImporter
{
    /// <summary>Gets the format this importer reads.</summary>
    EvidenceFormat Format { get; }

    /// <summary>Returns whether this importer reads a file, for <c>--results</c> auto-detection.</summary>
    /// <param name="path">The file's path.</param>
    /// <param name="head">The first 4 KiB of the file, or all of it when shorter.</param>
    /// <returns><see langword="true"/> when it does. Never throws.</returns>
    bool CanRead(string path, ReadOnlyMemory<byte> head);

    /// <summary>Imports one file.</summary>
    /// <param name="path">The file's path.</param>
    /// <param name="context">What the CLI knows about the run.</param>
    /// <param name="cancellationToken">Cancels the import.</param>
    /// <returns>One session per producer invocation in the file, and the diagnostics.</returns>
    Task<ImportResult> ImportAsync(string path, ImportContext context, CancellationToken cancellationToken);
}

/// <summary>What the CLI knows about the run an imported file came from.</summary>
/// <param name="Run">The CI run, or <see langword="null"/> for a local run.</param>
/// <param name="Environment">
/// This job's environment as captured (<c>EnvironmentCapture</c>), without <c>--env</c>. Stamping
/// matches a file's environment against it to tell whether the file was written in this job
/// (Spec 024 §7); <see cref="JobEnvironment"/> is what files without one get.
/// </param>
/// <param name="RepositoryRoot">
/// The git work tree root: normalizes signature paths, and makes a test's source file
/// repository-relative for importers that read one (Spec 020 §5.4).
/// </param>
/// <param name="Clock">The clock. Never used for a session's own times.</param>
/// <param name="Fingerprints">
/// The fingerprints the test sources declare, for formats that carry none (Spec 002 §6.3);
/// <see langword="null"/> when none are known, and every test gets a name key.
/// </param>
/// <param name="EnvOverride">
/// The <c>--env</c> value (Spec 024 §7), already checked by the CLI; blank or <see langword="null"/> is none.
/// </param>
public sealed record ImportContext(
    RunContext? Run,
    SessionEnvironment Environment,
    string? RepositoryRoot,
    TimeProvider Clock,
    IFingerprintLookup? Fingerprints = null,
    string? EnvOverride = null)
{
    /// <summary>This job's environment with <c>--env</c> applied: what a file without its own environment gets.</summary>
    public SessionEnvironment JobEnvironment => EnvironmentKey.WithOverride(Environment, EnvOverride);
}

/// <summary>What one import produced.</summary>
/// <param name="Sessions">The sessions; empty when the file was unusable.</param>
/// <param name="Diagnostics">What was noticed on the way.</param>
public sealed record ImportResult(IReadOnlyList<TestSession> Sessions, IReadOnlyList<Diagnostic> Diagnostics)
{
    /// <summary>Gets whether any diagnostic is an error. The command maps this to exit code 2.</summary>
    public bool HasErrors => Diagnostics.Any(d => d.Severity == DiagnosticSeverity.Error);

    /// <summary>The result for a file that gave nothing usable.</summary>
    /// <param name="diagnostic">Why.</param>
    /// <returns>No sessions and the one diagnostic.</returns>
    public static ImportResult Failed(Diagnostic diagnostic) => new([], [diagnostic]);
}
