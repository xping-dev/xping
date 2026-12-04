// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.CommandLine;
using Xping.Cli.Hosting;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Providers;
using Xping.Reporters;

namespace Xping.Cli.Commands;

/// <summary><c>xping check</c>: analyse a pull/merge request, or the working tree with <c>--local</c>.</summary>
/// <remarks>TODO(spec): diff, analyzers, evidence import, history baselines, rules, policy, side reporters (Spec 038).</remarks>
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

        var provider = CommonOptions.Provider();

        // TODO(spec 038): passed to ProviderStamping.Environment and the import context once check imports evidence.
        var env = CommonOptions.Env();

        var command = new Command("check", "Check a pull/merge request (or the working tree with --local) for weakened tests.")
        {
            results, baseRef, local, format, output, provider, env,
        };

        // No --history-ref: a PR controls its own workflow and must not point its check at a branch it
        // controls (Spec 005 §9). TODO(spec): on a PR, read the base side too (Spec 038, ConfigSides).
        command.SetAction((parseResult, cancellationToken) => RunAsync(
            context,
            new Reporting(parseResult.GetValue(format), parseResult.GetValue(output), parseResult.GetValue(local) ? CheckMode.Local : CheckMode.Ci),
            parseResult.GetValue(provider),
            cancellationToken));
        return command;
    }

    private static async Task<int> RunAsync(
        CliContext context, Reporting reporting, ProviderChoice providerChoice, CancellationToken cancellationToken)
    {
        DateTimeOffset startedAt = context.Time.GetUtcNow();
        long started = context.Time.GetTimestamp();

        // First, so the job's tokens are known to redaction before anything is written.
        // TODO(spec): the context feeds inputs, the diff base, capabilities and XPD053 (Spec 038).
        if (ProviderStep.TryResolve(context, providerChoice, out ProviderResolution providers) is { } providerExit)
        {
            return await ReportErrorAsync(
                    context, reporting, providerExit, providers.Diagnostics, null, Timing(), cancellationToken)
                .ConfigureAwait(false);
        }

        string? root = null;
        RepoConfigLoad load;
        try
        {
            load = RepoConfig.Load(context, ref root);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // The result gets the type and message, scrubbed by the builder; no stack trace (§7).
            Diagnostic internalError = DiagnosticCodes.Create(
                DiagnosticCodes.InternalError, $"{ex.GetType().FullName}: {ex.Message}");
            try
            {
                await ReportErrorAsync(
                        context, reporting, ExitCodes.InternalError, [internalError], root, Timing(), cancellationToken, writeProblems: false)
                    .ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Any failure to report (a closed pipe, a refused model) must not replace the bug that got here.
            catch (Exception)
#pragma warning restore CA1031
            {
                // The original exception is rethrown below; stderr and --verbose describe it, not this.
                // A failure the reporter returns rather than throws is dropped the same way (writeProblems).
            }

            // XpingApp writes stderr's line (and the stack trace with --verbose) and exits 70, as for any command.
            throw;
        }

        // On stderr whatever the format: with json, stdout carries only the JSON (§7).
        RepoConfig.WriteDiagnostics(context, load.Diagnostics);
        if (load.Config is null)
        {
            // The provider's XPD020 belongs in the result too: an agent reads only the JSON.
            return await ReportErrorAsync(
                    context, reporting, ExitCodes.InputError, [.. providers.Diagnostics, .. load.Diagnostics], root, Timing(), cancellationToken)
                .ConfigureAwait(false);
        }

        // No result yet: exit 69 writes none (§7).
        return NotImplemented.Report(context, "check");

        // TODO(spec): the stages (Spec 038 §7.1).
        CheckTiming Timing() => new(
            startedAt.ToUniversalTime(),
            (long)context.Time.GetElapsedTime(started).TotalMilliseconds,
            []);
    }

    /// <summary>Hands an error result (§7) to the <c>--format</c> reporter.</summary>
    /// <returns>The exit code: the result's, or <see cref="ExitCodes.InputError"/> when the output couldn't be written.</returns>
    private static async Task<int> ReportErrorAsync(
        CliContext context,
        Reporting reporting,
        int exitCode,
        IReadOnlyList<Diagnostic> diagnostics,
        string? root,
        CheckTiming timing,
        CancellationToken cancellationToken,
        bool writeProblems = true)
    {
        var scrubber = new MessageScrubber(
            root ?? context.Workspace.CurrentDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Redaction.Snapshot());
        CheckResult result = CheckResults.Error(
            exitCode, reporting.Mode, CheckInputs.Empty, diagnostics, timing, ProducerInfo.Xping(XpingApp.InformationalVersion), scrubber);
        return await ReportAsync(context, reporting, result, writeProblems, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> ReportAsync(
        CliContext context, Reporting reporting, CheckResult result, bool writeProblems, CancellationToken cancellationToken)
    {
        // TODO(spec): side reporters (comment, summary) run first, so the result holds their
        // diagnostics and the posting stage (Spec 038, Spec 007 §11).
        IReporter reporter = context.Reporters.Create(reporting.Format, reporting.OutputPath);
        IReadOnlyList<Diagnostic> problems = await reporter.ReportAsync(result, cancellationToken).ConfigureAwait(false);
        if (writeProblems)
            RepoConfig.WriteDiagnostics(context, problems.Select(problem => problem with { Message = Redaction.Scrub(problem.Message) }));

        // Failing to write the --format output is exit 2; an error result keeps its own code.
        bool unwritten = problems.Any(problem => problem.Severity == DiagnosticSeverity.Error);
        return unwritten && result.ExitCode is ExitCodes.Success or ExitCodes.Blocked ? ExitCodes.InputError : result.ExitCode;
    }

    /// <summary>How the result is reported: <c>--format</c>, <c>--output</c>, and the mode it records.</summary>
    private sealed record Reporting(ReportFormat Format, string? OutputPath, CheckMode Mode);
}
