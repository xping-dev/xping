// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Microsoft.Extensions.Logging;
using Xping.Cli.Check;
using Xping.Cli.History;
using Xping.Cli.Hosting;
using Xping.Cli.Pipeline;
using Xping.Cli.Summary;
using Xping.Core;
using Xping.Core.Changes;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Core.Results;
using Xping.Core.Rules.Inputs;
using Xping.History;
using Xping.History.Git;
using Xping.History.Model;
using Xping.History.Projection;
using Xping.History.Serialization;
using Xping.History.Stores;
using Xping.Providers;
using Xping.Providers.Summary;
using Xping.Reporters.Sarif;
using Xping.Reporters.Summary;
using Xping.Session.Models.Environments;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.Record;

/// <summary>
/// <c>xping record</c> (Spec 040 §4–§6): from the provider to one append on the history branch. The
/// first stage that ends in an exit-2 error stops it.
/// </summary>
internal sealed partial class RecordPipeline
{
    private readonly CliContext _cli;
    private readonly ProviderStage _provider;
    private readonly GitRunner _gitRunner;
    private readonly GitChangeSource _git;
    private readonly ResultStage _results;
    private readonly IHistoryStoreFactory _history;
    private readonly TimeProvider _time;
    private readonly ChangeStage _change;
    private readonly RecordLimits _limits;
    private readonly List<Diagnostic> _raised = [];
    private MessageScrubber _scrubber;

    // This job's job name and leg, --env applied (§7.1); set once the context is complete.
    private SessionEnvironment? _ownJob;

    /// <param name="cli">Where to write, the workspace, the verbose log.</param>
    /// <param name="provider">The provider stage.</param>
    /// <param name="gitRunner">Runs git: the repo root, <c>HEAD</c>, the XPD011 listing, the ref check.</param>
    /// <param name="git">Reads <c>.xping.yml</c> at <c>HEAD</c>.</param>
    /// <param name="results">The result stage.</param>
    /// <param name="history">Opens the store for writing.</param>
    /// <param name="time">The clock: <c>recordedAt</c> and the stage times.</param>
    /// <param name="change">Spec 083 §5.2's change stage.</param>
    /// <param name="limits">One append's limits; <see cref="RecordLimits.Store"/> but in tests.</param>
    // TODO(spec 087): BadgeStage joins the constructor with §4.7.2's badge stage.
    public RecordPipeline(
        CliContext cli,
        ProviderStage provider,
        GitRunner gitRunner,
        GitChangeSource git,
        ResultStage results,
        IHistoryStoreFactory history,
        TimeProvider time,
        ChangeStage change,
        RecordLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(cli);
        _cli = cli;
        _provider = provider;
        _gitRunner = gitRunner;
        _git = git;
        _results = results;
        _history = history;
        _time = time;
        _change = change;
        _limits = limits ?? RecordLimits.Store;
        _scrubber = Scrubber(null);
    }

    /// <summary>The pipeline over <paramref name="cli"/>'s services, as the command runs it.</summary>
    /// <param name="cli">The CLI context.</param>
    /// <param name="limits">One append's limits; null for the store's.</param>
    /// <param name="git">Runs git; null for the installed git. Tests pass one that logs its calls.</param>
    /// <param name="rules">The change stage's rules; null for check's. Tests pass a throwing one.</param>
    /// <returns>The pipeline.</returns>
    public static RecordPipeline Create(
        CliContext cli, RecordLimits? limits = null, GitRunner? git = null, IReadOnlyList<Xping.Core.Rules.IRule>? rules = null)
    {
        ArgumentNullException.ThrowIfNull(cli);
        git ??= new GitRunner();
        return new RecordPipeline(
            cli,
            new ProviderStage(cli),
            git,
            new GitChangeSource(git),
            new ResultStage(cli, git),
            cli.History,
            cli.Time,
            new ChangeStage(git, cli.Analyzers, rules, cli.Time, cli.Log),
            limits);
    }

    /// <summary>Every diagnostic raised so far, in order, as printed.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics => _raised;

