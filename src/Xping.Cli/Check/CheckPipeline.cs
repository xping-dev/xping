// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Microsoft.Extensions.Logging;
using Xping.Cli.Analysis;
using Xping.Cli.Commands;
using Xping.Cli.Comments;
using Xping.Cli.History;
using Xping.Cli.Hosting;
using Xping.Cli.Pipeline;
using Xping.Cli.Summary;
using Xping.Core;
using Xping.Core.Changes;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Core.Policy;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Core.Runs;
using Xping.Evidence;
using Xping.Evidence.Results;
using Xping.History.Git;
using Xping.History.Reading;
using Xping.History.Stores;
using Xping.Providers;
using Xping.Providers.Comments;
using Xping.Session.Identity;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;

namespace Xping.Cli.Check;

/// <summary>
/// <c>xping check</c> in CI (Spec 038 §4–§7): one run from the provider to the <c>--format</c>
/// report. Composes Spec 027's <see cref="DiffPipeline"/> and <see cref="CheckEvaluation"/>, so
/// <c>check</c> and <c>analyze</c> run the same code.
/// </summary>
internal sealed partial class CheckPipeline
{
    private const string NoBaseMessage =
        "No CI provider was detected, so nothing names the base of the change. Pass `--base <ref>`, or `--local` on a developer machine.";

    private readonly CliContext _cli;
    private readonly GitRunner _gitRunner;
    private readonly GitChangeSource _git;
    private readonly DiffPipeline _diff;
    private readonly ProviderStage _provider;
    private readonly ResultStage _results;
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
        _provider = new ProviderStage(cli);
        _results = new ResultStage(cli, gitRunner);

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

        // §6.2: an exception in detection, ReadContext or ReadSecrets is XPD018 too, with an error
        // result and no posting, since there is no context yet.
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
                    if (_cli.Log.IsEnabled(LogLevel.Information))
                    {
                        string detail = Redaction.Scrub(ex.ToString());
                        LogInternalError(_cli.Log, detail);
                    }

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
        bool local = options.Local;

        // Spec 039 §4.1: no provider stage locally, in a CI job too: a local check of that checkout.
        if (!local)
        {
            // §4.2 step 1, first: the job's tokens are known to redaction before anything is written.
            ProviderResolution providers = clock.Run(CheckStages.Provider, () => _provider.Read(options.Provider));
            RepoConfig.WriteDiagnostics(_cli, providers.Diagnostics);
            run.Own.AddRange(providers.Diagnostics);
            if (providers.IsAmbiguous)
                return await ReportErrorAsync(run, ExitCodes.InputError, [], cancellationToken).ConfigureAwait(false);

            run.Provider = providers;
            if (providers.Context is { } read)
            {
                // §4.2 steps 3 and 4: the fields check uses, then the notes on what it won't do.
                // The default branch always, the PR text only on a pull request.
                ContextNeeds needs = read.PullRequest is null
                    ? ContextNeeds.DefaultBranch
                    : ContextNeeds.DefaultBranch | ContextNeeds.PullRequestText;
                (ProviderContext completed, IReadOnlyList<Diagnostic> lookups) = await clock.RunAsync(
                        CheckStages.Provider, () => _provider.CompleteAsync(read, providers.Api, needs, cancellationToken))
                    .ConfigureAwait(false);
                run.Own.AddRange(lookups);
                run.Context = completed;
                run.Own.AddRange(CapabilityNotes.For(completed, options.NoComment));
            }
        }

        run.Inputs = CheckInputFields.FromContext(run.Context);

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
        // Locally origin/HEAD names it (Spec 039 §4.2).
        if (!local && context is null && string.IsNullOrEmpty(options.Base))
        {
            return await ReportErrorAsync(
                    run, ExitCodes.InputError, [DiagnosticCodes.Create(DiagnosticCodes.DiffBaseNotFound, NoBaseMessage)], cancellationToken)
                .ConfigureAwait(false);
        }

