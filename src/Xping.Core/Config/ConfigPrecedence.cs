// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.Json.Nodes;
using Xping.Core.Diagnostics;

namespace Xping.Core.Config;

/// <summary>
/// Command-line option over file over default, per setting (Spec 005 §9). Command-line values are
/// checked with the same rules and message text as the file's.
/// </summary>
public static class ConfigPrecedence
{
    private const string RetainDaysPointer = "/history/retainDays";

    /// <summary>The history branch.</summary>
    /// <param name="option"><c>--history-ref</c>, already validated; null when not given.</param>
    /// <param name="history">The config's history section.</param>
    /// <returns>The option when given, else the config's.</returns>
    public static string HistoryRef(string? option, HistoryConfig history)
    {
        ArgumentNullException.ThrowIfNull(history);
        return option ?? history.Ref;
    }

    /// <summary>The retention in days.</summary>
    /// <param name="option"><c>--retain-days</c>, already validated; null when not given.</param>
    /// <param name="history">The config's history section.</param>
    /// <returns>The option when given, else the config's.</returns>
    public static int RetainDays(int? option, HistoryConfig history)
    {
        ArgumentNullException.ThrowIfNull(history);
        return option ?? history.RetainDays;
    }

    /// <summary>
    /// The result file patterns and the directory they are relative to. Command-line patterns are
    /// relative to the current directory; config globs to the repo root, never the current
    /// directory (§6.3, §7). Spec 023 resolves them.
    /// </summary>
    /// <param name="option"><c>--results</c>; null or empty when not given.</param>
    /// <param name="config">The config's <c>results</c>.</param>
    /// <param name="repoRoot">The repo root.</param>
    /// <param name="currentDirectory">The current directory.</param>
    /// <returns>The patterns with their base directory.</returns>
    public static ResultPatterns Results(
        IReadOnlyList<string>? option, IReadOnlyList<GlobPattern> config, string repoRoot, string currentDirectory)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(repoRoot);
        ArgumentNullException.ThrowIfNull(currentDirectory);
        return option is { Count: > 0 }
            ? new ResultPatterns([.. option], currentDirectory, FromCommandLine: true)
            : new ResultPatterns([.. config.Select(p => p.Pattern)], repoRoot, FromCommandLine: false);
    }

    /// <summary>Checks a <c>--history-ref</c> value as <c>history.ref</c> is checked (§6.4).</summary>
    /// <param name="value">The value.</param>
    /// <returns>Null when valid; else an error the CLI turns into exit 64.</returns>
    public static Diagnostic? ValidateHistoryRef(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return BranchName.Problem(value) is { } problem
            ? DiagnosticCodes.Create(DiagnosticCodes.ConfigInvalid, BranchName.Message(value, problem))
            : null;
    }

    /// <summary>Checks a <c>--retain-days</c> value as <c>history.retainDays</c> is checked (§6.4).</summary>
    /// <param name="value">The value.</param>
    /// <returns>Null when valid; else an error the CLI turns into exit 64.</returns>
    public static Diagnostic? ValidateRetainDays(int value)
    {
        JsonObject? node = ConfigSchema.NodeAt(ConfigPaths.Segments(RetainDaysPointer));
        int minimum = node!["minimum"]!.GetValue<int>();
        int maximum = node["maximum"]!.GetValue<int>();
        return value < minimum || value > maximum
            ? DiagnosticCodes.Create(
                DiagnosticCodes.ConfigInvalid,
                ConfigMessages.OutOfRange(RetainDaysPointer, value.ToString(CultureInfo.InvariantCulture)))
            : null;
    }
}

/// <summary>Result file patterns with the directory they are relative to (Spec 005 §9).</summary>
/// <param name="Patterns">The raw patterns.</param>
/// <param name="BaseDirectory">
/// The directory they are relative to: the repo root for config globs, the current directory for
/// <c>--results</c>.
/// </param>
/// <param name="FromCommandLine">Whether they come from <c>--results</c>.</param>
public sealed record ResultPatterns(IReadOnlyList<string> Patterns, string BaseDirectory, bool FromCommandLine);
