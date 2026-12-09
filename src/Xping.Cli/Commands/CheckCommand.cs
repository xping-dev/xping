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
            Description = "Commit or ref to diff against. Default: detected from the CI provider; with --local, origin's default branch.",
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

        // Only with --local: in CI, authorship comes from commits and the provider (Spec 050), and a
        // flag in the workflow file would add nothing a PR author couldn't remove (Spec 039 §3).
        var agent = new Option<bool>("--agent")
        {
            Description = "With --local: treat the change as agent-authored, so the agent policy overlay applies.",
        };

        var command = new Command("check", "Check a pull/merge request (or the working tree with --local) for weakened tests.")
        {
            results, baseRef, local, agent, format, output, noComment, provider, env,
        };

        // Spec 039 §3: local mode reads no provider, names no CI job and posts nothing, so each of
        // these would do nothing silently. A parse error is exit 64 before anything runs.
        command.Validators.Add(result =>
        {
            // Local and agent are judged by value, not by being typed: `--local false` is CI mode.
            // The CI-only options are judged by being typed, since any value of them does nothing locally.
            bool Given(Option option) => result.GetResult(option) is { Implicit: false };

            if (result.GetValue(local))
            {
                foreach (Option ciOnly in new Option[] { provider, env, noComment }.Where(Given))
                    result.AddError($"{ciOnly.Name} can't be used with --local: local mode reads no CI provider and posts nothing.");
            }
            else if (result.GetValue(agent))
            {
                result.AddError("--agent needs --local: in CI, authorship is detected from the commits and the provider.");
            }
        });

        // No --history-ref: a PR controls its own workflow and must not point its check at a branch it
        // controls (Spec 005 §9).
        command.SetAction((parseResult, cancellationToken) =>
        {
            // Read first: startup ends where the command action starts (Spec 038 §4.1).
            DateTimeOffset processStart = ProcessStart.Read(context.Time);
            CheckOptions options = new(
                parseResult.GetValue(baseRef),
                parseResult.GetValue(results) ?? [],
                parseResult.GetValue(env),
                parseResult.GetValue(provider),
                parseResult.GetValue(format),
                parseResult.GetValue(output),
                parseResult.GetValue(noComment),
                parseResult.GetValue(local),
                parseResult.GetValue(agent));
            return new CheckPipeline(context, new GitRunner(), processStart).RunAsync(options, cancellationToken);
        });
        return command;
    }
}
