// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Microsoft.Extensions.Logging;
using Xping.Cli.Analysis;
using Xping.Cli.Commands;
using Xping.Cli.Hosting;
using Xping.Core;
using Xping.Core.Changes;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Git;
using Xping.Core.Policy;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Core.Runs;
using Xping.Evidence;
using Xping.Evidence.Results;
using Xping.Providers;
using Xping.Session.Identity;
using Xping.Session.Models.Environments;

namespace Xping.Cli.Check;

/// <summary>
/// <c>xping check</c> in CI (Spec 038 §4–§7): one run from the provider to the <c>--format</c>
/// report. Composes Spec 027's <see cref="DiffPipeline"/> and <see cref="CheckEvaluation"/>, so
/// <c>check</c> and <c>analyze</c> run the same code.
/// </summary>
/// <remarks>
/// TODO(spec 038 phase 3): provider lookups and capability notes (§4.2, §5.2), history (§4.5), posting (§4.8), and the
/// exception containment of those stages (§6.2).
/// </remarks>
internal sealed partial class CheckPipeline
{
    private const string NoBaseMessage =
        "No CI provider was detected, so nothing names the base of the change. Pass `--base <ref>`, or `--local` on a developer machine.";

    private readonly CliContext _cli;
    private readonly GitRunner _gitRunner;
    private readonly GitChangeSource _git;
    private readonly DiffPipeline _diff;
    private readonly ResultReader _results;
    private readonly IReadOnlySet<string> _languages;
    private readonly TimeProvider _time;
    private readonly DateTimeOffset _processStart;

    /// <param name="cli">Where to write, the workspace, the provider, the analyzers and the clock.</param>
    /// <param name="gitRunner">Runs git: the XPD011 listing, the head commit and the fingerprint search.</param>
    /// <param name="processStart">When the process started: <c>timing.startedAt</c> and the end of <c>startup</c> (§4.1).</param>
    public CheckPipeline(CliContext cli, GitRunner gitRunner, DateTimeOffset processStart)
    {
        ArgumentNullException.ThrowIfNull(cli);
        ArgumentNullException.ThrowIfNull(gitRunner);
        _cli = cli;
        _gitRunner = gitRunner;
        _git = new GitChangeSource(gitRunner);
        _diff = new DiffPipeline(_git, cli.Analyzers.Analyzers, cli.Analyzers.Readers, cli.Time);
        _results = cli.Results.Reader();

        // As DiffPipeline classifies: a run without a diff lists the scan's test files the same way.
        _languages = cli.Analyzers.Analyzers.SelectMany(analyzer => analyzer.Languages).ToHashSet(StringComparer.Ordinal);
        _time = cli.Time;
        _processStart = processStart;
    }

