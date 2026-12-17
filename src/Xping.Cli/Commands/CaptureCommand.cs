// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.CommandLine;
using System.CommandLine.Parsing;
using Xping.Cli.Capture;
using Xping.Core;

namespace Xping.Cli.Commands;

/// <summary><c>xping capture -- &lt;command&gt;</c>: run the tests, re-run the failures, keep every attempt (Spec 080).</summary>
internal static class CaptureCommand
{
    /// <summary>The hint every usage error of <c>capture</c> ends with (§3).</summary>
    internal const string Hint = "put the test command after --: xping capture -- dotnet test";

    public static Command Create(CliContext context)
    {
        var results = CommonOptions.Results();
        var env = CommonOptions.Env();
        var provider = CommonOptions.Provider();
        var maxTests = Bounded("--max-tests", 10, 0, 1000, "Most failed tests re-run, 0–1000. 0: no re-runs. Default: 10.");
        var reruns = Bounded("--reruns", 2, 0, 10, "Re-run attempts, 0–10. Default: 2.");
        var rerunTimeout = new Option<int?>("--rerun-timeout")
        {
            Description = "Seconds for all re-run attempts together, 1–86400. Default: the first run's wall time, at least 60.",
        };
        rerunTimeout.Validators.Add(result =>
        {
            if (result.GetValueOrDefault<int?>() is < 1 or > 86400)
                result.AddError($"--rerun-timeout must be 1–86400 seconds; {Hint}");
        });

        var command = new Argument<string[]>("command")
        {
            Description = "The test command and its arguments, after --.",
            Arity = ArgumentArity.ZeroOrMore,
        };

        var capture = new Command(
            "capture",
            "Run the test command, re-run its failed tests and keep every attempt as evidence. Exits with the test command's code.")
        {
            results, env, provider, maxTests, reruns, rerunTimeout, command,
        };
        capture.SetAction(async (parseResult, cancellationToken) =>
        {
            string[] argv = parseResult.GetValue(command) ?? [];
            if (argv.Length == 0 || !AllAfterSeparator(parseResult, argv.Length))
            {
                await context.Error.WriteLineAsync($"xping: {Hint}").ConfigureAwait(false);
                return ExitCodes.UsageError;
            }

            CaptureOptions options = new(
                argv,
                parseResult.GetValue(results) ?? [],
                parseResult.GetValue(env),
                parseResult.GetValue(provider),
                parseResult.GetValue(maxTests),
                parseResult.GetValue(reruns),
                parseResult.GetValue(rerunTimeout));
            return await CapturePipeline.Create(context).RunAsync(options, cancellationToken).ConfigureAwait(false);
        });
        return capture;
    }

    // Every command token must come after `--`: a stray word before it is a mistake, not a command.
    private static bool AllAfterSeparator(ParseResult parseResult, int count)
    {
        int separator = -1;
        for (int i = 0; i < parseResult.Tokens.Count; i++)
        {
            if (parseResult.Tokens[i].Type == TokenType.DoubleDash)
            {
                separator = i;
                break;
            }
        }

        return separator >= 0 && parseResult.Tokens.Count - separator - 1 == count;
    }

    private static Option<int> Bounded(string name, int defaultValue, int min, int max, string description)
    {
        var option = new Option<int>(name) { Description = description, DefaultValueFactory = _ => defaultValue };
        option.Validators.Add(result =>
        {
            int value = result.GetValueOrDefault<int>();
            if (value < min || value > max)
                result.AddError($"{name} must be {min}–{max}; {Hint}");
        });
        return option;
    }
}
