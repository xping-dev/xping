// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.CommandLine;
using System.Globalization;
using Xping.Core.Config;

namespace Xping.Cli.Commands;

/// <summary>Options several commands share. Each call returns a new instance, because an option belongs to one command.</summary>
/// <remarks>
/// There is no <c>--config</c>: the file is always the root <c>.xping.yml</c>, so a pull request can't
/// point its own check at a weaker file (Spec 005 §3).
/// </remarks>
internal static class CommonOptions
{
    public static Option<string[]> Results() => new("--results")
    {
        Description = "Test result files or glob patterns: JUnit XML, TRX or Xping session files. Repeatable.",
        AllowMultipleArgumentsPerToken = true,
    };

    /// <summary>
    /// <c>--history-ref</c>, checked as <c>history.ref</c> is. No default here: it lives in the config's
    /// defaults only (Spec 005 §9). Never on <c>check</c>, whose history comes from the base side.
    /// </summary>
    public static Option<string> HistoryRef()
    {
        var option = new Option<string>("--history-ref")
        {
            Description = "Branch that holds execution history. Default: history.ref in .xping.yml, else xping-history.",
        };
        option.Validators.Add(result =>
        {
            if (result.GetValueOrDefault<string>() is { } value && ConfigPrecedence.ValidateHistoryRef(value) is { } problem)
                result.AddError(problem.Message);
        });
        return option;
    }

    /// <summary><c>--retain-days</c>, checked as <c>history.retainDays</c> is (Spec 005 §9).</summary>
    public static Option<int?> RetainDays()
    {
        var option = new Option<int?>("--retain-days")
        {
            Description = "Delete raw run files older than this many days after rolling them up. Default: history.retainDays in .xping.yml, else 90.",
        };
        option.Validators.Add(result =>
        {
            // Read from the token: the parser runs validators even when conversion failed, and reading
            // the value then throws. A token that isn't a number already has the parser's error.
            if (result.Tokens.Count > 0
                && int.TryParse(result.Tokens[^1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                && ConfigPrecedence.ValidateRetainDays(value) is { } problem)
            {
                result.AddError(problem.Message);
            }
        });
        return option;
    }

    public static Option<bool> DryRun() => new("--dry-run")
    {
        Description = "Show what would change without writing anything.",
    };
}
