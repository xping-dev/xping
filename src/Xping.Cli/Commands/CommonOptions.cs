// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.CommandLine;
using System.Globalization;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Evidence.Results;
using Xping.Providers;
using Xping.Session.Models.Environments;

namespace Xping.Cli.Commands;

/// <summary>Options several commands share. Each call returns a new instance, because an option belongs to one command.</summary>
/// <remarks>
/// There is no <c>--config</c>: the file is always the root <c>.xping.yml</c>, so a pull request can't
/// point its own check at a weaker file (Spec 005 §3).
/// </remarks>
internal static class CommonOptions
{
    /// <summary>
    /// <c>--verbose</c>, on every command. Built here so <c>XpingApp.Run</c> and the command reference
    /// (Spec 046 §6) describe the same option.
    /// </summary>
    public static Option<bool> Verbose() => new("--verbose")
    {
        Description = "Write diagnostics to standard error.",
        Recursive = true,
    };

    /// <summary><c>--results</c>: a bad pattern is XPD009 and exit 64, before anything runs (Spec 023 §4.2).</summary>
    public static Option<string[]> Results()
    {
        var option = new Option<string[]>("--results")
        {
            Description = "Test result files or glob patterns: JUnit XML, TRX or Xping session files. Repeatable.",
            AllowMultipleArgumentsPerToken = true,
        };
        option.Validators.Add(result =>
        {
            foreach (string value in result.Tokens.Select(token => token.Value))
            {
                if (ResultPatternSyntax.Validate(value) is { } problem)
                    result.AddError($"{problem.Code}: {problem.Message}");
            }
        });
        return option;
    }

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

    /// <summary>
    /// <c>--env</c> (Spec 024 §7): names the matrix leg; the runner class and job stay in the key. No
    /// config key. A bad value is XPD009 and exit 64, before anything runs.
    /// </summary>
    public static Option<string> Env()
    {
        var option = new Option<string>("--env")
        {
            Description = "Matrix leg this job runs, for example \"windows-pg16\": every matrix value except a shard. "
                + "Default: the leg the CI provider names, if any.",
        };
        option.Validators.Add(result =>
        {
            if (result.GetValueOrDefault<string>() is { } value && EnvironmentKey.OverrideProblem(value) is { } problem)
                result.AddError($"{DiagnosticCodes.ConfigInvalid}: {problem}");
        });
        return option;
    }

    public static Option<bool> DryRun() => new("--dry-run")
    {
        Description = "Show what would change without writing anything.",
    };

    /// <summary>
    /// <c>--provider</c> (Spec 008 §8): <c>auto</c> detects the CI provider, a name forces one, <c>none</c>
    /// forces the local path. <c>init</c> has its own, without <c>auto</c> and <c>none</c>.
    /// </summary>
    public static Option<ProviderChoice> Provider()
    {
        var option = new Option<ProviderChoice>("--provider")
        {
            Description = "CI provider: auto (detect), github, gitlab, azure-devops, or none (run as on a laptop). Default: auto.",
            DefaultValueFactory = _ => ProviderChoice.Auto,
            CustomParser = result => result.Tokens.Count == 0 ? ProviderChoice.Auto : ParseProvider(result.Tokens[^1].Value),
        };

        // Lower case only, and the hyphenated name: the enum binder would take "AzureDevOps".
        option.AcceptOnlyFromAmong(ProviderValues);
        return option;
    }

    private static readonly string[] ProviderValues = ["auto", "github", "gitlab", "azure-devops", "none"];

    // The validator rejects anything else; Auto keeps the parser total so it never throws first.
    private static ProviderChoice ParseProvider(string value) => value switch
    {
        "github" => ProviderChoice.GitHub,
        "gitlab" => ProviderChoice.GitLab,
        "azure-devops" => ProviderChoice.AzureDevOps,
        "none" => ProviderChoice.None,
        _ => ProviderChoice.Auto,
    };
}
