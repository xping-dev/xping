// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.CommandLine;
using System.Diagnostics;
using Xping.Cli.Analysis;
using Xping.Cli.Hosting;
using Xping.Core;
using Xping.Core.Changes;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Core.Policy;
using Xping.Core.Results;
using Xping.Core.Rules.Inputs;
using Xping.Reporters;

namespace Xping.Cli.Commands;

/// <summary>
/// <c>xping analyze</c> (Spec 027): the diff pipeline over a (repo, base, head) outside CI, without a
/// provider, results or history. Hidden: it is for Xping's own study tooling and precision tests.
/// </summary>
/// <remarks>TODO(spec 027 phase 2): the manifest form, <c>--facts</c>, <c>--skip-existing</c> and XPD047's partial-clone refusal.</remarks>
internal static class AnalyzeCommand
{
    /// <summary>The one signal of <c>--agent</c> (Spec 027 §5.4, Spec 019 §7).</summary>
    internal static PolicySignal AgentFlag { get; } = new("agentFlag", "Marked as agent-authored by the caller.");

    public static Command Create(CliContext context)
    {
        var baseRev = new Option<string>("--base")
        {
            Description = "The base revision: any commit git resolves locally.",
            Required = true,
        };
        var headRev = new Option<string>("--head")
        {
            Description = "The head revision: any commit git resolves locally.",
            Required = true,
        };
        var repo = new Option<string>("--repo")
        {
            Description = "The repository: a worktree or a bare repo. Default: the current directory.",
        };
        var agent = new Option<bool>("--agent")
        {
            Description = "Treat the change as agent-authored.",
        };
        var format = new Option<ReportFormat>("--format")
        {
            Description = "Output format.",
            DefaultValueFactory = _ => ReportFormat.Text,
        };

        // No sarif: nobody needs it here (§3).
        format.AcceptOnlyFromAmong("text", "json");
        var output = new Option<string>("--output")
        {
            Description = "Write the report to this file instead of standard output.",
        };

        var command = new Command("analyze", "Analyze one change between two commits, without a CI provider.")
        {
            baseRev, headRev, repo, agent, format, output,
        };
        command.Hidden = true;

        command.SetAction((parseResult, cancellationToken) => RunAsync(
            context,
            new SingleTuple(parseResult.GetValue(repo), parseResult.GetRequiredValue(baseRev), parseResult.GetRequiredValue(headRev), parseResult.GetValue(agent)),
            parseResult.GetValue(format),
            parseResult.GetValue(output),
            cancellationToken));
        return command;
    }

