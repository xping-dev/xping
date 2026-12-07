// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Providers.Environment;

namespace Xping.Providers.Summary;

/// <summary>
/// Where a provider shows the CI summary (Spec 036 §4). Read from env only; nothing is checked on disk.
/// </summary>
public abstract record SummaryTarget
{
    private protected SummaryTarget()
    {
    }

    /// <summary>
    /// The target for a path read from <paramref name="variable"/>: <see cref="NoSummaryTarget"/> when
    /// it is unset or empty, holds CR, LF or <c>%</c>, or is not an absolute path (Spec 036 §4).
    /// </summary>
    /// <param name="env">The environment.</param>
    /// <param name="variable">The variable holding the path or the directory.</param>
    /// <param name="target">Builds the target from the variable's value.</param>
    /// <returns>The target, or why there is none.</returns>
    public static SummaryTarget FromVariable(IEnvironmentVariableProvider env, string variable, Func<string, SummaryTarget> target)
    {
        ArgumentNullException.ThrowIfNull(env);
        ArgumentNullException.ThrowIfNull(target);

        // Used as set: a runner never pads it, and a padded path is another path.
        string? value = env.GetVariable(variable);
        if (string.IsNullOrWhiteSpace(value))
            return new NoSummaryTarget(variable, SummaryVariableProblem.Unset);

        // Azure DevOps' logging command would need its escapes for these; temp directories never hold them.
        if (value.AsSpan().IndexOfAny('\r', '\n', '%') >= 0)
            return new NoSummaryTarget(variable, SummaryVariableProblem.UnusableCharacter);

        return Path.IsPathFullyQualified(value)
            ? target(value)
            : new NoSummaryTarget(variable, SummaryVariableProblem.NotAbsolute);
    }
}

/// <summary>GitHub's step summary file: appended to, other steps write there too.</summary>
/// <param name="Path">The file, from <c>GITHUB_STEP_SUMMARY</c>.</param>
public sealed record StepSummaryFile(string Path) : SummaryTarget;

/// <summary>Azure DevOps' summary file: written, then attached with <c>##vso[task.uploadsummary]</c>.</summary>
/// <param name="Path">The file, under <c>AGENT_TEMPDIRECTORY</c>.</param>
public sealed record UploadedSummaryFile(string Path) : SummaryTarget;

/// <summary>GitLab's Code Quality report: written, and declared by the job as an artifact.</summary>
/// <param name="Path">The file, under <c>CI_PROJECT_DIR</c>.</param>
public sealed record CodeQualityFile(string Path) : SummaryTarget;

/// <summary>No summary can be written: the variable is missing or not usable.</summary>
/// <param name="Variable">The variable's name (never its value).</param>
/// <param name="Problem">What is wrong with it.</param>
public sealed record NoSummaryTarget(string Variable, SummaryVariableProblem Problem) : SummaryTarget;

/// <summary>Why a summary variable gives no target (Spec 036 §4, §9).</summary>
public enum SummaryVariableProblem
{
    /// <summary>Unset or empty.</summary>
    Unset,

    /// <summary>Not an absolute path.</summary>
    NotAbsolute,

    /// <summary>Holds CR, LF or <c>%</c>.</summary>
    UnusableCharacter,
}
