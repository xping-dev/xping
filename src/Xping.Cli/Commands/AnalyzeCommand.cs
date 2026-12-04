// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.CommandLine;
using System.CommandLine.Parsing;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text;
using Microsoft.Extensions.Logging;
using Xping.Cli.Analysis;
using Xping.Cli.Hosting;
using Xping.Core;
using Xping.Core.Changes;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Git;
using Xping.Core.Matching;
using Xping.Core.Policy;
using Xping.Core.Results;
using Xping.Core.Rules.Inputs;
using Xping.Reporters;
using Xping.Reporters.Json;

namespace Xping.Cli.Commands;

/// <summary>
/// <c>xping analyze</c> (Spec 027): the diff pipeline over (repo, base, head) tuples outside CI,
/// without a provider, results or history. Hidden: it is for Xping's own study tooling and
/// precision tests. One tuple from the options, or a manifest of many with one result file each.
/// </summary>
internal static partial class AnalyzeCommand
{
    /// <summary>The single form's dump file of the facts (§7).</summary>
    internal const string FactsFile = "facts.json";

    /// <summary>The single form's dump file of the pairs (§7).</summary>
    internal const string PairsFile = "pairs.json";

    /// <summary>The one signal of <c>--agent</c> (Spec 027 §5.4, Spec 019 §7).</summary>
    internal static PolicySignal AgentFlag { get; } = new("agentFlag", "Marked as agent-authored by the caller.");

    public static Command Create(CliContext context)
    {
        // Not Required: the manifest form names them per tuple. The validator below asks for them.
        var baseRev = new Option<string>("--base")
        {
            Description = "The base revision: any commit git resolves locally.",
        };
        var headRev = new Option<string>("--head")
        {
            Description = "The head revision: any commit git resolves locally.",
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
            Description = "Write the report to this file instead of standard output. With --manifest: the directory for the results.",
        };
        var manifest = new Option<string>("--manifest")
        {
            Description = "Analyze every tuple of this JSON Lines manifest, one result file each in --output.",
        };
        var facts = new Option<string>("--facts")
        {
            Description = "Also write the facts and the test pairs the engine saw into this directory.",
        };
        var skipExisting = new Option<bool>("--skip-existing")
        {
            Description = "With --manifest: don't run a tuple that already has a complete, non-error result.",
        };

        var command = new Command("analyze", "Analyze changes between two commits, without a CI provider.")
        {
            baseRev, headRev, repo, agent, format, output, manifest, facts, skipExisting,
        };
        command.Hidden = true;

        Option[] singleOnly = [repo, baseRev, headRev, agent, format];
        command.Validators.Add(result =>
        {
            bool Given(Option option) => result.GetResult(option) is { Implicit: false };

            if (Given(manifest))
            {
                string[] clash = [.. singleOnly.Where(Given).Select(option => option.Name)];
                if (clash.Length > 0)
                    result.AddError($"--manifest can't be used with {string.Join(", ", clash)}: each tuple of the manifest gives its own.");
                if (!Given(output))
                    result.AddError("--manifest needs --output <dir>, the directory for the results.");
            }
            else
            {
                foreach (Option required in new Option[] { baseRev, headRev }.Where(option => !Given(option)))
                    result.AddError($"Option '{required.Name}' is required.");
                if (Given(skipExisting))
                    result.AddError("--skip-existing needs --manifest.");
            }

            if (Clash(context.Workspace.CurrentDirectory, result.GetValue(output), result.GetValue(facts), Given(manifest)) is { } message)
                result.AddError(message);
        });

        command.SetAction((parseResult, cancellationToken) =>
        {
            if (parseResult.GetValue(manifest) is { } manifestPath)
            {
                return Task.FromResult(RunManifest(
                    context,
                    manifestPath,
                    parseResult.GetRequiredValue(output),
                    parseResult.GetValue(facts),
                    parseResult.GetValue(skipExisting),
                    cancellationToken));
            }

            return RunSingleAsync(
                context,
                new SingleTuple(parseResult.GetValue(repo), parseResult.GetRequiredValue(baseRev), parseResult.GetRequiredValue(headRev), parseResult.GetValue(agent)),
                parseResult.GetValue(format),
                parseResult.GetValue(output),
                parseResult.GetValue(facts),
                cancellationToken);
        });
        return command;
    }