    private static async Task<int> RunAsync(
        CliContext context, SingleTuple tuple, ReportFormat format, string? outputPath, CancellationToken cancellationToken)
    {
        // §5.4: the single form adds startup, from process start, as Spec 038 §4.1 times it.
        DateTimeOffset startedAt = ProcessStart() ?? context.Time.GetUtcNow();
        long started = context.Time.GetTimestamp();
        StageTiming startup = new("startup", Math.Max(0, (long)(context.Time.GetUtcNow() - startedAt).TotalMilliseconds));

        string? root = null;
        List<StageTiming> stages = [startup];
        try
        {
            GitRunner git = new();
            long repoStarted = context.Time.GetTimestamp();
            root = ResolveRepo(git, Path.GetFullPath(tuple.Repo ?? ".", context.Workspace.CurrentDirectory), cancellationToken);
            TimeSpan repoTime = context.Time.GetElapsedTime(repoStarted);
            if (root is null)
            {
                stages.Add(new StageTiming("git", (long)repoTime.TotalMilliseconds));
                string named = tuple.Repo is null ? "The current directory" : $"--repo '{tuple.Repo}'";
                Diagnostic missing = DiagnosticCodes.Create(
                    DiagnosticCodes.WorkspaceUnavailable,
                    $"{named} is not a git repository, or doesn't exist. Pass the path of a clone.");
                return await ReportErrorAsync(context, format, outputPath, ExitCodes.InputError, [missing], null, Timing(), cancellationToken)
                    .ConfigureAwait(false);
            }

            // §5.2: Commits mode, never a fetch.
            ChangeRequest change = new(
                root, ChangeMode.Commits, ExplicitBase: tuple.Base, DiffBaseSha: null, DiffBaseRef: null, Head: tuple.Head,
                ProviderCommitSha: null, PullRequestHeadSha: null, DiffExpected: true, ProviderMergeCommitPossible: false, AllowFetch: false);
            DiffPipeline pipeline = new(new GitChangeSource(git), CheckAnalyzers.Analyzers, CheckAnalyzers.Readers, context.Time);

            DiffAnalysis diff;
            try
            {
                diff = pipeline.Analyze(new DiffRequest(root, change, Title: null, Description: null), cancellationToken)
                    ?? throw new InvalidOperationException("A batch request with a base gave no range.");
            }
            catch (DiffInputException ex)
            {
                stages.Add(new StageTiming("git", (long)context.Time.GetElapsedTime(repoStarted).TotalMilliseconds));
                return await ReportErrorAsync(context, format, outputPath, ExitCodes.InputError, ex.Diagnostics, root, Timing(), cancellationToken)
                    .ConfigureAwait(false);
            }

            // §5.4: the repository check counts as git time.
            diff = diff with
            {
                Stages = [.. diff.Stages.Select(stage => stage.Name == "git" ? stage with { DurationMs = stage.DurationMs + (long)repoTime.TotalMilliseconds } : stage)],
            };

            AuthorshipVerdict authorship = tuple.Agent
                ? new AuthorshipVerdict(Authorship.Agent, [AgentFlag])
                : AuthorshipVerdict.Unknown; // TODO(spec 050): git-only detection over the range's commits.
            Evaluation evaluation = CheckEvaluation.Evaluate(
                diff, sides: null, results: null, baselines: null, fingerprints: null, authorship, context.Time, cancellationToken);
            stages.AddRange(evaluation.Stages);

            CheckInputs inputs = new()
            {
                Base = new BaseInput(diff.Changes.Range.MergeBaseSha, tuple.Base),
                Head = new HeadInput(diff.Changes.Range.HeadSha, tuple.Head),
                Changes = new ChangeCounts(diff.Changes.Files.Count, diff.Changes.Files.Count(file => file.Role == FileRole.Test)),
                Results = [],
            };
            CheckResult result = CheckResults.Build(
                CheckMode.Batch,
                inputs,
                evaluation.Policy.Summary,
                evaluation.Policy.Findings,
                evaluation.Diagnostics,
                Timing(),
                ProducerInfo.Xping(XpingApp.InformationalVersion),
                Scrubber(context, root));
            return await ReportAsync(context, format, outputPath, result, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // §6.3: the type and the scrubbed message; the stack trace goes to stderr with --verbose.
            Diagnostic internalError = DiagnosticCodes.Create(
                DiagnosticCodes.InternalError, $"{ex.GetType().FullName}: {ex.Message}");
            try
            {
                await ReportErrorAsync(
                        context, format, outputPath, ExitCodes.InternalError, [internalError], root, Timing(), cancellationToken, writeProblems: false)
                    .ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Any failure to report must not replace the bug that got here.
            catch (Exception)
#pragma warning restore CA1031
            {
                // XpingApp reports the original exception below.
            }

            throw;
        }

        CheckTiming Timing() => new(
            startedAt.ToUniversalTime(),
            startup.DurationMs + (long)context.Time.GetElapsedTime(started).TotalMilliseconds,
            [.. stages]);
    }

    /// <summary>§5.1: the path itself for a bare repo, the worktree's top level otherwise; null when it is neither.</summary>
    private static string? ResolveRepo(GitRunner git, string path, CancellationToken cancellationToken)
    {
        if (!Directory.Exists(path))
            return null;

        GitResult bare = git.Run(path, ["rev-parse", "--is-bare-repository"], cancellationToken);
        if (!bare.Succeeded)
            return null;
        if (bare.FirstLine == "true")
            return path;

        GitResult top = git.Run(path, ["rev-parse", "--show-toplevel"], cancellationToken);
        return top.Succeeded && top.FirstLine.Length > 0 ? Path.GetFullPath(top.FirstLine) : null;
    }

    private static DateTimeOffset? ProcessStart()
    {
        try
        {
            using Process process = Process.GetCurrentProcess();
            return new DateTimeOffset(process.StartTime.ToUniversalTime(), TimeSpan.Zero);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
        catch (NotSupportedException)
        {
            return null;
        }
    }

    private static MessageScrubber Scrubber(CliContext context, string? root) => new(
        root ?? context.Workspace.CurrentDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Redaction.Snapshot());

    private static async Task<int> ReportErrorAsync(
        CliContext context,
        ReportFormat format,
        string? outputPath,
        int exitCode,
        IReadOnlyList<Diagnostic> diagnostics,
        string? root,
        CheckTiming timing,
        CancellationToken cancellationToken,
        bool writeProblems = true)
    {
        CheckResult result = CheckResults.Error(
            exitCode, CheckMode.Batch, CheckInputs.Empty, diagnostics, timing, ProducerInfo.Xping(XpingApp.InformationalVersion), Scrubber(context, root));
        return await ReportAsync(context, format, outputPath, result, cancellationToken, writeProblems).ConfigureAwait(false);
    }

    private static async Task<int> ReportAsync(
        CliContext context, ReportFormat format, string? outputPath, CheckResult result, CancellationToken cancellationToken, bool writeProblems = true)
    {
        // Until Spec 034's text reporter, text means the diagnostics on stderr (§3, Spec 007 §7).
        if (format == ReportFormat.Text)
            RepoConfig.WriteDiagnostics(context, result.Diagnostics);

        IReporter reporter = context.Reporters.Create(format, outputPath);
        IReadOnlyList<Diagnostic> problems = await reporter.ReportAsync(result, cancellationToken).ConfigureAwait(false);
        if (writeProblems)
            RepoConfig.WriteDiagnostics(context, problems.Select(problem => problem with { Message = Redaction.Scrub(problem.Message) }));

        // §8: an output that can't be written is exit 2; an error result keeps its own code.
        bool unwritten = problems.Any(problem => problem.Severity == DiagnosticSeverity.Error);
        return unwritten && result.ExitCode is ExitCodes.Success or ExitCodes.Blocked ? ExitCodes.InputError : result.ExitCode;
    }

    /// <summary>One (repo, base, head) of the single form.</summary>
    /// <param name="Repo">The repository as given; null: the current directory.</param>
    /// <param name="Base">The base revision as given.</param>
    /// <param name="Head">The head revision as given.</param>
    /// <param name="Agent">Whether <c>--agent</c> was given.</param>
    private sealed record SingleTuple(string? Repo, string Base, string Head, bool Agent);
}