        // Spec 039 §5: locally nothing is fetched, lazy blob fetches included.
        bool allowFetch = context is not null;
        bool diffExpected = context is null or { Event: RunEvent.PullRequest or RunEvent.MergeQueue };
        ChangeRequest change = new(
            root,
            local ? ChangeMode.WorkingTree : ChangeMode.Commits,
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

        string? headSha = diff?.Changes.Range.HeadSha ?? clock.Run(CheckStages.Git, () => HeadConfig.ResolveHead(_gitRunner, root, cancellationToken));
        if (headSha is null)
        {
            Diagnostic noHead = DiagnosticCodes.Create(DiagnosticCodes.DiffBaseNotFound, "HEAD is not a commit: there is nothing to check.");
            return await ReportErrorAsync(run, ExitCodes.InputError, [noHead], cancellationToken).ConfigureAwait(false);
        }

        if (local && diff is not null)
        {
            // Spec 039 §4.2, §7.1: still in git; a failure leaves fetchedAt out.
            ChangeSet changes = diff.Changes;
            string baseRef = change.ExplicitBase ?? changes.Range.BaseRef ?? "origin/HEAD";
            (DateTimeOffset? fetchedAt, string? branch) = clock.Run(
                CheckStages.Git,
                () => (BaseFreshness.Read(_gitRunner, root, baseRef, cancellationToken), CurrentBranch(root, cancellationToken)));
            run.Inputs = CheckInputFields.ForLocal(run.Inputs, baseRef, fetchedAt, changes, headSha, branch);
            if (fetchedAt is { } fetched && _cli.Log.IsEnabled(LogLevel.Information))
            {
                string mergeBase = changes.Range.MergeBaseSha[..Math.Min(7, changes.Range.MergeBaseSha.Length)];
                string fetchedText = fetched.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
                LogBaseAge(_cli.Log, baseRef, mergeBase, fetchedText);
            }
        }
        else
        {
            run.Inputs = CheckInputFields.WithChange(run.Inputs, context, change.ExplicitBase, diff?.Changes, headSha);
        }

        // §4.3: config comes from commits, so the nested files are listed from the head commit;
        // locally from the working tree, untracked files included (Spec 039 §4.2).
        run.Own.AddRange(clock.Run(
            CheckStages.Git,
            () => local ? IgnoredWorkingTreeConfigs(root, cancellationToken) : HeadConfig.IgnoredFiles(_gitRunner, root, headSha, allowFetch, cancellationToken)));

        // §4.3, no diff: the head commit's file is the only side.
        ConfigSides? single = null;
        if (diff is null)
        {
            (XpingConfig? config, IReadOnlyList<Diagnostic> configDiagnostics) = clock.Run(
                CheckStages.Git, () => HeadConfig.Read(_git, root, headSha, allowFetch, cancellationToken));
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

        // §4.5: the ref check always runs; XPD043 stops the check whatever the PR touches.
        (IBaselineSource? baselines, Diagnostic? refused) = await HistoryAsync(run, root, sides.History, diff, results, cancellationToken)
            .ConfigureAwait(false);
        if (refused is not null)
        {
            run.Own.Add(refused);
            return await ReportErrorAsync(run, ExitCodes.InputError, diff?.Diagnostics ?? [], cancellationToken).ConfigureAwait(false);
        }

        // Spec 039 §4.6: --agent is one signal, as analyze --agent.
        // TODO(spec 050): authorship from the change set's commits and, in CI, the context (§4.6).
        AuthorshipVerdict authorship = options.Agent
            ? new AuthorshipVerdict(Authorship.Agent, [AnalyzeCommand.AgentFlag])
            : AuthorshipVerdict.Unknown;
        long evaluationStarted = clock.Start(CheckStages.Rules);
        Evaluation evaluation;
        try
        {
            evaluation = CheckEvaluation.Evaluate(
                diff, single, results, baselines, fingerprints, authorship, _time, cancellationToken);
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
        CheckResult result = await PostAsync(
                run,
                scrubber,
                posted => CheckResults.Build(
                    Mode(run),
                    run.Inputs,
                    evaluation.Policy.Summary,
                    evaluation.Policy.Findings,
                    [.. run.Own, .. evaluation.Diagnostics, .. posted],
                    clock.Timing(),
                    ProducerInfo.Xping(XpingApp.InformationalVersion),
                    scrubber),
                cancellationToken)
            .ConfigureAwait(false);
        LogTimes(clock.Stages, evaluation.Runs);

        run.Reporting = true;
        return await ResultReporting.ReportAsync(
                _cli, options.Format, options.Output, result, scrubber, writeStderr: true, cancellationToken, LogSection(run))
            .ConfigureAwait(false);
    }

    /// <summary>
    /// §4.5: the ref check, then, when there is something to look up, the read. A failed read is
    /// XPD042 and the check goes on without baselines.
    /// </summary>
    /// <returns>The baselines, null without history; or XPD043, which stops the check.</returns>
    private async Task<(IBaselineSource? Baselines, Diagnostic? Refused)> HistoryAsync(
        Run run, string root, HistoryConfig history, DiffAnalysis? diff, TestRun? results, CancellationToken cancellationToken)
    {
        StageClock clock = run.Clock;
        long started = clock.Start(CheckStages.History);
        try
        {
            if (HistoryRefs.Check(_gitRunner, run.Context, history.Ref, root, cancellationToken) is { } refused)
                return (null, refused);

            // Nothing to look up: no diff tests and no failing executions. inputs.history stays absent.
            IReadOnlyList<string> keys = HistoryKeys(diff, results);
            if (keys.Count == 0)
                return (null, null);

            return await ReadHistoryAsync(run, root, history, keys, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            clock.AddSince(CheckStages.History, started);
        }
    }

    private async Task<(IBaselineSource? Baselines, Diagnostic? Refused)> ReadHistoryAsync(
        Run run, string root, HistoryConfig history, IReadOnlyList<string> keys, CancellationToken cancellationToken)
    {
        HistoryInput unreadable = new(HistoryState.Unreadable, history.Ref);
        IHistoryStore? store = null;
        try
        {
            // The resolution with the completed context: the store's own ref check sees the looked-up default branch.
            // Locally there is no provider: the local copy refs/remotes/origin/<ref>, never fetched (Spec 039 §4.5).
            bool local = run.Options.Local;
            ProviderResolution provider = local
                ? new ProviderResolution(null, null, ProviderSecrets.None, NoProviderApi.Instance, [])
                : run.Provider! with { Context = run.Context };
            HistoryStoreOpening opening = _cli.History.OpenForRead(provider, history.Ref, root, local, cancellationToken);
            if (opening.Refusal is not null)
                return (null, opening.Diagnostics.FirstOrDefault(d => d.Code == DiagnosticCodes.HistoryRefRefused));

            run.Own.AddRange(opening.Diagnostics);
            store = opening.Store;
            if (store is null)
            {
                run.Inputs = run.Inputs with { History = unreadable };
                return (null, null);
            }

            IHistorySnapshot? snapshot = await store.OpenAsync(cancellationToken).ConfigureAwait(false);

            // No ref yet (before the first record): "no history", no diagnostic in CI (Spec 026 §9).
            // Locally a note with the command that makes the copy (Spec 039 §4.5).
            if (snapshot is null)
            {
                if (local)
                    run.Own.Add(LocalHistoryMissing(history.Ref));
                run.Inputs = run.Inputs with { History = new HistoryInput(HistoryState.Missing, history.Ref) };
                return (null, null);
            }

            HistoryView view = await HistoryView.LoadAsync(
                    snapshot, new HistoryReadOptions { Window = history.Window, DeclarationKeys = keys }, cancellationToken)
                .ConfigureAwait(false);
            run.Own.AddRange(view.Diagnostics);
            if (view.IsUnusable)
            {
                run.Inputs = run.Inputs with { History = unreadable };
                return (null, null);
            }

            run.Inputs = run.Inputs with { History = new HistoryInput(HistoryState.Available, history.Ref, view.Runs) };
            return (new HistoryBaselines(view, BaselineBranch(run.Context, root, cancellationToken)), null);
        }
        catch (HistoryStoreException ex)
        {
            run.Own.Add(ex.ToDiagnostic());
            run.Inputs = run.Inputs with { History = unreadable };
            return (null, null);
        }
#pragma warning disable CA1031 // §6.2: history is optional input; any failure is XPD042 and the check goes on.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            // The type only: this warning reaches the PR comment. The rest goes to the verbose log.
            if (_cli.Log.IsEnabled(LogLevel.Information))
            {
                string detail = Redaction.Scrub(ex.ToString());
                LogContained(_cli.Log, "history", detail);
            }

            run.Own.Add(DiagnosticCodes.Create(DiagnosticCodes.HistoryUnavailable, $"History is unavailable: {ex.GetType().FullName}."));
            run.Inputs = run.Inputs with { History = unreadable };
            return (null, null);
        }
        finally
        {
            // XPD044: the server sent the whole tip.
            if (store is GitHistoryStore git)
                run.Own.AddRange(git.Diagnostics);
            if (store is IAsyncDisposable disposable)
                await disposable.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// §4.5 step 2: every declaration key of both sides of each test change, and of every test with a
    /// failing attempt (Spec 006 §9.1). Ordinal, without duplicates.
    /// </summary>
    internal static IReadOnlyList<string> HistoryKeys(DiffAnalysis? diff, TestRun? results)
    {
        IEnumerable<string> changed = (diff?.TestChanges ?? [])
            .SelectMany(change => new[] { change.Old, change.New })
            .OfType<TestVersion>()
            .SelectMany(version => DeclarationKeys.Of(version.Test));
        IEnumerable<string> failing = (results?.Environments ?? [])
            .SelectMany(environment => environment.Tests)
            .Where(test => test.Attempts.Any(attempt => attempt.Execution.Outcome is TestOutcome.Failed or TestOutcome.Timeout))
            .Select(test => IdentityKeys.DeclarationKey(test.Key));
        return [.. changed.Concat(failing).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    // §4.5 step 3: never the history ref's name, which is a data branch.
    private string BaselineBranch(ProviderContext? context, string root, CancellationToken cancellationToken) =>
        (context is null
            ? HistoryRefs.LocalDefaultBranch(_gitRunner, root, cancellationToken)
            : context.DefaultBranch ?? context.PullRequest?.BaseBranch)
        ?? "default branch";

    /// <summary>
    /// §4.8: the comment, then the summary, each with the result as it stands; the result is rebuilt
    /// after each with its diagnostics. Nothing without a context.
    /// </summary>
    /// <param name="run">The run.</param>
    /// <param name="scrubber">Scrubs the reporters' diagnostics.</param>
    /// <param name="build">Builds the result with the posting diagnostics so far and the stages so far.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The final result.</returns>
    private async Task<CheckResult> PostAsync(
        Run run, MessageScrubber scrubber, Func<IReadOnlyList<Diagnostic>, CheckResult> build, CancellationToken cancellationToken)
    {
        CheckResult result = build([]);
        if (run.Context is not { } context || run.Provider is not { } provider)
            return result;

        StageClock clock = run.Clock;
        List<Diagnostic> posted = [];
        if (!run.Options.NoComment && context.Capabilities.Comment.IsAvailable)
        {
            long commentStarted = clock.Start(CheckStages.Posting);
            posted.AddRange(await CommentAsync(context, provider.Secrets, result, scrubber, cancellationToken).ConfigureAwait(false));
            clock.AddSince(CheckStages.Posting, commentStarted);
            result = build(posted);
        }

        long summaryStarted = clock.Start(CheckStages.Posting);
        posted.AddRange(await SummaryAsync(context, run.Options, result, scrubber, cancellationToken).ConfigureAwait(false));
        clock.AddSince(CheckStages.Posting, summaryStarted);
        return build(posted);
    }

    private async Task<IReadOnlyList<Diagnostic>> CommentAsync(
        ProviderContext context, ProviderSecrets secrets, CheckResult result, MessageScrubber scrubber, CancellationToken cancellationToken)
    {
        try
        {
            IVcsProvider client = _cli.Providers.CreateCommentClient(_time)
                ?? throw new InvalidOperationException("The provider has no comment client.");
            var reporter = new PrCommentReporter(context, secrets, client, new CommentPublisher(_time), scrubber);
            return await reporter.ReportAsync(result, cancellationToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // §6.2: a side reporter never changes the outcome; any failure is XPD050.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            if (_cli.Log.IsEnabled(LogLevel.Information))
            {
                string detail = Redaction.Scrub(ex.ToString());
                LogContained(_cli.Log, "PR comment", detail);
            }

            return [DiagnosticCodes.Create(DiagnosticCodes.CommentNotPosted, $"The PR comment was not posted: {ex.GetType().FullName}.")];
        }
    }

    private async Task<IReadOnlyList<Diagnostic>> SummaryAsync(
        ProviderContext context, CheckOptions options, CheckResult result, MessageScrubber scrubber, CancellationToken cancellationToken)
    {
        try
        {
            if (_cli.Providers.ReadSummaryTarget() is not { } target)
                return [];

            var reporter = new JobSummaryReporter(
                target,
                context.Provider,
                _cli.Output,
                _cli.Error,
                JobSummaryReporter.StdoutCarriesDocument(options.Format, options.Output),
                scrubber);
            return await reporter.ReportAsync(result, cancellationToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // §6.2: a side reporter never changes the outcome; any failure is XPD051.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            if (_cli.Log.IsEnabled(LogLevel.Information))
            {
                string detail = Redaction.Scrub(ex.ToString());
                LogContained(_cli.Log, "CI summary", detail);
            }

            return [DiagnosticCodes.Create(DiagnosticCodes.SummaryNotWritten, $"CI summary not written: {ex.GetType().FullName}.")];
        }
    }

    // §4.9: with --output and a context, the job log gets the text report too (Spec 036 §7).
    private LogSectionWriter? LogSection(Run run) =>
        run.Context is null ? null : new LogSectionWriter(run.Context, run.Options.Output, _cli.Output, _cli.OutputGlyphs, _time);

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

        // §4.8: posted too, so an old comment isn't read as current; not without a context.
        CheckResult result = await PostAsync(
                run,
                scrubber,
                posted => CheckResults.Error(
                    exitCode,
                    Mode(run),
                    run.Inputs,
                    [.. run.Own, .. diagnostics, .. posted],
                    run.Clock.Timing(),
                    ProducerInfo.Xping(XpingApp.InformationalVersion),
                    scrubber),
                cancellationToken)
            .ConfigureAwait(false);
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

        run.Reporting = true;
        ReportOutcome outcome = await ResultReporting.ReportWithProblemsAsync(
                _cli, run.Options.Format, run.Options.Output, result, scrubber, writeStderr, cancellationToken, LogSection(run))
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
        // Spec 039 §4.4: config results name the CI pipeline's artifacts; locally they would match
        // every earlier run's report files. --results, else the store.
        ResultPatterns patterns = ConfigPrecedence.Results(
            run.Options.Results, run.Options.Local ? [] : sides.Results, root, _cli.Workspace.CurrentDirectory);
        ResultRequest request = new(
            patterns,
            _cli.Workspace.CurrentDirectory,
            ExplicitStore: null,
            context is null ? null : ProviderStamping.Run(context),
            ProviderStamping.Environment(context, HostFacts.Current, envOverride: null),
            run.Options.Env,
            root,
            classification);
        ResultStageResult stage = await _results.RunAsync(request, clock, run.Own, cancellationToken).ConfigureAwait(false);

        run.Inputs = run.Inputs with { Results = [.. stage.Read.Files.Select(ResultInput).OrderBy(file => file.Path, StringComparer.Ordinal)] };
        if (stage.Failed)
            return (null, true);

        // "Results: none." (Spec 034 §6.1): rules that need results skip with XPD029.
        if (stage.Run is not { } assembled)
            return (null, false);

        // Spec 039 §6, timed in import.
        if (run.Options.Local && run.Diff is { } diff)
        {
            FreshnessResult freshness = clock.Run(
                CheckStages.Import,
                () => ResultFreshness.Check(assembled, ChangedFileTimes.Read(root, diff.Changes.Files, _languages, _cli.Log)));
            if (freshness is FreshnessResult.Stale stale)
                run.Own.Add(stale.Diagnostic);
            else if (freshness == FreshnessResult.NoTimes)
                LogNoSessionTimes(_cli.Log);
        }

        return (assembled, false);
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

    // Spec 039 §4.2: the working tree's paths, untracked ones included, so an untracked nested
    // .xping.yml is reported too. Ignored files never count.
    private IReadOnlyList<Diagnostic> IgnoredWorkingTreeConfigs(string root, CancellationToken cancellationToken)
    {
        GitResult files = _gitRunner.Run(
            root,
            ["ls-files", "-z", "--cached", "--others", "--exclude-standard"],
            new GitRunOptions { NoLazyFetch = true },
            cancellationToken);
        return files.Succeeded
            ? ConfigLocation.IgnoredFiles(files.OutputText.Split('\0', StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal).ToArray())
            : throw new InvalidOperationException($"git ls-files failed: {files.Error.Trim()}");
    }

    // Spec 039 §4.7: head.ref; null when HEAD is detached.
    private string? CurrentBranch(string root, CancellationToken cancellationToken)
    {
        GitResult branch = _gitRunner.Run(root, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken);
        return branch.Succeeded && branch.FirstLine.Length > 0 ? branch.FirstLine : null;
    }

    // Spec 039 §9: the full refspec works whatever the remote's fetch configuration (§4.5).
    internal static Diagnostic LocalHistoryMissing(string historyRef)
    {
        const string Heads = "refs/heads/";
        string branch = historyRef.StartsWith(Heads, StringComparison.Ordinal) ? historyRef[Heads.Length..] : historyRef;
        return DiagnosticCodes.Create(
            DiagnosticCodes.LocalHistoryMissing,
            $"No local copy of the history branch `origin/{branch}`; verdicts use the diff only. "
            + $"To compare with CI history: `git fetch origin +refs/heads/{branch}:refs/remotes/origin/{branch}`.");
    }

    private static CheckMode Mode(Run run) => run.Options.Local ? CheckMode.Local : CheckMode.Ci;

    // §7.2: totals once, at the end, in §7.1's order; then one line per rule (§4.6).
    private void LogTimes(IReadOnlyList<StageTiming> stages, IReadOnlyList<RuleRun> rules)
    {
        if (!_cli.Log.IsEnabled(LogLevel.Information))
            return;

        // The arguments are computed first: CA1873 flags a computed argument to a [LoggerMessage]
        // method even behind an IsEnabled check.
        foreach (StageTiming stage in stages)
        {
            string stageMs = Milliseconds(stage.DurationMs);
            LogStage(_cli.Log, stage.Name, stageMs);
        }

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
            string ruleMs = Milliseconds((long)rule.Elapsed.TotalMilliseconds);
            LogRule(_cli.Log, rule.RuleId, state, ruleMs, findings);

            // A rule's exception can quote a file a pull request controls, or a token.
            if (rule.Error is { } error)
            {
                string detail = Redaction.Scrub(error.ToString());
                LogRuleError(_cli.Log, rule.RuleId, detail);
            }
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

    [LoggerMessage(Level = LogLevel.Information, Message = "base {BaseRef} {Sha}, fetched {FetchedAt}")]
    private static partial void LogBaseAge(ILogger logger, string baseRef, string sha, string fetchedAt);

    [LoggerMessage(Level = LogLevel.Information, Message = "results freshness: no session has a start or end time, so the results aren't compared with the changes")]
    private static partial void LogNoSessionTimes(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Step} failed: {Detail}")]
    private static partial void LogContained(ILogger logger, string step, string detail);

    /// <summary>What one run has found so far, for an error result at any point.</summary>
    private sealed class Run(CheckOptions options, StageClock clock)
    {
        public CheckOptions Options { get; } = options;

        public StageClock Clock { get; } = clock;

        /// <summary>
        /// <c>check</c>'s own diagnostics (§4.7): provider, lookups, notes, XPD011, the head config
        /// without a diff, scan, import, history.
        /// </summary>
        public List<Diagnostic> Own { get; } = [];

        /// <summary>What the provider stage found; null until detection returns, or when ambiguous.</summary>
        public ProviderResolution? Provider { get; set; }

        /// <summary>The context as completed by the lookups (§4.2); null outside CI.</summary>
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
