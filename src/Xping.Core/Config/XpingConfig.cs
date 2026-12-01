// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Findings;
using Xping.Core.Rules;

namespace Xping.Core.Config;

/// <summary>
/// A loaded <c>.xping.yml</c> (Spec 005 §6, §11). Built by <see cref="ConfigLoader"/>, which has
/// already validated every value.
/// </summary>
/// <param name="SchemaVersion">The file's <c>schemaVersion</c>, <c>"major.minor"</c>.</param>
/// <param name="Policy">The root policy and its agent overlay.</param>
/// <param name="Overrides">Path-scoped policy, in file order; the last matching entry wins.</param>
/// <param name="Suppressions">Suppressions, in file order.</param>
/// <param name="Results">Test result file patterns; empty means the command's own discovery.</param>
/// <param name="History">The history branch and its limits.</param>
/// <param name="Analysis">File classification globs.</param>
/// <param name="Capture">Settings for <c>xping capture</c>.</param>
public sealed record XpingConfig(
    string SchemaVersion,
    PolicyConfig Policy,
    IReadOnlyList<PolicyOverride> Overrides,
    IReadOnlyList<Suppression> Suppressions,
    IReadOnlyList<GlobPattern> Results,
    HistoryConfig History,
    AnalysisConfig Analysis,
    CaptureConfig Capture)
{
    /// <summary>The schema version this Xping writes and reads strictly.</summary>
    public const string CurrentSchemaVersion = "1.0";

    /// <summary>The configuration of a repository without <c>.xping.yml</c>: every default.</summary>
    public static XpingConfig Default { get; } = new(
        CurrentSchemaVersion,
        new PolicyConfig(PolicyLayer.Empty, Agents: null),
        [],
        [],
        [],
        HistoryConfig.Default,
        AnalysisConfig.Default,
        new CaptureConfig(RerunCommand: null));
}

/// <summary>Levels by default, category and rule (Spec 005 §6.1).</summary>
/// <param name="Default">Level for every non-locked rule not named more specifically; null when absent.</param>
/// <param name="Categories">Level per category.</param>
/// <param name="Rules">Level per rule ID.</param>
public sealed record PolicyLayer(
    PolicyLevel? Default,
    IReadOnlyDictionary<RuleCategory, PolicyLevel> Categories,
    IReadOnlyDictionary<string, PolicyLevel> Rules)
{
    /// <summary>A layer that sets nothing.</summary>
    public static PolicyLayer Empty { get; } = new(
        null,
        new Dictionary<RuleCategory, PolicyLevel>(),
        new Dictionary<string, PolicyLevel>(StringComparer.Ordinal));
}

/// <summary>The root policy (Spec 005 §6.1).</summary>
/// <param name="Base">The levels for every pull request.</param>
/// <param name="Agents">The overlay for agent-authored pull requests; null when absent. Only raises.</param>
public sealed record PolicyConfig(PolicyLayer Base, PolicyLayer? Agents);

/// <summary>Policy for the files matching <paramref name="Paths"/> (Spec 005 §6.1).</summary>
/// <param name="Paths">The patterns; at least one.</param>
/// <param name="Policy">The levels for those files.</param>
/// <param name="Line">The entry's line in the file.</param>
public sealed record PolicyOverride(IReadOnlyList<GlobPattern> Paths, PolicyLayer Policy, int Line);

/// <summary>Findings switched off, with a reason (Spec 005 §6.2).</summary>
/// <param name="Rules">The rule IDs suppressed, as written; at least one.</param>
/// <param name="Target">The test or files it applies to.</param>
/// <param name="Reason">Why, as written.</param>
/// <param name="Line">The entry's line in the file.</param>
public sealed record Suppression(IReadOnlyList<string> Rules, SuppressionTarget Target, string Reason, int Line)
{
    /// <summary>Whether this is a <c>test</c> suppression; every <c>path</c> one is wide (Spec 005 §6.2).</summary>
    public bool IsNarrow => Target is TestTarget;

    /// <summary>
    /// The suppression key (Spec 005 §6.2): the set of rule IDs plus the target, compared ordinally.
    /// The reason and line are not part of it. Every comparison between sides uses it.
    /// </summary>
    internal string Key
    {
        get
        {
            string rules = string.Join(",", Rules.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
            string target = Target switch
            {
                TestTarget test => "test\0" + test.Value,
                PathTarget path => "path\0" + path.Pattern.Pattern,
                _ => throw new InvalidOperationException("Unknown suppression target."),
            };
            return rules + "\0" + target;
        }
    }

    /// <summary>
    /// Whether this suppression covers <paramref name="finding"/>: its rule is listed and the target
    /// matches (Spec 005 §6.2). Says nothing about which side the suppression comes from.
    /// </summary>
    /// <param name="finding">The finding.</param>
    /// <returns>True when it matches.</returns>
    public bool Matches(Finding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);
        return Rules.Contains(finding.RuleId, StringComparer.Ordinal)
            && Target.Matches(finding.Subject, finding.PrimaryLocation?.PolicyPath);
    }
}