    /// <summary>Runs <c>record</c> (§4–§6).</summary>
    /// <param name="options">The command's options.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    /// <returns>The exit code: 0, 2, or 70 for an unexpected exception (§6.3).</returns>
    /// <exception cref="OperationCanceledException">Cancelled.</exception>
    public async Task<int> RunAsync(RecordOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        StageClock clock = new(_time, _time.GetUtcNow());
        try
        {
            return await RecordAsync(options, clock, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // §6.3: type and message on stderr, scrubbed; the stack trace to the verbose log.
            Raise(DiagnosticCodes.Create(DiagnosticCodes.InternalError, $"{ex.GetType().FullName}: {ex.Message}"));
            if (_cli.Log.IsEnabled(LogLevel.Information))
            {
                string detail = Redaction.Scrub(ex.ToString());
                LogInternalError(_cli.Log, detail);
            }

            return ExitCodes.InternalError;
        }
        finally
        {
            if (_cli.Log.IsEnabled(LogLevel.Information))
            {
                foreach (StageTiming stage in clock.Stages.Where(stage => stage.Name != CheckStages.Startup))
                {
                    string milliseconds = CheckPipeline.Milliseconds(stage.DurationMs);
                    LogStage(_cli.Log, stage.Name, milliseconds);
                }
            }
        }
    }

    private async Task<int> RecordAsync(RecordOptions options, StageClock clock, CancellationToken cancellationToken)
    {
        // §4.1: detection and reads; the job's tokens are known to redaction before anything is written.
        ProviderResolution resolution = clock.Run(CheckStages.Provider, () => _provider.Read(options.Provider));

        // The scrubber snapshots Redaction's secrets: rebuild it now that Read has registered the job's.
        _scrubber = Scrubber(null);
        RaiseAll(resolution.Diagnostics);
        if (resolution.IsAmbiguous)
            return ExitCodes.InputError;
        bool providerNone = options.Provider == ProviderChoice.None;
        if (resolution.Context is not { } read)
        {
            Raise(WriteGate.Check(null, providerNone, RecordRefusals.Command)!);
            return ExitCodes.InputError;
        }

        // §4.1 step 3: only what the gate needs.
        (ProviderContext context, IReadOnlyList<Diagnostic> lookups) = await clock.RunAsync(
                CheckStages.Provider, () => _provider.CompleteAsync(read, resolution.Api, ContextNeeds.DefaultBranch, cancellationToken))
            .ConfigureAwait(false);
        RaiseAll(lookups);

        // §4.2: before the config, so a PR job that runs record by mistake stops on the first line.
        if (WriteGate.Check(context, providerNone, RecordRefusals.Command) is { } refused)
        {
            Raise(refused);
            return ExitCodes.InputError;
        }

        // §4.1, after the gate: the start times.
        (context, lookups) = await clock.RunAsync(
                CheckStages.Provider, () => _provider.CompleteAsync(context, resolution.Api, ContextNeeds.JobTimes, cancellationToken))
            .ConfigureAwait(false);
        RaiseAll(lookups);

        // §4.3.
        if (clock.Run(CheckStages.Git, () => ReadConfig(options, context, cancellationToken)) is not { } setup)
            return ExitCodes.InputError;

        // §4.4: accepted, so the base reports go out before anything can fail on the results.
        long reports = clock.Start(CheckStages.Posting);
        await WriteBaseReportsAsync(options, context, cancellationToken).ConfigureAwait(false);
        clock.AddSince(CheckStages.Posting, reports);

        // §4.5.
        TestRun? run = await ReadResultsAsync(options, context, setup, clock, cancellationToken).ConfigureAwait(false);
        if (run is null)
            return _raised.Any(d => d.Severity == DiagnosticSeverity.Error) ? ExitCodes.InputError : ExitCodes.Success;

        // §4.6–§4.8.
        return await WriteAsync(resolution with { Context = context }, context, setup, run, clock, cancellationToken)
            .ConfigureAwait(false);
    }

    // §4.3: the repo root, .xping.yml at HEAD, history.ref and its guard. Null after an exit-2 error.
    private Setup? ReadConfig(RecordOptions options, ProviderContext context, CancellationToken cancellationToken)
    {
        string? root;
        try
        {
            root = _cli.Workspace.FindRepoRoot();
        }
        catch (WorkspaceException ex)
        {
            Raise(DiagnosticCodes.Create(DiagnosticCodes.WorkspaceUnavailable, $"cannot locate the git repository: {ex.Message}"));
            return null;
        }

        if (root is null)
        {
            Raise(DiagnosticCodes.Create(
                DiagnosticCodes.WorkspaceUnavailable, "The current directory is not in a git repository. Run `xping record` inside the clone."));
            return null;
        }

        _scrubber = Scrubber(root);
        if (HeadConfig.ResolveHead(_gitRunner, root, cancellationToken) is not { } head)
        {
            Raise(DiagnosticCodes.Create(DiagnosticCodes.WorkspaceUnavailable, "HEAD is not a commit: there is nothing to record."));
            return null;
        }

        RaiseAll(HeadConfig.IgnoredFiles(_gitRunner, root, head, allowFetch: true, cancellationToken));
        (XpingConfig? config, IReadOnlyList<Diagnostic> diagnostics) = HeadConfig.Read(_git, root, head, allowFetch: true, cancellationToken);
        RaiseAll(diagnostics);
        if (config is null)
            return null;

        // Spec 005 §10: on a default-branch run both sides are the same file.
        ConfigSides sides = ConfigSides.Single(config);
        string historyRef = ConfigPrecedence.HistoryRef(options.HistoryRef, sides.History);
        if (HistoryRefs.Check(_gitRunner, context, historyRef, root, cancellationToken) is { } refused)
        {
            Raise(refused);
            return null;
        }

        return new Setup(root, sides, historyRef);
    }

    // §4.4: side outputs. Each failure is one warning; the exit code never changes (§6.2, §6.3).
    private async Task WriteBaseReportsAsync(RecordOptions options, ProviderContext context, CancellationToken cancellationToken)
    {
        if (context.Provider == SessionCiProvider.GitLab && await CodeQualityAsync(cancellationToken).ConfigureAwait(false) is { } codeQuality)
            Raise(codeQuality);
        if (options.Sarif is { } sarif && await SarifAsync(sarif, cancellationToken).ConfigureAwait(false) is { } baseline)
            Raise(baseline);
    }

    // Spec 036 §6.4: `[]` to the adapter's target, so the MR widget has a base to compare with.
    private async Task<Diagnostic?> CodeQualityAsync(CancellationToken cancellationToken)
    {
        try
        {
            switch (_cli.Providers.ReadSummaryTarget())
            {
                case NoSummaryTarget missing:
                    return DiagnosticCodes.Create(DiagnosticCodes.SummaryNotWritten, JobSummaryReporter.Message(missing));
                case CodeQualityFile file:
                    using (var stream = new MemoryStream())
                    {
                        CodeQualityReport.WriteEmpty(stream);
                        return await OwnedFile.ReplaceAsync(file.Path, stream.ToArray(), cancellationToken).ConfigureAwait(false) is { } ex
                            ? DiagnosticCodes.Create(DiagnosticCodes.SummaryNotWritten, JobSummaryReporter.Message(file.Path, ex))
                            : null;
                    }

                default:
                    // The GitLab adapter reads only these two; any other target is a bug.
                    throw new InvalidOperationException("The GitLab adapter returned a summary target that isn't Code Quality.");
            }
        }
#pragma warning disable CA1031 // §6.3: a base report never stops the run; any failure is XPD051.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            if (_cli.Log.IsEnabled(LogLevel.Information))
            {
                string detail = Redaction.Scrub(ex.ToString());
                LogContained(_cli.Log, "Code Quality base report", detail);
            }

            return DiagnosticCodes.Create(DiagnosticCodes.SummaryNotWritten, $"CI summary not written: {ex.GetType().FullName}.");
        }
    }

