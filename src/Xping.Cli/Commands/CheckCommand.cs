// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.CommandLine;
using Xping.Cli.Check;
using Xping.Cli.Hosting;
using Xping.Core.Git;
using Xping.Reporters;

namespace Xping.Cli.Commands;

/// <summary><c>xping check</c>: analyse a pull/merge request, or the working tree with <c>--local</c>.</summary>
internal static class CheckCommand
{
    public static Command Create(CliContext context)
    {
        var results = CommonOptions.Results();
        var baseRef = new Option<string>("--base")
        {
            Description = "Commit or ref to diff against. Default: detected from the CI provider.",
        };
        var local = new Option<bool>("--local")
        {
            Description = "Check the working tree on a developer or agent machine instead of a CI pull request.",
        };
        var format = new Option<ReportFormat>("--format")
        {
            Description = "Output format.",
            DefaultValueFactory = _ => ReportFormat.Text,
        };

        // Lower case only: the enum binder alone would also take "Json" or "JSON".
        format.AcceptOnlyFromAmong("text", "json", "sarif");
        var output = new Option<string>("--output")
        {
            Description = "Write the report to this file instead of standard output.",
        };

        // For teams that want only the CI summary but keep the token for API lookups (Spec 035 §3).
        var noComment = new Option<bool>("--no-comment")
        {
            Description = "Don't post or update the PR/MR comment.",
        };

        var provider = CommonOptions.Provider();
        var env = CommonOptions.Env();

        var command = new Command("check", "Check a pull/merge request (or the working tree with --local) for weakened tests.")
        {
            results, baseRef, local, format, output, noComment, provider, env,
        };

        // No --history-ref: a PR controls its own workflow and must not point its check at a branch it
        // controls (Spec 005 §9).
        command.SetAction((parseResult, cancellationToken) =>
        {
            // TODO(spec 039): the local path through the same pipeline.
            if (parseResult.GetValue(local))
                return Task.FromResult(NotImplemented.Report(context, "check --local"));

            // Read first: startup ends where the command action starts (Spec 038 §4.1).
            DateTimeOffset processStart = ProcessStart.Read(context.Time);
            CheckOptions options = new(
                parseResult.GetValue(baseRef),
                parseResult.GetValue(results) ?? [],
                parseResult.GetValue(env),
                parseResult.GetValue(provider),
                parseResult.GetValue(format),
                parseResult.GetValue(output),
                parseResult.GetValue(noComment));
            return new CheckPipeline(context, new GitRunner(), processStart).RunAsync(options, cancellationToken);
        });
        return command;
    }
}
