// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Findings;

namespace Xping.Core.Results;

/// <summary>
/// Builds check results (Spec 007 §12). Both builders sort, set the outcome and exit code, and run
/// every diagnostic and result path through the <see cref="MessageScrubber"/>, so no caller can skip it.
/// </summary>
public static class CheckResults
{
    /// <summary>The result of a check that finished.</summary>
    /// <param name="mode">How <c>check</c> ran.</param>
    /// <param name="inputs">What it looked at.</param>
    /// <param name="policy">The policy applied.</param>
    /// <param name="findings">Findings after policy; a suppressed one goes to <c>suppressed[]</c>.</param>
    /// <param name="diagnostics">Every diagnostic of the run.</param>
    /// <param name="timing">How long it took; null in tests.</param>
    /// <param name="producer">The tool that wrote it.</param>
    /// <param name="scrubber">Removes secrets and runner paths.</param>
    /// <returns>The result, outcome <c>pass</c>, <c>warn</c> or <c>block</c>.</returns>
    /// <exception cref="ArgumentException">A finding's rule isn't in the catalog, or its level is <c>off</c>.</exception>
    public static CheckResult Build(
        CheckMode mode,
        CheckInputs inputs,
        PolicySummary policy,
        IReadOnlyList<ResolvedFinding> findings,
        IReadOnlyList<Diagnostic> diagnostics,
        CheckTiming? timing,
        ProducerInfo producer,
        MessageScrubber scrubber)
    {
        RequireMode(mode);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(findings);
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(producer);
        ArgumentNullException.ThrowIfNull(scrubber);

        ReportedFinding[] ordered =
        [
            .. findings
                .Select(resolved => resolved ?? throw new ArgumentException("A finding is null.", nameof(findings)))
                .OrderBy(resolved => resolved.Finding, FindingOrder.Comparer)
                .Select(ReportedFinding.From),
        ];
        ReportedFinding[] reported = [.. ordered.Where(finding => finding.Suppression is null)];
        ReportedFinding[] suppressed = [.. ordered.Where(finding => finding.Suppression is not null)];
        CheckOutcome outcome = CheckOutcomes.From(reported);

        return new CheckResult(
            CheckResultSchema.Current,
            producer,
            mode,
            outcome,
            CheckOutcomes.ExitCode(outcome),
            scrubber.Scrub(inputs),
            policy,
            reported,
            suppressed,
            Scrub(diagnostics, scrubber),
            timing);
    }

    /// <summary>
    /// The result of a check that couldn't finish (Spec 007 §7): <c>outcome: error</c>, no policy,
    /// no findings.
    /// </summary>
    /// <param name="exitCode"><see cref="ExitCodes.InputError"/> or <see cref="ExitCodes.InternalError"/>.</param>
    /// <param name="mode">How <c>check</c> ran.</param>
    /// <param name="inputs">The inputs as far as known.</param>
    /// <param name="diagnostics">The diagnostics; at least one an error.</param>
    /// <param name="timing">How long it took; null in tests.</param>
    /// <param name="producer">The tool that wrote it.</param>
    /// <param name="scrubber">Removes secrets and runner paths.</param>
    /// <returns>The error result.</returns>
    /// <exception cref="ArgumentException">No error diagnostic, or an exit code other than 2 or 70.</exception>
    public static CheckResult Error(
        int exitCode,
        CheckMode mode,
        CheckInputs inputs,
        IReadOnlyList<Diagnostic> diagnostics,
        CheckTiming? timing,
        ProducerInfo producer,
        MessageScrubber scrubber)
    {
        RequireMode(mode);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(diagnostics);
        ArgumentNullException.ThrowIfNull(producer);
        ArgumentNullException.ThrowIfNull(scrubber);
        if (exitCode is not (ExitCodes.InputError or ExitCodes.InternalError))
            throw new ArgumentOutOfRangeException(nameof(exitCode), exitCode, "An error result exits with 2 or 70.");
        if (!diagnostics.Any(diagnostic => diagnostic?.Severity == DiagnosticSeverity.Error))
            throw new ArgumentException("An error result needs at least one error diagnostic.", nameof(diagnostics));

        return new CheckResult(
            CheckResultSchema.Current,
            producer,
            mode,
            CheckOutcome.Error,
            CheckOutcomes.ExitCode(CheckOutcome.Error, exitCode),
            scrubber.Scrub(inputs),
            Policy: null,
            [],
            [],
            Scrub(diagnostics, scrubber),
            timing);
    }

    private static Diagnostic[] Scrub(IReadOnlyList<Diagnostic> diagnostics, MessageScrubber scrubber) =>
    [
        .. diagnostics
            .Select(diagnostic => scrubber.Scrub(
                diagnostic ?? throw new ArgumentException("A diagnostic is null.", nameof(diagnostics))))
            .Order(DiagnosticOrder.Comparer),
    ];

    private static void RequireMode(CheckMode mode)
    {
        if (!Enum.IsDefined(mode))
            throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown mode.");
    }
}