    // Spec 037 §10: the empty log, named as check names its producer; written as --output is (Spec 034 §3).
    private async Task<Diagnostic?> SarifAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            using var stream = new MemoryStream();
            SarifLog.WriteEmpty(ProducerInfo.Xping(XpingApp.InformationalVersion), stream);
            return await OwnedFile.ReplaceAsync(path, stream.ToArray(), cancellationToken, _cli.Workspace.CurrentDirectory)
                    .ConfigureAwait(false) is { } ex
                ? DiagnosticCodes.Create(
                    DiagnosticCodes.SarifBaselineNotWritten, $"SARIF baseline not written to {path}: {OwnedFile.Reason(ex)}.")
                : null;
        }
#pragma warning disable CA1031 // §6.3: a base report never stops the run; any failure is XPD052.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            if (_cli.Log.IsEnabled(LogLevel.Information))
            {
                string detail = Redaction.Scrub(ex.ToString());
                LogContained(_cli.Log, "SARIF baseline", detail);
            }

            return DiagnosticCodes.Create(
                DiagnosticCodes.SarifBaselineNotWritten, $"SARIF baseline not written to {path}: {ex.GetType().FullName}.");
        }
    }

    // §4.5: read, then keep this job's environments unless --fan-in. Null when nothing is left.
    private async Task<TestRun?> ReadResultsAsync(
        RecordOptions options, ProviderContext context, Setup setup, StageClock clock, CancellationToken cancellationToken)
    {
        SessionEnvironment environment = ProviderStamping.Environment(context, HostFacts.Current, envOverride: null);
        ResultRequest request = new(
            ConfigPrecedence.Results(options.Results, setup.Sides.Results, setup.Root, _cli.Workspace.CurrentDirectory),
            _cli.Workspace.CurrentDirectory,
            ExplicitStore: null,
            ProviderStamping.Run(context),
            environment,
            options.Env,
            setup.Root,
            new ClassificationOptions(setup.Sides.Analysis, Languages()));
        RaisingList raised = new(this);
        ResultStageResult stage = await _results.RunAsync(request, clock, raised, cancellationToken).ConfigureAwait(false);
        if (stage.Failed)
            return null;

        if (stage.Run is not { Environments.Count: > 0 } run)
        {
            Raise(Nothing("Nothing recorded: no result files."));
            return null;
        }

        // §7.1: the job name and leg of this job, --env applied, as the import stamps them.
        SessionEnvironment own = EnvironmentKey.WithOverride(environment, options.Env);
        _ownJob = own;
        if (options.FanIn)
            return run;

        EnvironmentRun[] kept = [.. run.Environments.Where(env => IsOwn(env, own))];
        EnvironmentRun[] others = [.. run.Environments.Where(env => !IsOwn(env, own))];
        if (others.Length > 0)
        {
            string names = string.Join(
                ", ", others.Select(env => EnvironmentOf(env).Job?.Name ?? "(unnamed)").Distinct(StringComparer.Ordinal).Select(Code));
            Raise(DiagnosticCodes.Create(
                DiagnosticCodes.OtherJobsNotRecorded,
                $"Left out {Count(others.Length, "environment")} of other jobs: {names}. "
                + "Pass --fan-in if this job records other jobs' results, or --results with this job's own folder."));
        }

        if (kept.Length == 0)
        {
            Raise(Nothing("Nothing recorded: every result belongs to another job (XPD060)."));
            return null;
        }

        return run with { Environments = kept };
    }

    // §4.6–§4.8: open, read the aliases, project, append.
    private async Task<int> WriteAsync(
        ProviderResolution provider, ProviderContext context, Setup setup, TestRun run, StageClock clock, CancellationToken cancellationToken)
    {
        string historyRef = setup.HistoryRef;
        long started = clock.Start(CheckStages.History);
        IHistoryStore? store = null;
        bool looksLikeHistory = false;
        try
        {
            HistoryStoreOpening opening = _history.OpenForWrite(provider, historyRef, setup.Root, cancellationToken);
            if (opening.Refusal is { } refusal)
            {
                // The gate and the guard already passed: anything but a missing remote is a bug.
                if (refusal.Kind != HistoryRefusalKind.NoRemote)
                    throw new InvalidOperationException($"The history store was refused after the gate: {refusal.Message}");
                Raise(WriteRefusals.NoRemote(refusal.Message));
                return ExitCodes.InputError;
            }

            store = opening.Store ?? throw new InvalidOperationException("The history store factory opened no store.");

            // §4.6.
            HashSet<RunAlias> aliases = [];
            IHistorySnapshot? snapshot = await store.OpenAsync(cancellationToken).ConfigureAwait(false);
            if (snapshot is not null)
            {
                looksLikeHistory = snapshot.List(HistoryPaths.Runs).Count > 0 || snapshot.List("stats/").Count > 0;
                if (await ReadAliasesAsync(snapshot, historyRef, cancellationToken).ConfigureAwait(false) is not { } stored)
                    return ExitCodes.InputError;
                aliases = stored;
            }

            clock.AddSince(CheckStages.History, started);
            started = clock.Start(CheckStages.History);

            // §4.7.
            (List<Projected> files, bool refused) = Project(context, setup, run, aliases);
            if (files.Count == 0)
            {
                if (!refused)
                    Raise(Nothing("Nothing recorded: no test in the results has an outcome to record for this run attempt."));
                return refused ? ExitCodes.InputError : ExitCodes.Success;
            }

            // §4.7.1: the change file joins the same append. Its time is `change`, not `history`.
            clock.AddSince(CheckStages.History, started);
            ChangeStageResult change = await clock.RunAsync(
                    CheckStages.Change, () => _change.RunAsync(context, snapshot, setup.Root, cancellationToken))
                .ConfigureAwait(false);
            RaiseAll(change.Diagnostics);
            if (change is { Change: { } changeFile, File: { } changeEntry })
                files.Add(new Projected(changeEntry.Key, null, changeEntry.Value.ToArray(), changeFile));
            started = clock.Start(CheckStages.History);

            // TODO(spec 087): §4.7.2's badge files go to the append as outputs.
            bool setupFailed = await AppendAsync(store, files, historyRef, looksLikeHistory, cancellationToken).ConfigureAwait(false);
            return refused || setupFailed ? ExitCodes.InputError : ExitCodes.Success;
        }
        catch (HistoryStoreException ex)
        {
            // §4.6: the tip fetch uses the writer credential, so a bad token fails here first.
            if (WriteRefusals.For(ex, historyRef, RecordRefusals.Command, looksLikeHistory) is { } setupFailure)
            {
                Raise(setupFailure);
                return ExitCodes.InputError;
            }

            Raise(RecordRefusals.NotWritten(ex.Failure));
            return ExitCodes.Success;
        }
        finally
        {
            clock.AddSince(CheckStages.History, started);

            // XPD044: the server sent the whole tip.
            if (store is GitHistoryStore git)
                RaiseAll(git.Diagnostics);
            if (store is IAsyncDisposable disposable)
                await disposable.DisposeAsync().ConfigureAwait(false);
        }
    }

    // §4.6 step 3: null after an exit-2 refusal; else the stored aliases, empty when unread.
    private async Task<HashSet<RunAlias>?> ReadAliasesAsync(IHistorySnapshot snapshot, string historyRef, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> files = await snapshot
            .ReadManyAsync([HistoryPaths.Meta, HistoryPaths.State], cancellationToken)
            .ConfigureAwait(false);

        // meta.json missing: the append refuses it as NotHistory (§6.1).
        if (files.TryGetValue(HistoryPaths.Meta, out ReadOnlyMemory<byte> metaBytes))
        {
            HistoryRead<HistoryMeta> meta = HistoryJson.ReadMeta(metaBytes, HistoryPaths.Meta);
            if (meta.Status == HistoryReadStatus.NewerMajor)
            {
                Raise(meta.Diagnostic!);
                Raise(WriteRefusals.NewerHistory(historyRef, RecordRefusals.Command));
                return null;
            }

            if (meta.Status == HistoryReadStatus.Invalid)
            {
                Raise(meta.Diagnostic!);
                Raise(WriteRefusals.InvalidMeta(historyRef, RecordRefusals.Command));
                return null;
            }
        }

        if (!files.TryGetValue(HistoryPaths.State, out ReadOnlyMemory<byte> stateBytes))
            return [];

        HistoryRead<StatsState> state = HistoryJson.ReadState(stateBytes, HistoryPaths.State);
        switch (state.Status)
        {
            case HistoryReadStatus.NewerMajor:
                Raise(state.Diagnostic!);
                Raise(WriteRefusals.NewerHistory(historyRef, RecordRefusals.Command));
                return null;
            case HistoryReadStatus.Invalid:
                // Spec 006 §8.1: the run file then lists every alias, which is harmless.
                Raise(state.Diagnostic!);
                return [];
            default:
                return [.. state.Value!.Aliases.Select(alias => new RunAlias(alias.From, alias.To))];
        }
    }

    // §4.7: one run file per environment; a refusal skips only that environment.
    private (List<Projected> Files, bool Refused) Project(ProviderContext context, Setup setup, TestRun run, HashSet<RunAlias> aliases)
    {
        RunProjectionOptions projection = new()
        {
            Producer = new HistoryProducer(ProducerInfo.XpingName, XpingApp.InformationalVersion),
            Job = new RunJob(context.JobAttempt, context.JobStartedAt, context.RunStartedAt),
            RunAttempt = context.RunAttempt,
            RecordedAt = _time.GetUtcNow(),
            FailureMessages = setup.Sides.History.FailureMessages,
            StoredAliases = aliases,
        };

        List<Projected> files = [];
        bool refused = false;
        foreach (EnvironmentRun environment in run.Environments)
        {
            RunProjectionResult result = RunProjection.Project(environment, projection);
            if (!result.Succeeded)
            {
                Raise(RecordRefusals.For(result.Refusal.Value, KeyOf(environment)));
                refused = true;
                continue;
            }

            RunFile file = result.File;
            string path = RunFileNames.Path(file);
            if (file.Tests.Count == 0)
            {
                LogEmptyRun(_cli.Log, path, file.Environment.Key);
                continue;
            }

            try
            {
                files.Add(new Projected(path, file, HistoryJson.Write(file)));
            }
            catch (HistoryWriteException)
            {
                Raise(RecordRefusals.TooLarge(path));
                refused = true;
            }
        }

        return (files, refused);
    }

    // §4.8: in path order, split into the fewest calls within the limits. True after a setup failure.
    private async Task<bool> AppendAsync(
        IHistoryStore store, List<Projected> files, string historyRef, bool looksLikeHistory, CancellationToken cancellationToken)
    {
        Projected[] ordered = [.. files.OrderBy(file => file.Path, StringComparer.Ordinal)];
        List<Projected[]> batches = _limits.Split(ordered, file => file.Content.Length);
        int written = 0;
        string? counted = null;
        foreach (Projected[] batch in batches)
        {
            IReadOnlyList<AppendResult> results;
            try
            {
                results = await store.AppendRunsAsync(
                        [.. batch.Select(file => KeyValuePair.Create(file.Path, (ReadOnlyMemory<byte>)file.Content))], cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (HistoryStoreException ex)
            {
                if (WriteRefusals.For(ex, historyRef, RecordRefusals.Command, looksLikeHistory) is { } setupFailure)
                {
                    Raise(setupFailure);
                    return true;
                }

                // §6.2: after earlier calls landed, the run files not written are named.
                Projected[] runs = [.. ordered.Where(file => file.File is not null)];
                string[] missing = [.. ordered.Skip(written).Where(file => file.File is not null).Select(file => file.Path)];
                Raise(missing.Length == runs.Length
                    ? RecordRefusals.NotWritten(ex.Failure)
                    : RecordRefusals.NotWritten(ex.Failure, missing, runs.Length));
                break;
            }

            for (int i = 0; i < batch.Length; i++)
            {
                if (batch[i] is { Change: { } change })
                {
                    // Spec 083 §5.2 step 6: a sibling job won the race; the change is counted once.
                    if (results[i] == AppendResult.Added)
                        counted = CountedLine(change);
                    else
                        LogChangeExists(_cli.Log, batch[i].Path);
                }
                else if (results[i] == AppendResult.Added)
                {
                    DiagnosticPrinter.WriteLine(_cli.Output, RecordedLine(batch[i].Path, batch[i].File!));
                }
                else
                {
                    Raise(AlreadyRecorded(batch[i]));
                }
            }

            written += batch.Length;
        }

        // After the run lines (§4.9).
        if (counted is not null)
            DiagnosticPrinter.WriteLine(_cli.Output, counted);
        return false;
    }

    /// <summary>Spec 083 §5.2 step 6: the stdout line of an added change file.</summary>
    /// <param name="change">The change file.</param>
    /// <returns>The line, before the printable-text rule.</returns>
    internal static string CountedLine(ChangeFile change)
    {
        ArgumentNullException.ThrowIfNull(change);
        int findings = change.Findings.Sum(finding => finding.Count);
        int suppressed = change.Findings.Sum(finding => finding.Suppressed);
        return $"Counted change {change.CommitSha[..7]}: {Count(findings, "finding")}"
            + (suppressed > 0 ? $", {suppressed.ToString(CultureInfo.InvariantCulture)} suppressed" : string.Empty)
            + ".";
    }

    /// <summary>§4.9: the stdout line of one added run file.</summary>
    /// <param name="path">The run file's path.</param>
    /// <param name="file">The run file.</param>
    /// <returns>The line, before the printable-text rule.</returns>
    internal static string RecordedLine(string path, RunFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        int flaky = file.Tests.Count(test => test.Outcome == RunOutcome.Flaky);
        int failed = file.Tests.Count(test => test.Outcome == RunOutcome.Fail);
        string counts = Count(file.Tests.Count, "test")
            + (flaky > 0 ? $", {flaky.ToString(CultureInfo.InvariantCulture)} flaky" : string.Empty)
            + (failed > 0 ? $", {failed.ToString(CultureInfo.InvariantCulture)} failed" : string.Empty);
        return $"Recorded {path} ({file.Environment.Key}): {counts}.";
    }

    // §4.8: the --env hint only where --env can change the name: this job's own file, keyed automatically.
    private Diagnostic AlreadyRecorded(Projected file)
    {
        string message = $"{file.Path} is already in history, so nothing was written for it: this job was recorded already "
            + "(record ran twice, or a backfill wrote it), or two jobs share one run file name.";
        SessionEnvironment environment = file.File!.Environment;
        bool own = OwnFile(environment);
        if (own && environment.KeySource != EnvironmentKeySource.Override)
            message += " Pass --env with the matrix values on each leg.";
        return DiagnosticCodes.Create(DiagnosticCodes.RunAlreadyRecorded, message);
    }

    private bool OwnFile(SessionEnvironment environment) => _ownJob is { } own && SameJob(environment, own);

    private static bool IsOwn(EnvironmentRun environment, SessionEnvironment own) => SameJob(EnvironmentOf(environment), own);

    private static bool SameJob(SessionEnvironment environment, SessionEnvironment own) =>
        string.Equals(environment.Job?.Name, own.Job?.Name, StringComparison.Ordinal)
        && string.Equals(environment.Job?.MatrixLeg, own.Job?.MatrixLeg, StringComparison.Ordinal);

    // Import stamps every session with an environment (Spec 008 §9); the first speaks for the key.
    private static SessionEnvironment EnvironmentOf(EnvironmentRun environment) =>
        environment.Sessions.Select(session => session.Environment).FirstOrDefault(e => e is not null)
        ?? new SessionEnvironment { Key = KeyOf(environment), KeySource = EnvironmentKeySource.Auto };

    private static string KeyOf(EnvironmentRun environment) =>
        environment.Key.Length == 0 ? SessionEnvironment.DefaultKey : environment.Key;

    private HashSet<string> Languages() =>
        _cli.Analyzers.Analyzers.SelectMany(analyzer => analyzer.Languages).ToHashSet(StringComparer.Ordinal);

    private static Diagnostic Nothing(string message) => DiagnosticCodes.Create(DiagnosticCodes.NothingRecorded, message);

    private static string Count(int count, string noun) =>
        count.ToString(CultureInfo.InvariantCulture) + " " + noun + (count == 1 ? string.Empty : "s");

    private static string Code(string value) => "`" + value.Replace('`', '\'') + "`";

    private MessageScrubber Scrubber(string? root) => new(
        root ?? _cli.Workspace.CurrentDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Redaction.Snapshot());

    // §4.9: each diagnostic on stderr once, as it is raised; scrubbed (Spec 026 §4.4's messages again).
    private void Raise(Diagnostic diagnostic)
    {
        Diagnostic scrubbed = _scrubber.Scrub(diagnostic);
        _raised.Add(scrubbed);
        DiagnosticPrinter.Write(_cli.Error, scrubbed);
        _cli.Printed.Add(scrubbed);
    }

    private void RaiseAll(IEnumerable<Diagnostic> diagnostics)
    {
        foreach (Diagnostic diagnostic in diagnostics)
            Raise(diagnostic);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "stage {Stage} {Milliseconds} ms")]
    private static partial void LogStage(ILogger logger, string stage, string milliseconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "internal error: {Detail}")]
    private static partial void LogInternalError(ILogger logger, string detail);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Output} failed: {Detail}")]
    private static partial void LogContained(ILogger logger, string output, string detail);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Path} is already in history: another job of this commit counted the change")]
    private static partial void LogChangeExists(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Path} ({Key}) has no test to record; not written")]
    private static partial void LogEmptyRun(ILogger logger, string path, string key);

    /// <summary>What §4.3 found.</summary>
    private sealed record Setup(string Root, ConfigSides Sides, string HistoryRef);

    /// <summary>One file to append: a projected run file, or the change file (Spec 083 §5.2).</summary>
    private sealed record Projected(string Path, RunFile? File, byte[] Content, ChangeFile? Change = null);

    /// <summary>Raises each diagnostic as the result stage finds it.</summary>
    private sealed class RaisingList(RecordPipeline pipeline) : ICollection<Diagnostic>
    {
        public int Count => pipeline._raised.Count;

        public bool IsReadOnly => false;

        public void Add(Diagnostic item) => pipeline.Raise(item);

        public void Clear() => throw new NotSupportedException();

        public bool Contains(Diagnostic item) => pipeline._raised.Contains(item);

        public void CopyTo(Diagnostic[] array, int arrayIndex) => pipeline._raised.CopyTo(array, arrayIndex);

        public bool Remove(Diagnostic item) => throw new NotSupportedException();

        public IEnumerator<Diagnostic> GetEnumerator() => pipeline._raised.GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}

