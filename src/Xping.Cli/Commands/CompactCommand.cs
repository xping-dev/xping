// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.CommandLine;

namespace Xping.Cli.Commands;

/// <summary><c>xping compact</c>: roll raw runs up into <c>stats/</c> and prune old ones.</summary>
/// <remarks>TODO(spec): baselines per environment, retention.</remarks>
internal static class CompactCommand
{
    public static Command Create(CliContext context)
    {
        var provider = CommonOptions.Provider();

        var command = new Command("compact", "Roll raw history runs up into baselines and prune old runs.")
        {
            CommonOptions.HistoryRef(), CommonOptions.RetainDays(), CommonOptions.DryRun(), provider,
        };
        command.SetAction(parseResult =>
            ProviderStep.TryResolve(context, parseResult.GetValue(provider), out _)
            ?? RepoConfig.TryLoad(context, out _)
            ?? NotImplemented.Report(context, "compact"));
        return command;
    }
}
