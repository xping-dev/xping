// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.CommandLine;
using Xping.Cli.History;

namespace Xping.Cli.Commands;

/// <summary><c>xping history</c>: commands over the history branch itself (Spec 084).</summary>
internal static class HistoryCommand
{
    public static Command Create(CliContext context)
    {
        return new Command("history", "Check and repair the history branch.")
        {
            Verify(context), Repair(context),
        };
    }

    private static Command Repair(CliContext context)
    {
        var historyRef = CommonOptions.HistoryRef();
        var provider = CommonOptions.Provider();
        var dryRun = CommonOptions.DryRun();
        var command = new Command(
            "repair",
            "Roll the history branch back to its last good commit, keeping every run added since: one new commit, never a force push. "
                + "Runs where compact runs, with the writer credential.")
        {
            historyRef, provider, dryRun,
        };
        command.SetAction((parseResult, cancellationToken) =>
        {
            HistoryRepairOptions options = new(
                parseResult.GetValue(historyRef),
                parseResult.GetValue(provider),
                parseResult.GetValue(dryRun),
                parseResult.GetValue<bool>("--verbose"));
            return HistoryRepairPipeline.Create(context).RunAsync(options, cancellationToken);
        });
        return command;
    }

    private static Command Verify(CliContext context)
    {
        var historyRef = CommonOptions.HistoryRef();
        var provider = CommonOptions.Provider();
        var command = new Command(
            "verify",
            "Verify every commit of the history branch: run files only added, every compaction replayed, every file valid. Writes nothing.")
        {
            historyRef, provider,
        };
        command.SetAction((parseResult, cancellationToken) =>
        {
            HistoryVerifyOptions options = new(
                parseResult.GetValue(historyRef),
                parseResult.GetValue(provider),
                parseResult.GetValue<bool>("--verbose"));
            return HistoryVerifyPipeline.Create(context).RunAsync(options, cancellationToken);
        });
        return command;
    }
}
