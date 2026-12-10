// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Findings;

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>XP010's messages, without the full stop (Spec 086 §9.3).</summary>
internal static class PipelineWeakenedText
{
    // Spec 005 §10: the change itself is checked at the stricter policy.
    private const string OnceMerged = "; takes effect once merged";

    /// <summary><c>failureAllowed</c>.</summary>
    public static string FailureAllowed(string command, StepKey key) =>
        $"Test step {Quote(command)} may now fail without failing the build: {Quote($"{key.Key}: {key.Value}")}";

    /// <summary><c>exitCodeMasked</c>.</summary>
    public static string ExitCodeMasked(string command, string line) => $"Exit code of {Quote(command)} masked: {Quote(line)}";

    /// <summary><c>testStepDisabled</c>.</summary>
    public static string StepDisabled(string command, StepKey key) => $"Test step {Quote(command)} disabled: {Quote($"{key.Key}: {key.Value}")}";

    /// <summary><c>testStepRemoved</c>.</summary>
    public static string StepRemoved(string command) => $"Test step {Quote(command)} removed";

    /// <summary><c>testFilterAdded</c>.</summary>
    public static string FilterAdded(string command, string filter) => $"Test filter added to {Quote(command)}: {Quote(filter)}";

    /// <summary><c>testFilterChanged</c>.</summary>
    public static string FilterChanged(string command, string old, string @new) =>
        $"Test filter on {Quote(command)} changed from {Quote(old)} to {Quote(@new)}";

    /// <summary><c>testsSkipped</c>.</summary>
    public static string TestsSkipped(string command, string flag) => $"Tests skipped on {Quote(command)}: {Quote(flag)}";

    /// <summary><c>failuresIgnored</c>.</summary>
    public static string FailuresIgnored(string command, string flag) => $"Test failures ignored on {Quote(command)}: {Quote(flag)}";

    /// <summary><c>coverageThresholdLowered</c>.</summary>
    public static string ThresholdLowered(string old, string? @new) => @new is null
        ? $"Coverage threshold {Quote(old)} removed"
        : $"Coverage threshold lowered from {Quote(old)} to {Quote(@new)}";

    /// <summary><c>testFilterAdded</c> by a setting.</summary>
    public static string SettingFilterAdded(string setting, string filter) => $"Test filter added: {Quote(setting)} {Quote(filter)}";

    /// <summary><c>testFilterChanged</c> in a setting.</summary>
    public static string SettingFilterChanged(string setting, string old, string @new) =>
        $"Test filter {Quote(setting)} changed from {Quote(old)} to {Quote(@new)}";

    /// <summary><c>failuresIgnored</c> by a setting.</summary>
    public static string SettingNotTrue(string setting) => $"Test failures ignored: {Quote(setting)} no longer `true`";

    /// <summary><c>testTimeoutLoosened</c>.</summary>
    /// <param name="setting">The setting.</param>
    /// <param name="old">The limit on base.</param>
    /// <param name="new">The limit on head; null for none.</param>
    public static string TimeoutLoosened(string setting, long old, long? @new) => @new is { } limit
        ? string.Create(CultureInfo.InvariantCulture, $"Timeout {Quote(setting)} raised from {old} to {limit}")
        : $"Timeout {Quote(setting)} removed";

    /// <summary><c>testProjectDisabled</c>.</summary>
    public static string ProjectDisabled(string value) => $"Test project disabled: `IsTestProject` set to {Quote(value)}";

    /// <summary><c>testProjectRemoved</c>.</summary>
    public static string ProjectRemoved(string project) => $"Test project {Quote(project)} removed from the solution";

    /// <summary><c>policyLowered</c>.</summary>
    /// <param name="rule">The rule's ID.</param>
    /// <param name="old">Its level on base.</param>
    /// <param name="new">Its level on head.</param>
    /// <param name="scope">The override's glob; null for the root policy.</param>
    /// <param name="agents">Whether only agent PRs are concerned.</param>
    public static string PolicyLowered(string rule, string old, string @new, string? scope, bool agents)
    {
        string under = scope is null ? string.Empty : $" under {Quote(scope)}";
        string who = agents ? " for agent PRs" : string.Empty;
        return $"Policy for {rule} lowered from {old} to {@new}{under}{who}{OnceMerged}";
    }

    /// <summary><c>suppressionAdded</c>.</summary>
    public static string SuppressionAdded(IEnumerable<string> rules, string pattern) =>
        $"Suppression of {string.Join(", ", rules)} on {Quote(pattern)} added{OnceMerged}";

    /// <summary><c>analysisNarrowed</c> by a removed glob.</summary>
    public static string GlobRemoved(string key, string pattern) => $"Glob {Quote(pattern)} removed from {key}{OnceMerged}";

    /// <summary><c>analysisNarrowed</c> by a new glob.</summary>
    public static string GlobAdded(string key, string pattern) =>
        $"Glob {Quote(pattern)} added to {key}, so files it matches are no longer tests{OnceMerged}";

    /// <summary><c>prTriggerRemoved</c>.</summary>
    public static string TriggerRemoved(string name) => $"Workflow with test steps no longer runs on {Quote(name)}";

    /// <summary><c>pipelineUnreadable</c>.</summary>
    public static string Unreadable(string reason)
    {
        string what = reason switch
        {
            "binary" => "is now binary",
            "tooLarge" => "is now over 1 MiB",
            _ => "no longer reads as YAML",
        };
        return $"Pipeline file {what}, so its test steps can't be checked";
    }

    private static string Quote(string text) => FindingText.Quote(text);
}
