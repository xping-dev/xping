// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.CommandLine;
using Xping.Cli.Stats;
using Xping.Reporters;

namespace Xping.Cli.Commands;

/// <summary><c>xping stats</c>: totals from the local copy of the history branch (Spec 083 §3).</summary>
internal static class StatsCommand
{
    public static Command Create(CliContext context)
    {
        var historyRef = CommonOptions.HistoryRef();
        var format = new Option<ReportFormat>("--format")
        {
            Description = "Output format.",
            DefaultValueFactory = _ => ReportFormat.Text,
        };

        // No SARIF: totals aren't findings. Lower case only, as check's.
        format.AcceptOnlyFromAmong("text", "json");
        var output = new Option<string>("--output")
        {
            Description = "Write the totals to this file instead of standard output.",
        };

        var command = new Command(
            "stats",
            "Print totals from the local copy of the history branch: runs, test results, tests, environments and findings per rule. "
                + "Numbers, dates and rule IDs only. Never fetches; nothing is sent anywhere.")
        {
            historyRef, format, output,
        };
        command.SetAction((parseResult, cancellationToken) =>
        {
            StatsOptions options = new(
                parseResult.GetValue(historyRef),
                parseResult.GetValue(format),
                parseResult.GetValue(output));
            return StatsPipeline.Create(context).RunAsync(options, cancellationToken);
        });
        return command;
    }
}
