// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Results;
using Xping.Core.Rules;

namespace Xping.Reporters.Layout;

/// <summary>The sections a report puts findings in, in report order (Spec 034 §4.1).</summary>
public enum ReportSectionKind
{
    /// <summary>Level <c>block</c>.</summary>
    Blocking,

    /// <summary>Level <c>warn</c>.</summary>
    Warnings,

    /// <summary>XP005 at <c>info</c>.</summary>
    FailingTests,

    /// <summary>XP009 at <c>info</c>.</summary>
    ExpectationsChanged,

    /// <summary>Any other <c>info</c> finding.</summary>
    Info,
}

/// <summary>One section with findings.</summary>
/// <param name="Kind">The section.</param>
/// <param name="Groups">Its findings grouped by rule, in ordinal rule order.</param>
public sealed record ReportSection(ReportSectionKind Kind, IReadOnlyList<RuleGroup> Groups)
{
    /// <summary>Gets every finding of the section, in group order.</summary>
    public IEnumerable<ReportedFinding> Findings => Groups.SelectMany(group => group.Findings);
}

/// <summary>A section's findings of one rule.</summary>
/// <param name="RuleId">The rule ID, as the result holds it.</param>
/// <param name="Title">The rule's title, from the group's first finding.</param>
/// <param name="Findings">The findings, in <c>findings[]</c> order.</param>
public sealed record RuleGroup(string RuleId, string Title, IReadOnlyList<ReportedFinding> Findings);

/// <summary>
/// Puts each finding in exactly one section (Spec 034 §4.1). Specs 035 and 036 use the same, so a
/// finding sits in the same section in every medium.
/// </summary>
public static class ReportSections
{
    /// <summary>The sections that have findings, in report order.</summary>
    /// <param name="result">The result.</param>
    /// <returns>The sections.</returns>
    public static IReadOnlyList<ReportSection> Of(CheckResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return
        [
            .. result.Findings
                .GroupBy(KindOf)
                .OrderBy(section => section.Key)
                .Select(section => new ReportSection(
                    section.Key,
                    [
                        .. section
                            .GroupBy(finding => finding.RuleId, StringComparer.Ordinal)
                            .OrderBy(group => group.Key, StringComparer.Ordinal)
                            .Select(group => new RuleGroup(group.Key, group.First().Title, [.. group])),
                    ])),
        ];
    }

    /// <summary>
    /// The section of <paramref name="finding"/>. The level decides first, so every finding that
    /// gates is counted as one; only <c>info</c> findings are split by rule.
    /// </summary>
    /// <param name="finding">A finding of <c>findings[]</c>.</param>
    /// <returns>Its section.</returns>
    public static ReportSectionKind KindOf(ReportedFinding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        return finding.Level switch
        {
            PolicyLevel.Block => ReportSectionKind.Blocking,
            PolicyLevel.Warn => ReportSectionKind.Warnings,
            _ when finding.RuleId == RuleIds.FailureTriage => ReportSectionKind.FailingTests,
            _ when finding.RuleId == RuleIds.ExpectationChanged => ReportSectionKind.ExpectationsChanged,
            _ => ReportSectionKind.Info,
        };
    }

    /// <summary>
    /// How many a section counts: findings, except <see cref="ReportSectionKind.FailingTests"/>, which
    /// counts distinct tests (one XP005 finding per test per environment and target).
    /// </summary>
    /// <param name="section">The section.</param>
    /// <returns>The count.</returns>
    public static int Count(ReportSection section)
    {
        ArgumentNullException.ThrowIfNull(section);
        return section.Kind == ReportSectionKind.FailingTests
            ? section.Findings.Select(finding => finding.Subject is ReportedTestSubject test ? "test:" + test.Key : "finding:" + finding.Id)
                .Distinct(StringComparer.Ordinal)
                .Count()
            : section.Findings.Count();
    }
}