    /// <summary>Runs the check and reports it (§4–§6).</summary>
    /// <param name="options">The command's options.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    /// <returns>The exit code (§6.3).</returns>
    /// <exception cref="OperationCanceledException">Cancelled.</exception>
    /// <remarks>
    /// An internal error (§6.2) is reported as an error result with XPD018, then rethrown, so
    /// <see cref="XpingApp"/> writes its stderr line and exits 70 as for any command. When that
    /// result's <c>--format</c> output can't be written, XPD018 and XPD046 go to stderr here and
    /// the exit is 2 (§6.3 rule 3).
    /// </remarks>
    public async Task<int> RunAsync(CheckOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        StageClock clock = new(_time, _processStart);
        Run run = new(options, clock);

        // §4.2 step 1, first: the job's tokens are known to redaction before anything is written.
        // TODO(spec 038 phase 3): ReadContext errors as XPD018, the lookups and the capability notes.
        ProviderResolution providers = clock.Run(CheckStages.Provider, () => _cli.Providers.Resolve(options.Provider));
        RepoConfig.WriteDiagnostics(_cli, providers.Diagnostics);
        run.Own.AddRange(providers.Diagnostics);
        if (providers.IsAmbiguous)
            return await ReportErrorAsync(run, ExitCodes.InputError, [], cancellationToken).ConfigureAwait(false);

        run.Context = providers.Context;
        run.Inputs = FromContext(providers.Context);

        try
        {
            return await CheckAsync(run, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && !run.Reporting)
        {
            // §6.2: type and message, scrubbed by the builder; the stack trace goes to the verbose log
            // through XpingApp. Every diagnostic so far is kept beside it.
            Diagnostic internalError = DiagnosticCodes.Create(DiagnosticCodes.InternalError, $"{ex.GetType().FullName}: {ex.Message}");
            try
            {
                ReportOutcome outcome = await ReportErrorAsync(
                        run, ExitCodes.InternalError, [.. run.Evaluation?.Diagnostics ?? run.Diff?.Diagnostics ?? [], internalError], writeStderr: false, cancellationToken)
                    .ConfigureAwait(false);

                // §6.3 rule 3: XPD046 wins over 70. XPD018 is already on stderr; the stack trace
                // goes to the verbose log, as XpingApp would have written it.
                if (outcome.Unwritten)
                {
                    LogInternalError(_cli.Log, Redaction.Scrub(ex.ToString()));
                    return ExitCodes.InputError;
                }
            }
#pragma warning disable CA1031 // Any failure to report (a closed pipe, a refused model) must not replace the bug that got here.
            catch (Exception)
#pragma warning restore CA1031
            {
                // The original exception is rethrown below; stderr and --verbose describe it, not this.
            }

            throw;
        }
    }

    private async Task<int> CheckAsync(Run run, CancellationToken cancellationToken)
    {
        CheckOptions options = run.Options;
        StageClock clock = run.Clock;

        // §4.3: git rev-parse --show-toplevel from the current directory; outside a repo, XPD017.
        string? root;
        try
        {
            root = clock.Run(CheckStages.Git, _cli.Workspace.FindRepoRoot);
        }
        catch (WorkspaceException ex)
        {
            return await ReportErrorAsync(
                    run, ExitCodes.InputError, [DiagnosticCodes.Create(DiagnosticCodes.WorkspaceUnavailable, $"cannot locate the git repository: {ex.Message}")], cancellationToken)
                .ConfigureAwait(false);
        }

        if (root is null)
        {
            Diagnostic notARepo = DiagnosticCodes.Create(
                DiagnosticCodes.WorkspaceUnavailable, "The current directory is not in a git repository. Run `xping check` inside the clone.");
            return await ReportErrorAsync(run, ExitCodes.InputError, [notARepo], cancellationToken).ConfigureAwait(false);
        }

        run.Root = root;
        ProviderContext? context = run.Context;

        // §3: without a context nothing else names a base, and a check without one would look clean.
        if (context is null && string.IsNullOrEmpty(options.Base))
        {
            return await ReportErrorAsync(
                    run, ExitCodes.InputError, [DiagnosticCodes.Create(DiagnosticCodes.DiffBaseNotFound, NoBaseMessage)], cancellationToken)
                .ConfigureAwait(false);
        }

        bool allowFetch = context is not null;
        bool diffExpected = context is null or { Event: RunEvent.PullRequest or RunEvent.MergeQueue };
        ChangeRequest change = new(
            root,
            ChangeMode.Commits,
            ExplicitBase: string.IsNullOrEmpty(options.Base) ? null : options.Base,
            DiffBaseSha: context?.DiffBase?.Sha,
            DiffBaseRef: context?.DiffBase?.Ref,
            Head: null,
            ProviderCommitSha: context?.CommitSha,
            PullRequestHeadSha: context?.PullRequest?.HeadSha,
            DiffExpected: diffExpected,
            // Spec 011 §4.2: a PR, or a merge train with one PR. A GitHub merge group has no PullRequest.
            ProviderMergeCommitPossible: context is { Event: RunEvent.PullRequest } or { Event: RunEvent.MergeQueue, PullRequest: not null },
            AllowFetch: allowFetch);

        // §7.2: Analyze reports its own git and analysis; a throw or a null is timed as git.
        DiffAnalysis? diff;
        long analyzeStarted = clock.Start(CheckStages.Git);
        try
        {
            diff = _diff.Analyze(
                new DiffRequest(root, change, context?.PullRequest?.Title, context?.PullRequest?.Description), cancellationToken);
        }
        catch (DiffInputException ex)
        {
            clock.AddSince(CheckStages.Git, analyzeStarted);
            return await ReportErrorAsync(run, ExitCodes.InputError, ex.Diagnostics, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            clock.AddSince(CheckStages.Git, analyzeStarted);
            throw;
        }

        if (diff is null)
            clock.AddSince(CheckStages.Git, analyzeStarted);
        else
            foreach (StageTiming stage in diff.Stages)
                clock.Add(stage);
        run.Diff = diff;

        string? headSha = diff?.Changes.Range.HeadSha ?? clock.Run(CheckStages.Git, () => ResolveHead(root, cancellationToken));
        if (headSha is null)
        {
            Diagnostic noHead = DiagnosticCodes.Create(DiagnosticCodes.DiffBaseNotFound, "HEAD is not a commit: there is nothing to check.");
            return await ReportErrorAsync(run, ExitCodes.InputError, [noHead], cancellationToken).ConfigureAwait(false);
        }

        if (diff is not null)
        {
            run.Inputs = run.Inputs with
            {
                Base = new BaseInput(
                    diff.Changes.Range.MergeBaseSha,
                    change.ExplicitBase ?? context?.PullRequest?.BaseBranch ?? context?.DiffBase?.Ref),
                Changes = new ChangeCounts(diff.Changes.Files.Count, diff.Changes.Files.Count(file => file.Role == FileRole.Test)),
            };
        }

        run.Inputs = run.Inputs with { Head = new HeadInput(headSha, context?.Branch) };

        // §4.3: config comes from commits, so the nested files are listed from the head commit.
        run.Own.AddRange(clock.Run(CheckStages.Git, () => IgnoredConfigs(root, headSha, allowFetch, cancellationToken)));

        // §4.3, no diff: the head commit's file is the only side.
        ConfigSides? single = null;
        if (diff is null)
        {
            (XpingConfig? config, IReadOnlyList<Diagnostic> configDiagnostics) = clock.Run(
                CheckStages.Git, () => ReadHeadConfig(root, headSha, allowFetch, cancellationToken));
            if (config is null)
                return await ReportErrorAsync(run, ExitCodes.InputError, configDiagnostics, cancellationToken).ConfigureAwait(false);
            run.Own.AddRange(configDiagnostics);
            single = ConfigSides.Single(config);
        }

        // Spec 033 §4.5: after matching, in analysis. Without a diff XP006 and XP007 skip (XPD029).
        IFingerprintSearch? fingerprints = diff is null
            ? null
            : clock.Run(
                CheckStages.Analysis,
                () => FingerprintSearches.Create(
                    diff, _gitRunner, root, _cli.Analyzers.MarkerReaders, _time, noLazyFetch: !allowFetch, cancellationToken)).Search;

        // §4.4: an import error is exit 2 with every diagnostic, the listing's included (FU-001-0003).
        ConfigSides sides = diff?.Sides ?? single!;
        ClassificationOptions classification = diff?.Classification ?? new ClassificationOptions(sides.Analysis, _languages);
        (TestRun? results, bool importFailed) = await ReadResultsAsync(run, root, sides, classification, cancellationToken).ConfigureAwait(false);
        if (importFailed)
            return await ReportErrorAsync(run, ExitCodes.InputError, diff?.Diagnostics ?? [], cancellationToken).ConfigureAwait(false);

        // TODO(spec 038 phase 3): history baselines (§4.5).
        // TODO(spec 050): authorship from the change set's commits and the context (§4.6).
        long evaluationStarted = clock.Start(CheckStages.Rules);
        Evaluation evaluation;
        try
        {
            evaluation = CheckEvaluation.Evaluate(
                diff, single, results, baselines: null, fingerprints, AuthorshipVerdict.Unknown, _time, cancellationToken);
        }
        catch
        {
            clock.AddSince(CheckStages.Rules, evaluationStarted);
            throw;
        }

        // §4.7: once evaluated, its diagnostics (they start with the diff's) stand for the diff's,
        // also in an internal-error result from a later stage.
        run.Evaluation = evaluation;

        // The diff's stages are already in: only rules and policy, so nothing counts twice.
        foreach (StageTiming stage in evaluation.Stages.Where(stage => stage.Name is CheckStages.Rules or CheckStages.Policy))
            clock.Add(stage);

        MessageScrubber scrubber = Scrubber(root);
        CheckResult result = CheckResults.Build(
            CheckMode.Ci,
            run.Inputs,
            evaluation.Policy.Summary,
            evaluation.Policy.Findings,
            [.. run.Own, .. evaluation.Diagnostics],
            clock.Timing(),
            ProducerInfo.Xping(XpingApp.InformationalVersion),
            scrubber);
        LogTimes(clock.Stages, evaluation.Runs);

        // TODO(spec 038 phase 3): posting (§4.8) and the log section with --output (§4.9).
        run.Reporting = true;
        return await ResultReporting.ReportAsync(
                _cli, options.Format, options.Output, result, scrubber, writeStderr: true, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// An error result (Spec 007 §7) to the <c>--format</c> reporter: every diagnostic so far, the
    /// inputs as far as known, the stages that ran.
    /// </summary>
    private async Task<int> ReportErrorAsync(
        Run run, int exitCode, IReadOnlyList<Diagnostic> diagnostics, CancellationToken cancellationToken) =>
        (await ReportErrorAsync(run, exitCode, diagnostics, writeStderr: true, cancellationToken).ConfigureAwait(false)).ExitCode;

    private async Task<ReportOutcome> ReportErrorAsync(
        Run run, int exitCode, IReadOnlyList<Diagnostic> diagnostics, bool writeStderr, CancellationToken cancellationToken)
    {
        MessageScrubber scrubber = Scrubber(run.Root);
        CheckResult result = CheckResults.Error(
            exitCode,
            CheckMode.Ci,
            run.Inputs,
            [.. run.Own, .. diagnostics],
            run.Clock.Timing(),
            ProducerInfo.Xping(XpingApp.InformationalVersion),
            scrubber);
        LogTimes(run.Clock.Stages, []);

        // §4.9: every diagnostic reaches stderr before the reporter. After an internal error only
        // XPD018 is held back: XpingApp prints its own line for it on the rethrow (Spec 007 §7).
        if (!writeStderr)
        {
            RepoConfig.WriteDiagnostics(
                _cli,
                [.. result.Diagnostics.Where(diagnostic =>
                    diagnostic.Code != DiagnosticCodes.InternalError && !_cli.Printed.Contains(diagnostic, scrubber))]);
        }

        // TODO(spec 038 phase 3): posting runs for an error result too, when there is a context (§4.8).
        run.Reporting = true;
        ReportOutcome outcome = await ResultReporting.ReportWithProblemsAsync(
                _cli, run.Options.Format, run.Options.Output, result, scrubber, writeStderr, cancellationToken)
            .ConfigureAwait(false);

        // §6.3 rule 3: with the report unwritten there is no rethrow, so XPD018 is printed here,
        // then XPD046.
        if (!writeStderr && outcome.Unwritten)
        {
            ResultReporting.WriteUnprinted(_cli, result, scrubber);
            RepoConfig.WriteDiagnostics(_cli, outcome.Problems);
        }

        return outcome;
    }

    /// <summary>
    /// §4.4: list, scan when JUnit or TRX is listed, import, assemble. Every diagnostic goes to
    /// <see cref="Run.Own"/> as it is found, so an exception later still reports the listing's.
    /// </summary>
    /// <returns>The run, null without sessions; and whether an error makes the exit 2.</returns>
    private async Task<(TestRun? Results, bool Failed)> ReadResultsAsync(
        Run run, string root, ConfigSides sides, ClassificationOptions classification, CancellationToken cancellationToken)
    {
        StageClock clock = run.Clock;
        ProviderContext? context = run.Context;
        ResultPatterns patterns = ConfigPrecedence.Results(run.Options.Results, sides.Results, root, _cli.Workspace.CurrentDirectory);
        ResultListing listing = await clock.RunAsync(
                CheckStages.Import,
                () => _results.ListAsync(patterns, _cli.Workspace.CurrentDirectory, explicitStore: null, cancellationToken))
            .ConfigureAwait(false);
        run.Own.AddRange(listing.Diagnostics);

        // Spec 012 §9.1: only JUnit and TRX carry no fingerprints. After a listing error the exit is
        // 2 whatever the keys are, so the scan is skipped; the import still runs for its diagnostics.
        FingerprintLookup? lookup = null;
        if (listing.HasJUnitOrTrx && !listing.Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            lookup = clock.Run(CheckStages.Analysis, () => ScanIdentities(run, root, classification, cancellationToken));

        ImportContext import = new(
            context is null ? null : ProviderStamping.Run(context),
            ProviderStamping.Environment(context, HostFacts.Current, envOverride: null),
            root,
            _time,
            lookup,
            run.Options.Env);
        ResultRead read = await clock.RunAsync(CheckStages.Import, () => _results.ImportAsync(listing, import, cancellationToken))
            .ConfigureAwait(false);

        // ResultRead.Diagnostics start with the listing's, already added.
        run.Own.AddRange(read.Diagnostics.Skip(listing.Diagnostics.Count));
        run.Inputs = run.Inputs with { Results = [.. read.Files.Select(ResultInput).OrderBy(file => file.Path, StringComparer.Ordinal)] };
        if (read.HasErrors)
            return (null, true);

        // "Results: none." (Spec 034 §6.1): rules that need results skip with XPD029.
        if (read.Inputs.Count == 0)
            return (null, false);

        RunAssembly assembly = clock.Run(CheckStages.Import, () => RunAssembler.Assemble(read.Inputs));
        run.Own.AddRange(assembly.Diagnostics);
        return (assembly.Run, false);
    }

    // Spec 012 §9: every test file of the working tree, each scanner over its languages. A throw is a
    // bug (§6.2); the expected problems are XPD027.
    private FingerprintLookup ScanIdentities(Run run, string root, ClassificationOptions classification, CancellationToken cancellationToken)
    {
        IReadOnlyList<IIdentityScanner> scanners = _cli.Results.Scanners;
        HashSet<string> languages = new(scanners.SelectMany(scanner => scanner.Languages), StringComparer.Ordinal);
        TestFileListing files = TestFiles.List(_gitRunner, root, classification, languages, cancellationToken);

        List<IdentityScanEntry> entries = [];
        List<string> unparsed = [];
        foreach (IIdentityScanner scanner in scanners)
        {
            SourceFile[] own = [.. files.Files.Where(file => scanner.Languages.Contains(FileClassifier.LanguageOf(file.Path), StringComparer.Ordinal))];
            if (own.Length == 0)
                continue;

            IdentityScan scan = scanner.Scan(own, cancellationToken);
            entries.AddRange(scan.Entries);
            unparsed.AddRange(scan.Unparsed);
        }

        if (TestFiles.IncompleteDiagnostic(files.Skipped, unparsed) is { } incomplete)
            run.Own.Add(incomplete);

        return FingerprintLookup.From(entries.Select(entry => (entry.RunName, entry.Entry)));
    }

    // Spec 007 §3.2: repo-relative, or only the file name for a file outside the repository.
    private static ResultFileInput ResultInput(ResultFile file) => new(
        Path.IsPathRooted(file.Path) ? Path.GetFileName(file.Path) : file.Path,
        file.Format switch
        {
            EvidenceFormat.JUnit => ResultFormats.JUnit,
            EvidenceFormat.Trx => ResultFormats.Trx,
            EvidenceFormat.XpingSession => ResultFormats.XpingSession,
            _ => throw new ArgumentOutOfRangeException(nameof(file), file.Format, "No importer reads this format."),
        },
        file.State == Xping.Evidence.Results.ResultFileState.Failed ? Xping.Core.Results.ResultFileState.Failed : Xping.Core.Results.ResultFileState.Imported,
        file.Sessions,
        file.Executions);

    private static CheckInputs FromContext(ProviderContext? context)
    {
        if (context is null)
            return CheckInputs.Empty;

        return new CheckInputs
        {
            Provider = context.Provider,
            Repository = context.Repository,
            Event = context.Event,
            Run = context.RunId is null ? null : new Xping.Core.Results.RunInput(context.RunId, context.RunAttempt),
            PullRequest = context.PullRequest is { } pr ? new PullRequestInput(pr.Number, pr.BaseBranch, pr.HeadBranch) : null,
        };
    }

    // HEAD on a run without a diff; null when HEAD is not a commit (an empty repository).
    private string? ResolveHead(string root, CancellationToken cancellationToken)
    {
        GitResult head = _gitRunner.Run(root, ["rev-parse", "--verify", "--quiet", "--end-of-options", "HEAD^{commit}"], cancellationToken);
        return head.Succeeded && head.FirstLine.Length > 0 ? head.FirstLine : null;
    }

    // Spec 005 §3 over the head commit's tracked paths (§4.3): RepoConfig.TryLoad isn't called.
    private IReadOnlyList<Diagnostic> IgnoredConfigs(string root, string headSha, bool allowFetch, CancellationToken cancellationToken)
    {
        GitResult tree = _gitRunner.Run(
            root,
            ["ls-tree", "-r", "-z", "--name-only", "--full-tree", headSha],
            new GitRunOptions { NoLazyFetch = !allowFetch },
            cancellationToken);
        return tree.Succeeded
            ? ConfigLocation.IgnoredFiles(tree.OutputText.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            : throw new InvalidOperationException($"git ls-tree failed at {headSha}: {tree.Error.Trim()}");
    }

    // §4.3, no diff: invalid (XPD009) or of another major (XPD003) is exit 2; a missing file is the defaults.
    private (XpingConfig? Config, IReadOnlyList<Diagnostic> Diagnostics) ReadHeadConfig(
        string root, string headSha, bool allowFetch, CancellationToken cancellationToken)
    {
        string? text;
        try
        {
            text = _git.ReadFile(root, headSha, ConfigLocation.FileName, allowFetch, cancellationToken);
        }
        catch (ChangeSetException ex)
        {
            return (null, [ex.Diagnostic]);
        }

        if (text is null)
            return (XpingConfig.Default, []);

        ConfigLoadResult loaded = ConfigLoader.Parse(text, ConfigLocation.FileName);
        return loaded.Config is null || loaded.Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            ? (null, loaded.Diagnostics)
            : (loaded.Config, loaded.Diagnostics);
    }

    // §7.2: totals once, at the end, in §7.1's order; then one line per rule (§4.6).
    private void LogTimes(IReadOnlyList<StageTiming> stages, IReadOnlyList<RuleRun> rules)
    {
        if (!_cli.Log.IsEnabled(LogLevel.Information))
            return;

        foreach (StageTiming stage in stages)
            LogStage(_cli.Log, stage.Name, Milliseconds(stage.DurationMs));

        foreach (RuleRun rule in rules)
        {
            string findings = rule.Findings == 1 ? "1 finding" : $"{rule.Findings.ToString(CultureInfo.InvariantCulture)} findings";
            string state = rule.State switch
            {
                RuleRunState.Ran => "ran",
                RuleRunState.Off => "off",
                RuleRunState.Skipped => "skipped",
                _ => "failed",
            };
            LogRule(_cli.Log, rule.RuleId, state, Milliseconds((long)rule.Elapsed.TotalMilliseconds), findings);

            // A rule's exception can quote a file a pull request controls, or a token.
            if (rule.Error is { } error)
                LogRuleError(_cli.Log, rule.RuleId, Redaction.Scrub(error.ToString()));
        }
    }

    // "1 214": a space between thousands, as §7.2 writes it, whatever the culture.
    internal static string Milliseconds(long value) =>
        value.ToString("#,0", new NumberFormatInfo { NumberGroupSeparator = " ", NumberGroupSizes = [3] });

    private MessageScrubber Scrubber(string? root) => new(
        root ?? _cli.Workspace.CurrentDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Redaction.Snapshot());

    [LoggerMessage(Level = LogLevel.Information, Message = "stage {Stage} {Milliseconds} ms")]
    private static partial void LogStage(ILogger logger, string stage, string milliseconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "{RuleId} {State} {Milliseconds} ms, {Findings}")]
    private static partial void LogRule(ILogger logger, string ruleId, string state, string milliseconds, string findings);

    [LoggerMessage(Level = LogLevel.Information, Message = "internal error: {Detail}")]
    private static partial void LogInternalError(ILogger logger, string detail);

    [LoggerMessage(Level = LogLevel.Information, Message = "{RuleId} threw: {Detail}")]
    private static partial void LogRuleError(ILogger logger, string ruleId, string detail);

    /// <summary>What one run has found so far, for an error result at any point.</summary>
    private sealed class Run(CheckOptions options, StageClock clock)
    {
        public CheckOptions Options { get; } = options;

        public StageClock Clock { get; } = clock;

        /// <summary><c>check</c>'s own diagnostics (§4.7): provider, XPD011, the head config without a diff.</summary>
        public List<Diagnostic> Own { get; } = [];

        public ProviderContext? Context { get; set; }

        public CheckInputs Inputs { get; set; } = CheckInputs.Empty;

        public string? Root { get; set; }

        public DiffAnalysis? Diff { get; set; }

        /// <summary>The rules' and policy's outcome; null until <c>CheckEvaluation</c> returns.</summary>
        public Evaluation? Evaluation { get; set; }

        /// <summary>
        /// Set once the result is built: an exception from the <c>--format</c> reporter is XPD018 on
        /// stderr with no result written (§6.2), not another result.
        /// </summary>
        public bool Reporting { get; set; }
    }
}
