// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.CommandLine;
using Xping.Cli.Record;

namespace Xping.Cli.Commands;

/// <summary><c>xping record</c>: append this default-branch run to history (Spec 040).</summary>
internal static class RecordCommand
{
    public static Command Create(CliContext context)
    {
        var results = CommonOptions.Results();
        var historyRef = CommonOptions.HistoryRef();
        var provider = CommonOptions.Provider();
        var env = CommonOptions.Env();
        var fanIn = new Option<bool>("--fan-in")
        {
            Description = "Record every job's results found, one run file per environment, not only this job's. "
                + "For one record job over sessions other jobs uploaded, such as shards.",
        };

        // TODO(spec 040 phase 2): the empty SARIF baseline is written to this file (§4.4).
        var sarif = new Option<string>("--sarif")
        {
            Description = "Write an empty SARIF log to this file: the default branch's code-scanning baseline.",
        };

        var command = new Command("record", "Append this default-branch run to execution history.")
        {
            results, historyRef, provider, env, fanIn, sarif,
        };
        command.SetAction((parseResult, cancellationToken) =>
        {
            RecordOptions options = new(
                parseResult.GetValue(results) ?? [],
                parseResult.GetValue(env),
                parseResult.GetValue(historyRef),
                parseResult.GetValue(provider),
                parseResult.GetValue(fanIn),
                parseResult.GetValue(sarif));
            return RecordPipeline.Create(context).RunAsync(options, cancellationToken);
        });
        return command;
    }
}