/// <summary>What a <see cref="Suppression"/> applies to: a <see cref="TestTarget"/> or a <see cref="PathTarget"/>.</summary>
public abstract record SuppressionTarget
{
    private protected SuppressionTarget()
    {
    }

    /// <summary>Whether a finding with this subject and policy path is covered (Spec 005 §6.2).</summary>
    /// <param name="subject">The finding's subject.</param>
    /// <param name="policyPath">The finding's policy path (Spec 004 §4.2); null when it has no location.</param>
    /// <returns>True when the target matches.</returns>
    public abstract bool Matches(FindingSubject subject, string? policyPath);
}

/// <summary>A test: <c>fp:&lt;value&gt;</c> for a fingerprint, otherwise its declaring name. Narrow.</summary>
/// <param name="Value">The value as written.</param>
public sealed record TestTarget(string Value) : SuppressionTarget
{
    private const string FingerprintPrefix = "fp:";

    /// <inheritdoc />
    /// <remarks>
    /// A file finding never matches. <c>fp:</c> compares the trimmed value with the fingerprint;
    /// anything else compares with the declaring name, and for a results finding also with its run
    /// name, which is all a results finding without a source lookup has to offer.
    /// </remarks>
    public override bool Matches(FindingSubject subject, string? policyPath)
    {
        ArgumentNullException.ThrowIfNull(subject);
        if (subject is not TestSubject test)
            return false;
        if (Value.StartsWith(FingerprintPrefix, StringComparison.Ordinal))
        {
            return test.Fingerprint is not null
                && string.Equals(Value[FingerprintPrefix.Length..].Trim(), test.Fingerprint, StringComparison.Ordinal);
        }

        return string.Equals(Value, test.DeclaringName, StringComparison.Ordinal)
            || (test.Origin == SubjectOrigin.Results && string.Equals(Value, test.Name, StringComparison.Ordinal));
    }
}

/// <summary>Files matching a pattern. Always wide (Spec 005 §6.2).</summary>
/// <param name="Pattern">The pattern.</param>
public sealed record PathTarget(GlobPattern Pattern) : SuppressionTarget
{
    /// <inheritdoc />
    /// <remarks>A finding without a location never matches.</remarks>
    public override bool Matches(FindingSubject subject, string? policyPath) =>
        policyPath is not null && Pattern.IsMatch(policyPath);
}

/// <summary>Where history is kept and how much (Spec 005 §6.4).</summary>
/// <param name="Ref">The history branch, a short branch name.</param>
/// <param name="RetainDays">Raw run files older than this are deleted by <c>compact</c>; 1 to 3650.</param>
/// <param name="Window">The rolling window per test per environment; 10 to 10000.</param>
/// <param name="FailureMessages">Whether run files keep a failure message excerpt.</param>
public sealed record HistoryConfig(string Ref, int RetainDays, int Window, FailureMessages FailureMessages)
{
    /// <summary>The defaults: <c>xping-history</c>, 90 days, 100 runs, no failure messages.</summary>
    public static HistoryConfig Default { get; } = new("xping-history", 90, 100, FailureMessages.None);
}

/// <summary>Whether run files keep failure messages (Spec 005 §6.4, Spec 006).</summary>
public enum FailureMessages
{
    /// <summary>No failure message text.</summary>
    None,

    /// <summary>An excerpt of each failure message.</summary>
    Excerpt,
}

/// <summary>File classification globs (Spec 005 §6.5).</summary>
/// <param name="Tests">Added to Spec 011's classification; null: nothing added.</param>
/// <param name="Production">
/// Among files with no other role; null: every file that isn't a test, pipeline, test config, build or
/// snapshot file.
/// </param>
/// <param name="Snapshots">Snapshot files for XP009.</param>
public sealed record AnalysisConfig(
    IReadOnlyList<GlobPattern>? Tests,
    IReadOnlyList<GlobPattern>? Production,
    IReadOnlyList<GlobPattern> Snapshots)
{
    /// <summary>The patterns <see cref="Snapshots"/> holds when the file doesn't set it.</summary>
    public static IReadOnlyList<string> DefaultSnapshotPatterns { get; } =
        ["**/*.verified.*", "**/__snapshots__/**", "**/*.snap"];

    /// <summary>No extra tests or production globs, the default snapshot globs.</summary>
    public static AnalysisConfig Default { get; } = new(
        null,
        null,
        [.. DefaultSnapshotPatterns.Select(p => GlobPattern.TryParse(p, out _)!)]);
}

/// <summary>Settings for <c>xping capture</c> (Spec 005 §6.6).</summary>
/// <param name="RerunCommand">The re-run template for runners Spec 081 doesn't know; null when absent.</param>
public sealed record CaptureConfig(string? RerunCommand);

/// <summary>What <see cref="ConfigLoader"/> returns.</summary>
/// <param name="Config">The configuration; null if and only if a diagnostic is an error.</param>
/// <param name="Diagnostics">Errors and warnings, in line order, then column.</param>
public sealed record ConfigLoadResult(XpingConfig? Config, IReadOnlyList<Diagnostic> Diagnostics);
