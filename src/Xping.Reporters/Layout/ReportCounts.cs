// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Results;

namespace Xping.Reporters.Layout;

/// <summary>The numbers of every medium's summary line (Spec 034 §4.2).</summary>
/// <param name="Blocking">Findings in <see cref="ReportSectionKind.Blocking"/>.</param>
/// <param name="Warnings">Findings in <see cref="ReportSectionKind.Warnings"/>.</param>
/// <param name="FailingTests">Distinct tests in <see cref="ReportSectionKind.FailingTests"/>.</param>
/// <param name="ExpectationsChanged">Findings in <see cref="ReportSectionKind.ExpectationsChanged"/>.</param>
/// <param name="Info">Findings in <see cref="ReportSectionKind.Info"/>.</param>
/// <param name="Suppressed">Suppressed findings.</param>
/// <param name="SuppressedInChange">Suppressed findings whose suppression was added in this change.</param>
/// <param name="DiagnosticErrors">Diagnostics at <c>error</c>.</param>
/// <param name="DiagnosticWarnings">Diagnostics at <c>warning</c>.</param>
/// <param name="DiagnosticInfos">Diagnostics at <c>info</c>.</param>
public sealed record ReportCounts(
    int Blocking,
    int Warnings,
    int FailingTests,
    int ExpectationsChanged,
    int Info,
    int Suppressed,
    int SuppressedInChange,
    int DiagnosticErrors,
    int DiagnosticWarnings,
    int DiagnosticInfos)
{
    /// <summary>Counts <paramref name="result"/>.</summary>
    /// <param name="result">The result.</param>
    /// <returns>The counts.</returns>
    public static ReportCounts Of(CheckResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        IReadOnlyList<ReportSection> sections = ReportSections.Of(result);

        int Section(ReportSectionKind kind) =>
            sections.FirstOrDefault(section => section.Kind == kind) is { } section ? ReportSections.Count(section) : 0;

        int Diagnostics(DiagnosticSeverity severity) => result.Diagnostics.Count(diagnostic => diagnostic.Severity == severity);

        return new ReportCounts(
            Section(ReportSectionKind.Blocking),
            Section(ReportSectionKind.Warnings),
            Section(ReportSectionKind.FailingTests),
            Section(ReportSectionKind.ExpectationsChanged),
            Section(ReportSectionKind.Info),
            result.Suppressed.Count,
            result.Suppressed.Count(finding => finding.Suppression?.AddedInChange == true),
            Diagnostics(DiagnosticSeverity.Error),
            Diagnostics(DiagnosticSeverity.Warning),
            Diagnostics(DiagnosticSeverity.Info));
    }
}