/// <summary>One append's limits (Spec 026 §6.2): a large fan-in is split into calls within them (Spec 040 §4.8).</summary>
/// <param name="MaxFiles">The most files per call.</param>
/// <param name="MaxBytes">The most bytes per call.</param>
internal sealed record RecordLimits(int MaxFiles, long MaxBytes)
{
    /// <summary>The store's own limits.</summary>
    public static RecordLimits Store { get; } = new(AppendLimits.MaxFiles, AppendLimits.MaxBytes);

    /// <summary>Splits files, already in path order, into the fewest calls within the limits.</summary>
    /// <typeparam name="T">A file with its bytes.</typeparam>
    /// <param name="files">The files.</param>
    /// <param name="size">A file's size in bytes.</param>
    /// <returns>The calls, in order.</returns>
    public List<T[]> Split<T>(IReadOnlyList<T> files, Func<T, long> size)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(size);
        List<T[]> batches = [];
        List<T> current = [];
        long bytes = 0;
        foreach (T file in files)
        {
            long length = size(file);
            if (current.Count > 0 && (current.Count == MaxFiles || bytes + length > MaxBytes))
            {
                batches.Add([.. current]);
                current.Clear();
                bytes = 0;
            }

            current.Add(file);
            bytes += length;
        }

        if (current.Count > 0)
            batches.Add([.. current]);
        return batches;
    }
}
