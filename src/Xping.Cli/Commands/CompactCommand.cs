// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.CommandLine;
using Xping.Cli.Compact;

namespace Xping.Cli.Commands;

/// <summary><c>xping compact</c>: verify history, fold settled runs into <c>stats/</c> and prune old ones (Spec 041).</summary>
internal static class CompactCommand
{
    public static Command Create(CliContext context)
    {
        var historyRef = CommonOptions.HistoryRef();
        var retainDays = CommonOptions.RetainDays();
        var dryRun = CommonOptions.DryRun();
        var provider = CommonOptions.Provider();

        var command = new Command(
            "compact",
            "Verify the history branch, fold settled runs into stats and delete runs past retention, in one commit. "
                + "Runs once a day in a scheduled default-branch job, with the writer credential.")
        {
            historyRef, retainDays, dryRun, provider,
        };
        command.SetAction((parseResult, cancellationToken) =>
        {
            CompactOptions options = new(
                parseResult.GetValue(historyRef),
                parseResult.GetValue(retainDays),
                parseResult.GetValue(provider),
                parseResult.GetValue(dryRun),
                parseResult.GetValue<bool>("--verbose"));
            return CompactPipeline.Create(context).RunAsync(options, cancellationToken);
        });
        return command;
    }
}
