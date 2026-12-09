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
        var command = new Command("history", "Check the history branch.")
        {
            Verify(context),
        };

        // TODO(spec 084 phase 3): `history repair` (§6).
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