    /// <summary>
    /// §3: dump and result names never meet. Compared after resolving, ignoring case, as macOS and
    /// Windows file systems do.
    /// </summary>
    internal static string? Clash(string currentDirectory, string? output, string? facts, bool manifestForm)
    {
        if (output is null || facts is null)
            return null;

        string? outputPath = FullPath(output, currentDirectory);
        string? factsPath = FullPath(facts, currentDirectory);
        if (outputPath is null || factsPath is null)
            return null;

        if (manifestForm)
        {
            return SamePath(outputPath, factsPath)
                ? "--facts must not be the --output directory: dump and result files would share one directory."
                : null;
        }

        return SamePath(outputPath, Path.Combine(factsPath, FactsFile)) || SamePath(outputPath, Path.Combine(factsPath, PairsFile))
            ? $"--output must not be {FactsFile} or {PairsFile} in the --facts directory."
            : null;

        static bool SamePath(string left, string right) => string.Equals(
            Path.TrimEndingDirectorySeparator(left), Path.TrimEndingDirectorySeparator(right), StringComparison.OrdinalIgnoreCase);
    }

    private static string? FullPath(string path, string currentDirectory)
    {
        try
        {
            return Path.GetFullPath(path, currentDirectory);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // The command reports it when it resolves the path: XPD045 for the manifest, XPD046 for an output.
            return null;
        }
    }

    /// <summary>§8: an output path that isn't valid can't be written either, so it is XPD046.</summary>
    private static Diagnostic? ResolveOutput(string argument, string currentDirectory, out string fullPath)
    {
        try
        {
            fullPath = Path.GetFullPath(argument, currentDirectory);
            return null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            fullPath = string.Empty;
            return Unwritable(argument, ex);
        }
    }

    private static async Task<int> RunSingleAsync(
        CliContext context, SingleTuple single, ReportFormat format, string? outputPath, string? factsPath, CancellationToken cancellationToken)
    {
        // §5.4: the single form adds startup, from process start, as Spec 038 §4.1 times it.
        DateTimeOffset startedAt = ProcessStart() ?? context.Time.GetUtcNow();
        long started = context.Time.GetTimestamp();
        StageTiming startup = new("startup", Math.Max(0, (long)(context.Time.GetUtcNow() - startedAt).TotalMilliseconds));

        string cwd = context.Workspace.CurrentDirectory;
        TupleInput tuple = new(
            single.Repo is null ? "The current directory" : $"--repo '{single.Repo}'",
            Path.GetFullPath(single.Repo ?? ".", cwd),
            single.Base,
            single.Head,
            single.Agent,
            Title: null,
            Description: null);
        TupleRun run = AnalyzeTuple(context, tuple, startedAt, started, startup, cancellationToken);

        // §7: the dump before the report. An internal error still writes it (§7.1), then exits 70.
        if (factsPath is not null)
        {
            Diagnostic? unwritable = ResolveOutput(factsPath, cwd, out string directory);
            if (unwritable is null)
            {
                string factsFile = Path.Combine(directory, FactsFile), pairsFile = Path.Combine(directory, PairsFile);
                if (run.Diff is { } diff)
                {
                    unwritable = CreateDirectory(directory) ?? WriteDump(diff, factsFile, pairsFile, cancellationToken);
                }
                else
                {
                    // §7.1: no dump for a tuple that failed before the analysis; an older one would mislead.
                    TryDelete(factsFile);
                    TryDelete(pairsFile);
                }
            }

            if (unwritable is not null)
            {
                WriteBatchDiagnostics(context, [unwritable]);
                if (run.Failure is null)
                    return ExitCodes.InputError;
            }
        }

        if (run.Failure is { } failure)
        {
            try
            {
                await ReportAsync(context, format, outputPath, run.Result, cancellationToken, writeProblems: false).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // Any failure to report must not replace the bug that got here.
            catch (Exception)
#pragma warning restore CA1031
            {
                // XpingApp reports the original exception below.
            }

            // XpingApp reports it as exit 70, with the stack trace under --verbose (§6.3).
            failure.Throw();
        }

        return await ReportAsync(context, format, outputPath, run.Result, cancellationToken).ConfigureAwait(false);
    }

    // Synchronous: one tuple at a time (§10), and git and Roslyn block anyway.
    private static int RunManifest(
        CliContext context, string manifestArgument, string outputArgument, string? factsArgument, bool skipExisting, CancellationToken cancellationToken)
    {
        string cwd = context.Workspace.CurrentDirectory;
        (IReadOnlyList<BatchTuple> tuples, IReadOnlyList<Diagnostic> problems) = FullPath(manifestArgument, cwd) is { } manifestPath
            ? BatchManifest.Read(manifestPath, manifestArgument)
            : ([], [DiagnosticCodes.Create(DiagnosticCodes.BatchManifestInvalid, "The manifest path is not a valid path.", manifestArgument, null)]);
        if (problems.Count > 0)
        {
            WriteBatchDiagnostics(context, problems);
            return ExitCodes.InputError;
        }

        string? factsDirectory = null;
        Diagnostic? unwritable = ResolveOutput(outputArgument, cwd, out string outputDirectory)
            ?? (factsArgument is null ? null : ResolveOutput(factsArgument, cwd, out factsDirectory))
            ?? CreateDirectory(outputDirectory)
            ?? (factsDirectory is null ? null : CreateDirectory(factsDirectory));
        if (unwritable is not null)
        {
            WriteBatchDiagnostics(context, [unwritable]);
            return ExitCodes.InputError;
        }

        int pass = 0, warn = 0, block = 0, error = 0, skipped = 0;
        bool internalError = false;
        foreach (BatchTuple tuple in tuples)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string resultPath = Path.Combine(outputDirectory, tuple.Id + ".json");
            (string Facts, string Pairs)? dump = factsDirectory is null
                ? null
                : (Path.Combine(factsDirectory, tuple.Id + ".facts.json"), Path.Combine(factsDirectory, tuple.Id + ".pairs.json"));

            if (skipExisting && IsComplete(resultPath, dump))
            {
                context.Output.WriteLine($"{tuple.Id} skipped");
                skipped++;
                continue;
            }

            TupleInput input = new(
                $"The repo '{tuple.RepoAsWritten}'", tuple.Repo, tuple.Base, tuple.Head, tuple.Agent, tuple.Title, tuple.Description);
            TupleRun run = AnalyzeTuple(context, input, context.Time.GetUtcNow(), context.Time.GetTimestamp(), startup: null, cancellationToken);
            if (run.Failure is { } failure)
            {
                internalError = true;
                LogTupleFailed(context.Log, tuple.Id, Redaction.Scrub(failure.SourceException.ToString()));
            }

            // §6.2: the dump first, the result last, so a result file means every file of the tuple is there.
            if (dump is { } files)
            {
                if (run.Diff is { } diff)
                {
                    unwritable = WriteDump(diff, files.Facts, files.Pairs, cancellationToken);
                }
                else
                {
                    // §7.1: a tuple that failed before the analysis has no dump; an older one would mislead.
                    TryDelete(files.Facts);
                    TryDelete(files.Pairs);
                }
            }

            unwritable ??= WriteAtomically(resultPath, ResultBytes(run.Result), cancellationToken);
            if (unwritable is not null)
            {
                // §8: the run stops at the first file it can't write, and that wins over 70.
                WriteBatchDiagnostics(context, [unwritable]);
                return ExitCodes.InputError;
            }

            context.Output.WriteLine($"{tuple.Id} {OutcomeName(run.Result.Outcome)} {run.Result.Findings.Count} findings");
            switch (run.Result.Outcome)
            {
                case CheckOutcome.Pass: pass++; break;
                case CheckOutcome.Warn: warn++; break;
                case CheckOutcome.Block: block++; break;
                default: error++; break;
            }
        }

        context.Output.WriteLine($"{tuples.Count} tuples: {pass} pass, {warn} warn, {block} block, {error} error, {skipped} skipped");
        return internalError ? ExitCodes.InternalError : ExitCodes.Success;
    }

