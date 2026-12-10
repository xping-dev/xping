// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>XP010's messages, without the full stop (Spec 086 §9.3).</summary>
internal static class PipelineWeakenedText
{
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
