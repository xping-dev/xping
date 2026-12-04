// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Reporters.Text;

namespace Xping.Reporters.Layout;

/// <summary>How a finding could be suppressed, as data; each medium words it (Spec 034 §4.3).</summary>
public abstract record SuppressionHint
{
    private protected SuppressionHint(string ruleId)
    {
        RuleId = ruleId;
    }

    /// <summary>Gets the rule to suppress.</summary>
    public string RuleId { get; }
}

/// <summary>An <c>xping:ignore &lt;rule&gt;: &lt;reason&gt;</c> comment on the test (Spec 019 §6.1).</summary>
public sealed record InlineHint : SuppressionHint
{
    /// <summary>Creates the hint.</summary>
    /// <param name="ruleId">The rule to suppress.</param>
    public InlineHint(string ruleId)
        : base(ruleId)
    {
    }
}

/// <summary>A <c>.xping.yml</c> suppression with a <c>test</c> target (Spec 005 §6.2).</summary>
public sealed record ConfigTestHint : SuppressionHint
{
    /// <summary>Creates the hint.</summary>
    /// <param name="ruleId">The rule to suppress.</param>
    /// <param name="test">The <c>test</c> value: <c>fp:&lt;fingerprint&gt;</c> or the test's name.</param>
    /// <param name="appliesOnceMerged">Whether the entry applies only once merged: a deleted test (Spec 005 §6.2).</param>
    public ConfigTestHint(string ruleId, string test, bool appliesOnceMerged)
        : base(ruleId)
    {
        Test = test;
        AppliesOnceMerged = appliesOnceMerged;
    }

    /// <summary>Gets the <c>test</c> value.</summary>
    public string Test { get; }

    /// <summary>Gets a value indicating whether the entry applies only once merged.</summary>
    public bool AppliesOnceMerged { get; }
}

/// <summary>
/// A <c>.xping.yml</c> suppression with a <c>path</c> target. It always applies only once merged
/// (Spec 005 §6.2).
/// </summary>
public sealed record ConfigPathHint : SuppressionHint
{
    /// <summary>Creates the hint.</summary>
    /// <param name="ruleId">The rule to suppress.</param>
    /// <param name="path">The finding's policy path.</param>
    public ConfigPathHint(string ruleId, string path)
        : base(ruleId)
    {
        Path = path;
    }

    /// <summary>Gets the <c>path</c> value.</summary>
    public string Path { get; }
}

/// <summary>Picks a finding's suppression hint (Spec 034 §4.3).</summary>
public static class SuppressionHints
{
    // Spec 005 §7 refuses ?, {, } and ! in a pattern, and * would match more than the file.
    private static readonly char[] GlobCharacters = ['*', '?', '{', '}', '!'];

    /// <summary>
    /// How <paramref name="finding"/> could be suppressed. Exact or absent: when printing a value
    /// for a command would change it, there is no hint, since a pasted <c>?</c> matches nothing.
    /// </summary>
    /// <param name="finding">The finding.</param>
    /// <returns>The hint, or null.</returns>
    public static SuppressionHint? For(ReportedFinding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        FindingLocation? primary = finding.Locations.Count > 0 ? finding.Locations[0] : null;

        SuppressionHint? hint = finding.Subject switch
        {
            ReportedTestSubject { Origin: SubjectOrigin.Facts } when primary?.Side == LocationSide.Head => new InlineHint(finding.RuleId),
            ReportedTestSubject test => new ConfigTestHint(
                finding.RuleId,
                test.Fingerprint is { } fingerprint ? "fp:" + fingerprint : test.Name,
                appliesOnceMerged: primary?.Side == LocationSide.Base),
            ReportedFileSubject when primary is not null && primary.PolicyPath.IndexOfAny(GlobCharacters) < 0 =>
                new ConfigPathHint(finding.RuleId, primary.PolicyPath),
            _ => null,
        };

        return hint is not null && Exact(hint) ? hint : null;
    }

    private static bool Exact(SuppressionHint hint) =>
        Unchanged(hint.RuleId) && hint switch
        {
            ConfigTestHint test => Unchanged(test.Test),
            ConfigPathHint path => Unchanged(path.Path),
            _ => true,
        };

    private static bool Unchanged(string value) =>
        ReferenceEquals(TerminalText.Printable(value, TerminalCharset.Command), value);
}