    /// <summary>
    /// One tuple through §5.1–§5.4 to its result. An input error (§6.3) is an error result; an
    /// internal error is an error result with <see cref="TupleRun.Failure"/> set. Cancellation throws.
    /// </summary>
    private static TupleRun AnalyzeTuple(
        CliContext context, TupleInput tuple, DateTimeOffset startedAt, long started, StageTiming? startup, CancellationToken cancellationToken)
    {
        List<StageTiming> stages = startup is null ? [] : [startup];
        string? root = null;
        DiffAnalysis? analyzed = null;
        try
        {
            GitRunner git = new();
            long repoStarted = context.Time.GetTimestamp();
            root = ResolveRepo(git, tuple.Repo, cancellationToken);
            if (root is null)
            {
                stages.Add(Stage("git", repoStarted));
                Diagnostic missing = DiagnosticCodes.Create(
                    DiagnosticCodes.WorkspaceUnavailable,
                    $"{tuple.Named} is not a git repository, or doesn't exist. Pass the path of a clone.");
                return Error(ExitCodes.InputError, [missing]);
            }

            // §5.1: older git would fill a partial clone from its remote, against the no-outbound-calls rule.
            if (IsPartialClone(git, root, cancellationToken))
            {
                stages.Add(Stage("git", repoStarted));
                Diagnostic partial = DiagnosticCodes.Create(
                    DiagnosticCodes.PartialCloneRefused,
                    $"{tuple.Named} is a partial clone: git could fetch its missing objects from the remote. Analyze a full clone.");
                return Error(ExitCodes.InputError, [partial]);
            }

            TimeSpan repoTime = context.Time.GetElapsedTime(repoStarted);

            // §5.2: Commits mode, never a fetch.
            ChangeRequest change = new(
                root, ChangeMode.Commits, ExplicitBase: tuple.Base, DiffBaseSha: null, DiffBaseRef: null, Head: tuple.Head,
                ProviderCommitSha: null, PullRequestHeadSha: null, DiffExpected: true, ProviderMergeCommitPossible: false, AllowFetch: false);
            DiffPipeline pipeline = new(new GitChangeSource(git), context.Analyzers.Analyzers, context.Analyzers.Readers, context.Time);

            DiffAnalysis diff;
            try
            {
                diff = pipeline.Analyze(new DiffRequest(root, change, tuple.Title, tuple.Description), cancellationToken)
                    ?? throw new InvalidOperationException("A batch request with a base gave no range.");
            }
            catch (DiffInputException ex)
            {
                stages.Add(Stage("git", repoStarted));
                return Error(ExitCodes.InputError, ex.Diagnostics);
            }

            // §5.4: the repository check counts as git time.
            diff = diff with
            {
                Stages = [.. diff.Stages.Select(stage => stage.Name == "git" ? stage with { DurationMs = stage.DurationMs + (long)repoTime.TotalMilliseconds } : stage)],
            };
            // Spec 033 §4.5: after matching, inside the analysis stage.
            PreparedSearch fingerprints = FingerprintSearches.Create(diff, git, root, context.Analyzers.MarkerReaders, context.Time, cancellationToken);
            diff = FingerprintSearches.WithPrefetchTime(diff, fingerprints);
            analyzed = diff;

            AuthorshipVerdict authorship = tuple.Agent
                ? new AuthorshipVerdict(Authorship.Agent, [AgentFlag])
                : AuthorshipVerdict.Unknown; // TODO(spec 050): git-only detection over the range's commits.
            Evaluation evaluation = CheckEvaluation.Evaluate(
                diff, sides: null, results: null, baselines: null, fingerprints.Search, authorship, context.Time, cancellationToken);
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
            return new TupleRun(result, diff, null);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // §6.3: the type and the scrubbed message; the stack trace goes to the verbose log.
            Diagnostic internalError = DiagnosticCodes.Create(
                DiagnosticCodes.InternalError, $"{ex.GetType().FullName}: {ex.Message}");
            // §7.1: a bug after step 1 keeps the facts it built; the dump is what helps debug it.
            return Error(ExitCodes.InternalError, [internalError]) with { Diff = analyzed, Failure = ExceptionDispatchInfo.Capture(ex) };
        }

        TupleRun Error(int exitCode, IReadOnlyList<Diagnostic> diagnostics) => new(
            CheckResults.Error(
                exitCode, CheckMode.Batch, CheckInputs.Empty, diagnostics, Timing(), ProducerInfo.Xping(XpingApp.InformationalVersion), Scrubber(context, root)),
            null,
            null);

        StageTiming Stage(string name, long since) => new(name, (long)context.Time.GetElapsedTime(since).TotalMilliseconds);

        CheckTiming Timing() => new(
            startedAt.ToUniversalTime(),
            (startup?.DurationMs ?? 0) + (long)context.Time.GetElapsedTime(started).TotalMilliseconds,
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

    /// <summary>
    /// §5.1: <c>extensions.partialClone</c> set, or any <c>remote.&lt;name&gt;.promisor</c> true. A
    /// config git can't read counts as partial: the refusal is the safe side of the hard rule.
    /// </summary>
    internal static bool IsPartialClone(GitRunner git, string root, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(git);

        // git config exits 1 when nothing matches.
        GitResult partial = git.Run(root, ["config", "--get", "extensions.partialClone"], cancellationToken);
        if (partial.ExitCode != 1)
            return true;

        GitResult promisor = git.Run(root, ["config", "--type=bool", "--get-regexp", @"^remote\..*\.promisor$"], cancellationToken);
        if (promisor.ExitCode == 1)
            return false;
        return !promisor.Succeeded
            || promisor.OutputText.Split('\n').Any(line => line.TrimEnd('\r').EndsWith(" true", StringComparison.Ordinal));
    }

    /// <summary>§6.2: a result that exists, reads, isn't an error, and has its dump when one is asked for.</summary>
    private static bool IsComplete(string resultPath, (string Facts, string Pairs)? dump)
    {
        if (!File.Exists(resultPath))
            return false;
        if (dump is { } files && !(File.Exists(files.Facts) && File.Exists(files.Pairs)))
            return false;

        try
        {
            using FileStream stream = File.OpenRead(resultPath);
            (CheckResult? result, _) = CheckResultReader.Read(stream);
            return result is not null && result.Outcome != CheckOutcome.Error;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static Diagnostic? WriteDump(DiffAnalysis diff, string factsPath, string pairsPath, CancellationToken cancellationToken)
    {
        byte[] facts = Encoding.UTF8.GetBytes(FactsJson.Write(diff.Facts));
        using MemoryStream pairs = new();
        MatchJson.Write(diff.Match, diff.TestChanges, pairs);
        return WriteAtomically(factsPath, facts, cancellationToken)
            ?? WriteAtomically(pairsPath, pairs.ToArray(), cancellationToken);
    }

    private static byte[] ResultBytes(CheckResult result)
    {
        using MemoryStream stream = new();
        CheckResultJson.Write(result, stream);
        return stream.ToArray();
    }

    /// <summary>
    /// §6.2: to <c>&lt;path&gt;.&lt;pid&gt;.tmp</c>, then renamed over the target, so a file that
    /// exists is complete. The temp file never outlives a failure or a cancellation.
    /// </summary>
    internal static Diagnostic? WriteAtomically(string path, byte[] content, CancellationToken cancellationToken)
    {
        string temp = $"{path}.{Environment.ProcessId}.tmp";
        bool moved = false;
        try
        {
            File.WriteAllBytes(temp, content);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temp, path, overwrite: true);
            moved = true;
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return Unwritable(path, ex);
        }
        finally
        {
            if (!moved)
                TryDelete(temp);
        }
    }

    private static Diagnostic? CreateDirectory(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return Unwritable(path, ex);
        }
    }

    private static Diagnostic Unwritable(string path, Exception ex)
    {
        MessageScrubber scrubber = new(null, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Redaction.Snapshot());
        return DiagnosticCodes.Create(DiagnosticCodes.OutputUnwritable, scrubber.ScrubMessage($"cannot write {path}: {ex.Message}"));
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover file is ignored by later runs (§6.2); it must not hide what failed.
        }
    }

    /// <summary>§8: batch-level diagnostics belong to no tuple, so they go to stderr as text.</summary>
    private static void WriteBatchDiagnostics(CliContext context, IEnumerable<Diagnostic> diagnostics)
    {
        foreach (Diagnostic diagnostic in diagnostics)
            context.Error.WriteLine($"{diagnostic.Code} {RepoConfig.Format(diagnostic)}");
    }

    private static string OutcomeName(CheckOutcome outcome) => outcome switch
    {
        CheckOutcome.Pass => "pass",
        CheckOutcome.Warn => "warn",
        CheckOutcome.Block => "block",
        _ => "error",
    };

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

    [LoggerMessage(Level = LogLevel.Information, Message = "analyze: tuple {Id} failed with an internal error: {Detail}")]
    private static partial void LogTupleFailed(ILogger logger, string id, string detail);

    /// <summary>One (repo, base, head) of the single form.</summary>
    /// <param name="Repo">The repository as given; null: the current directory.</param>
    /// <param name="Base">The base revision as given.</param>
    /// <param name="Head">The head revision as given.</param>
    /// <param name="Agent">Whether <c>--agent</c> was given.</param>
    private sealed record SingleTuple(string? Repo, string Base, string Head, bool Agent);

    /// <summary>One tuple, from either form.</summary>
    /// <param name="Named">How XPD017 and XPD047 name the repo: as the tuple wrote it, never resolved (§5.1).</param>
    /// <param name="Repo">The repository's absolute path, not yet resolved to its root.</param>
    /// <param name="Base">The base revision as given.</param>
    /// <param name="Head">The head revision as given.</param>
    /// <param name="Agent">Whether the change is marked as agent-authored.</param>
    /// <param name="Title">The pull request's title, if any.</param>
    /// <param name="Description">The pull request's description, if any.</param>
    private sealed record TupleInput(string Named, string Repo, string Base, string Head, bool Agent, string? Title, string? Description);

    /// <summary>A tuple's result, what the pipeline saw, and the bug that ended it if one did.</summary>
    /// <param name="Result">The check result: a normal one, or an error result (§6.3).</param>
    /// <param name="Diff">The pipeline's analysis; null when the tuple failed before it, kept when a bug came after it.</param>
    /// <param name="Failure">The internal error, for the single form to rethrow and the manifest form to log.</param>
    private sealed record TupleRun(CheckResult Result, DiffAnalysis? Diff, ExceptionDispatchInfo? Failure);
}
