// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Microsoft.Extensions.Logging;
using Xping.Cli.Check;
using Xping.Cli.History;
using Xping.Cli.Hosting;
using Xping.Cli.Pipeline;
using Xping.Core;
using Xping.Core.Changes;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Core.Results;
using Xping.Core.Rules.Inputs;
using Xping.Core.Runs;
using Xping.Evidence;
using Xping.Evidence.Results;
using Xping.History;
using Xping.History.Fold;
using Xping.History.Git;
using Xping.History.Model;
using Xping.History.Projection;
using Xping.History.Serialization;
using Xping.History.Stores;
using Xping.Providers;
using Xping.Providers.Backfill;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.Backfill;

/// <summary>
/// <c>xping backfill</c> (Spec 052 §4–§8): from the provider, through the source's past runs, to
/// appends on the history branch, one commit per batch of whole runs. The first stage that ends in an
/// exit-2 error stops it.
/// </summary>
internal sealed partial class BackfillPipeline
{
    /// <summary>The command, as the shared refusals name it.</summary>
    public const string Command = "backfill";

    private const int NamedRuns = 20;
    private const string Again = "run xping backfill again to continue";

    private readonly CliContext _cli;
    private readonly ProviderStage _provider;
    private readonly GitRunner _gitRunner;
    private readonly GitChangeSource _git;
    private readonly ResultReader _results;
    private readonly IHistoryStoreFactory _history;
    private readonly Func<Uri?, HttpClient> _backfillHttp;
    private readonly TimeProvider _time;
    private readonly BackfillLimits _limits;
    private readonly List<Diagnostic> _raised = [];
    private MessageScrubber _scrubber;

    /// <param name="cli">Where to write, the workspace, the verbose log.</param>
    /// <param name="provider">The provider stage.</param>
    /// <param name="gitRunner">Runs git: the repo root, <c>HEAD</c>, the XPD011 listing, the ref check.</param>
    /// <param name="git">Reads <c>.xping.yml</c> at <c>HEAD</c>.</param>
    /// <param name="results">Reads each fetched job's results: the session, TRX and JUnit importers.</param>
    /// <param name="history">Opens the store for writing.</param>
    /// <param name="backfillHttp">
    /// Creates the backfill HTTP client (§7.4) for the provider's API URL, once per backfill; the
    /// pipeline disposes it.
    /// </param>
    /// <param name="time">The clock: the range, <c>recordedAt</c> and the stage times.</param>
    /// <param name="limits">One batch's limits; the defaults but in tests.</param>
    public BackfillPipeline(
        CliContext cli,
        ProviderStage provider,
        GitRunner gitRunner,
        GitChangeSource git,
        ResultReader results,
        IHistoryStoreFactory history,
        Func<Uri?, HttpClient> backfillHttp,
        TimeProvider time,
        BackfillLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(cli);
        _cli = cli;
        _provider = provider;
        _gitRunner = gitRunner;
        _git = git;
        _results = results;
        _history = history;
        _backfillHttp = backfillHttp;
        _time = time;
        _limits = limits ?? new BackfillLimits();
        _scrubber = Scrubber(null);
    }

    /// <summary>The pipeline over <paramref name="cli"/>'s services, as the command runs it.</summary>
    /// <param name="cli">The CLI context.</param>
    /// <returns>The pipeline.</returns>
    public static BackfillPipeline Create(CliContext cli)
    {
        ArgumentNullException.ThrowIfNull(cli);
        GitRunner git = new();
        return new BackfillPipeline(
            cli,
            new ProviderStage(cli),
            git,
            new GitChangeSource(git),
            cli.Results.Reader(),
            cli.History,
            apiUrl => BackfillHttpClient.Create(apiUrl, cli.Log),
            cli.Time);
    }

    /// <summary>Every diagnostic raised so far, in order, as printed.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics => _raised;

    /// <summary>Runs <c>backfill</c> (§4–§8).</summary>
    /// <param name="options">The command's options.</param>
    /// <param name="cancellationToken">Stops the run at once: the pending batch is not flushed (§5.3).</param>
    /// <returns>The exit code: 0, 2, or 70 for an unexpected exception (§8).</returns>
    /// <exception cref="OperationCanceledException">Cancelled.</exception>
    public async Task<int> RunAsync(BackfillOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);

        // §4.6: "now" is read once.
        DateTimeOffset now = _time.GetUtcNow();
        StageClock clock = new(_time, now);
        try
        {
            return await BackfillAsync(options, clock, now, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // §8, as Spec 040 §6.3: type and message on stderr, scrubbed; the stack trace to the verbose log.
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

    private async Task<int> BackfillAsync(BackfillOptions options, StageClock clock, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // §4.1: detection and reads; the job's tokens are known to redaction before anything is written.
        ProviderResolution resolution = clock.Run(CheckStages.Provider, () => _provider.Read(options.Provider));
        _scrubber = Scrubber(null);
        RaiseAll(resolution.Diagnostics);
        if (resolution.IsAmbiguous)
            return ExitCodes.InputError;

        bool providerNone = options.Provider == ProviderChoice.None;
        if (resolution.Context is not { } read || resolution.Adapter is not { } adapter)
        {
            Raise(WriteGate.Check(null, providerNone, Command)!);
            return ExitCodes.InputError;
        }

        (ProviderContext context, IReadOnlyList<Diagnostic> lookups) = await clock.RunAsync(
                CheckStages.Provider, () => _provider.CompleteAsync(read, resolution.Api, ContextNeeds.DefaultBranch, cancellationToken))
            .ConfigureAwait(false);
        RaiseAll(lookups);

        // §4.2: before the config, so a backfill step in a PR job stops on the first line.
        if (WriteGate.Check(context, providerNone, Command) is { } refused)
        {
            Raise(refused);
            return ExitCodes.InputError;
        }

        // §4.3.
        if (clock.Run(CheckStages.Git, () => ReadConfig(options, context, cancellationToken)) is not { } setup)
            return ExitCodes.InputError;

        // §4.4: the client is created per backfill, so its log handler knows this provider's API URL.
        using HttpClient http = _backfillHttp(context.ApiUrl);
        BackfillSourceResult created = adapter.CreateBackfillSource(context, resolution.Secrets, http, _time, options.SourceOptions);
        if (created.Source is not { } source)
        {
            Raise(Unavailable(created.Reason, context, options.SourceOptions));
            return ExitCodes.InputError;
        }

        // §4.5–§4.9.
        return await WriteAsync(resolution with { Context = context }, context, setup, source, options, clock, now, cancellationToken)
            .ConfigureAwait(false);
    }

    // §4.3: the repo root, .xping.yml at HEAD, history.ref and its guard. Null after an exit-2 error.
    private Setup? ReadConfig(BackfillOptions options, ProviderContext context, CancellationToken cancellationToken)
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
                DiagnosticCodes.WorkspaceUnavailable, "The current directory is not in a git repository. Run `xping backfill` inside the clone."));
            return null;
        }

        _scrubber = Scrubber(root);
        if (HeadConfig.ResolveHead(_gitRunner, root, cancellationToken) is not { } head)
        {
            Raise(DiagnosticCodes.Create(DiagnosticCodes.WorkspaceUnavailable, "HEAD is not a commit: there is no .xping.yml to read."));
            return null;
        }

        RaiseAll(HeadConfig.IgnoredFiles(_gitRunner, root, head, allowFetch: true, cancellationToken));
        (XpingConfig? config, IReadOnlyList<Diagnostic> diagnostics) = HeadConfig.Read(_git, root, head, allowFetch: true, cancellationToken);
        RaiseAll(diagnostics);
        if (config is null)
            return null;

        // §4.3: only the history section; on the default branch both sides are one file (Spec 005 §10).
        HistoryConfig history = ConfigSides.Single(config).History;
        string historyRef = ConfigPrecedence.HistoryRef(options.HistoryRef, history);
        if (HistoryRefs.Check(_gitRunner, context, historyRef, root, cancellationToken) is { } refused)
        {
            Raise(refused);
            return null;
        }

        return new Setup(root, historyRef, history);
    }

    // §4.5–§4.9: open, read, walk, append in batches, report.
    private async Task<int> WriteAsync(
        ProviderResolution provider,
        ProviderContext context,
        Setup setup,
        IBackfillSource source,
        BackfillOptions options,
        StageClock clock,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        string historyRef = setup.HistoryRef;
        HistoryStoreOpening opening = _history.OpenForWrite(provider, historyRef, setup.Root, cancellationToken);
        if (opening.Refusal is { } refusal)
        {
            // The gate and the guard already passed: anything but a missing remote is a bug.
            if (refusal.Kind != HistoryRefusalKind.NoRemote)
                throw new InvalidOperationException($"The history store was refused after the gate: {refusal.Message}");
            Raise(WriteRefusals.NoRemote(refusal.Message));
            return ExitCodes.InputError;
        }

        IHistoryStore store = opening.Store ?? throw new InvalidOperationException("The history store factory opened no store.");
        long started = clock.Start(CheckStages.History);
        string? temp = null;
        Head head = Head.Empty;
        try
        {
            // §4.5.
            if (await ReadHeadAsync(store, historyRef, cancellationToken).ConfigureAwait(false) is not { } read)
                return ExitCodes.InputError;
            head = read;
            if (head.Compacted)
            {
                Raise(DiagnosticCodes.Create(
                    DiagnosticCodes.BackfillIntoCompactedHistory,
                    $"History on {WriteRefusals.Code(historyRef)} is already compacted: backfilled runs fold as late runs, "
                    + "so \"runs since last failure\" can be a lower bound (Spec 006 §7.3)."));
            }

            // §4.6.
            DateTimeOffset since = options.Since ?? now.AddDays(-ConfigPrecedence.RetainDays(null, setup.History));
            if (head.PrunedBefore is { } pruned && pruned > since)
                since = pruned;
            DateTimeOffset until = now - HistoryCompaction.SettleTime;
            if (since >= until)
            {
                DiagnosticPrinter.WriteLine(_cli.Output, $"Nothing to backfill: no time between {Time(since)} and {Time(until)}.");
                return ExitCodes.Success;
            }

            temp = Directory.CreateTempSubdirectory("xping-backfill-").FullName;
            Walk walk = new(this, store, source, context, setup, options, head, since, until, temp);
            return await walk.RunAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (HistoryStoreException ex)
        {
            // §4.5: the tip fetch uses the writer credential, so a bad token fails here first.
            if (WriteRefusals.For(ex, historyRef, Command, head.LooksLikeHistory) is { } setupFailure)
            {
                Raise(setupFailure);
                return ExitCodes.InputError;
            }

            Raise(Stopped($"Backfill stopped: {WriteRefusals.TransientCause(ex.Failure)}; {Again}."));
            return ExitCodes.Success;
        }
        finally
        {
            clock.AddSince(CheckStages.History, started);
            if (temp is not null)
                DeleteFolder(temp);

            // XPD044: the server sent the whole tip.
            if (store is GitHistoryStore git)
                RaiseAll(git.Diagnostics);
            if (store is IAsyncDisposable disposable)
                await disposable.DisposeAsync().ConfigureAwait(false);
        }
    }

    // §4.5: meta.json, state.json and the runs listing. Null after an exit-2 refusal.
    private async Task<Head?> ReadHeadAsync(IHistoryStore store, string historyRef, CancellationToken cancellationToken)
    {
        if (await store.OpenAsync(cancellationToken).ConfigureAwait(false) is not { } snapshot)
            return Head.Empty;

        IReadOnlyList<string> runs = snapshot.List(HistoryPaths.Runs);
        bool looksLikeHistory = runs.Count > 0 || snapshot.List(HistoryPaths.Stats).Count > 0;
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> files = await snapshot
            .ReadManyAsync([HistoryPaths.Meta, HistoryPaths.State], cancellationToken)
            .ConfigureAwait(false);

        // Refused here, though the append would refuse it too, so nothing is fetched first.
        if (!files.TryGetValue(HistoryPaths.Meta, out ReadOnlyMemory<byte> metaBytes))
        {
            Raise(WriteRefusals.NotHistory(historyRef, Command, looksLikeHistory));
            return null;
        }

        HistoryRead<HistoryMeta> meta = HistoryJson.ReadMeta(metaBytes, HistoryPaths.Meta);
        if (meta.Status == HistoryReadStatus.NewerMajor)
        {
            Raise(meta.Diagnostic!);
            Raise(WriteRefusals.NewerHistory(historyRef, Command));
            return null;
        }

        if (meta.Status == HistoryReadStatus.Invalid)
        {
            Raise(meta.Diagnostic!);
            Raise(WriteRefusals.InvalidMeta(historyRef, Command));
            return null;
        }

        IReadOnlySet<(string, string)> inHistory = BackfillRuns.InHistory(runs);
        if (!files.TryGetValue(HistoryPaths.State, out ReadOnlyMemory<byte> stateBytes))
            return new Head(inHistory, [], null, Compacted: false, looksLikeHistory);

        HistoryRead<StatsState> state = HistoryJson.ReadState(stateBytes, HistoryPaths.State);
        switch (state.Status)
        {
            case HistoryReadStatus.NewerMajor:
                Raise(state.Diagnostic!);
                Raise(WriteRefusals.NewerHistory(historyRef, Command));
                return null;
            case HistoryReadStatus.Invalid:
                // Without prunedBefore, runs retention already folded could be written again and count twice.
                Raise(state.Diagnostic!);
                Raise(WriteRefusals.Refused(
                    $"History on {WriteRefusals.Code(historyRef)} has an invalid {HistoryPaths.State}; {Command} writes nothing into it."));
                return null;
            default:
                StatsState value = state.Value!;
                return new Head(
                    inHistory,
                    [.. value.Aliases.Select(alias => new RunAlias(alias.From, alias.To))],
                    value.PrunedBefore,
                    Compacted: value.Folded.Count > 0,
                    looksLikeHistory);
        }
    }

    private static Diagnostic Unavailable(BackfillUnavailableReason reason, ProviderContext context, BackfillSourceOptions options)
    {
        string provider = ProviderDetection.DisplayName(context.Provider);
        string message = reason switch
        {
            BackfillUnavailableReason.NoToken =>
                $"backfill reads past runs with {TokenVariable(context.Provider)}, which is not set: {Permission(context.Provider)}.",
            BackfillUnavailableReason.UnsupportedRepository =>
                $"backfill can't read past runs of this repository: {(context.RepositoryOnProvider ? $"the {provider} API URL is unknown" : $"it isn't hosted by {provider}")}.",
            BackfillUnavailableReason.OptionNotSupported =>
                $"backfill option {(options.Artifacts.Count > 0 ? "--artifact" : "--workflow")} applies to {ProviderDetection.DisplayName(SessionCiProvider.GitHub)} only.",
            _ => $"backfill isn't available for {provider} yet.",
        };
        return DiagnosticCodes.Create(DiagnosticCodes.BackfillUnavailable, message);
    }

    // Spec 008 §4's Tokens.Api variable.
    private static string TokenVariable(SessionCiProvider provider) => provider switch
    {
        SessionCiProvider.GitLab => "XPING_GITLAB_TOKEN",
        SessionCiProvider.AzureDevOps => "SYSTEM_ACCESSTOKEN",
        _ => "GITHUB_TOKEN",
    };

    // The permission text of each source spec (Spec 053 §7, 054 §7, 055 §7).
    private static string Permission(SessionCiProvider provider) => provider switch
    {
        SessionCiProvider.GitLab =>
            "set `XPING_GITLAB_TOKEN` in the backfill job to a project access token with the `read_api` scope and at least the Reporter role "
            + "(Guests can't download artifacts of a private project)",
        SessionCiProvider.AzureDevOps =>
            "map `SYSTEM_ACCESSTOKEN` into the backfill step; the build service needs \"View builds\" and \"View test runs\" on the project "
            + "and \"Read\" on the repository",
        _ => "map `GITHUB_TOKEN` into the backfill step with `actions: read` and `contents: read`",
    };

    private static Diagnostic Stopped(string message) => DiagnosticCodes.Create(DiagnosticCodes.BackfillStopped, message);

    private static string Time(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string Day(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Count(int count, string noun) =>
        count.ToString(CultureInfo.InvariantCulture) + " " + noun + (count == 1 ? string.Empty : "s");

    private static void DeleteFolder(string path)
    {
        try
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A file still held open (an antivirus scan on Windows) must not fail the backfill; the
            // system's temp cleanup removes it later.
        }
    }

    private MessageScrubber Scrubber(string? root) => new(
        root ?? _cli.Workspace.CurrentDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Redaction.Snapshot());

    // §4.9: each diagnostic on stderr once, as it is raised; scrubbed, as record's (Spec 040 §4.9).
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

    private void Print(string line) => DiagnosticPrinter.WriteLine(_cli.Output, line);

    [LoggerMessage(Level = LogLevel.Information, Message = "stage {Stage} {Milliseconds} ms")]
    private static partial void LogStage(ILogger logger, string stage, string milliseconds);

    [LoggerMessage(Level = LogLevel.Information, Message = "internal error: {Detail}")]
    private static partial void LogInternalError(ILogger logger, string detail);

    [LoggerMessage(Level = LogLevel.Information, Message = "run {RunId}: {Outcome}")]
    private static partial void LogRun(ILogger logger, string runId, string outcome);

    [LoggerMessage(Level = LogLevel.Information, Message = "run {RunId} job {JobAttempt}: {Detail}")]
    private static partial void LogJob(ILogger logger, string runId, string jobAttempt, string detail);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Path} is already in history; not written")]
    private static partial void LogAlreadyExists(ILogger logger, string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Path} has an approximate environment key {Key}")]
    private static partial void LogApproximate(ILogger logger, string path, string key);

    /// <summary>What §4.3 found.</summary>
    private sealed record Setup(string Root, string HistoryRef, HistoryConfig History);

    /// <summary>What §4.5 read.</summary>
    private sealed record Head(
        IReadOnlySet<(string CommitSha, string RunId)> InHistory,
        HashSet<RunAlias> Aliases,
        DateTimeOffset? PrunedBefore,
        bool Compacted,
        bool LooksLikeHistory)
    {
        public static Head Empty { get; } = new(new HashSet<(string, string)>(), [], null, Compacted: false, LooksLikeHistory: false);
    }

    /// <summary>One projected run file.</summary>
    private sealed record Projected(string Path, RunFile File, byte[] Content, bool Approximate);

    /// <summary>A run whose files wait in the batch.</summary>
    private sealed record PendingRun(BackfillRun Run, IReadOnlyList<Projected> Files)
    {
        public (string, string) Key => (Run.Run.CommitSha!, Run.Run.RunId!);

        public long Bytes => Files.Sum(file => (long)file.Content.Length);

        public DateTimeOffset StartedAt => Files.Min(file => file.File.Run.StartedAt);
    }

    /// <summary>Why a run was skipped with XPD080 (§11).</summary>
    private enum SkipReason
    {
        Invalid,
        FetchFailed,
        ImportFailed,
        ProjectionRefused,
        TooLarge,
    }

    /// <summary>What importing one run gave (§4.7 steps 4–8).</summary>
    private sealed record RunImport(IReadOnlyList<Projected> Files, SkipReason? Skipped, string? Detail, bool SettleTime, bool Expired)
    {
        public static RunImport Skip(SkipReason reason, string detail) => new([], reason, detail, SettleTime: false, Expired: false);
    }

    /// <summary>One walk over the listed runs (§4.7–§4.9): the counts, the batch and the stop.</summary>
    private sealed class Walk(
        BackfillPipeline pipeline,
        IHistoryStore store,
        IBackfillSource source,
        ProviderContext context,
        Setup setup,
        BackfillOptions options,
        Head head,
        DateTimeOffset since,
        DateTimeOffset until,
        string temp)
    {
        private readonly HashSet<(string, string)> _known = [.. head.InHistory];
        private readonly List<PendingRun> _batch = [];
        private readonly List<(string RunId, SkipReason Reason)> _skipped = [];
        private int _added;
        private int _inHistory;
        private int _withoutResults;
        private int _expired;
        private int _settling;
        private int _approximate;
        private int _jobs;
        private int _batchFiles;
        private long _batchBytes;

        private string Provider => ProviderDetection.DisplayName(context.Provider);

        private ILogger Log => pipeline._cli.Log;

        public async Task<int> RunAsync(CancellationToken cancellationToken)
        {
            // §4.7: the listing is read to the end first, then walked oldest first.
            List<BackfillRun> listed = [];
            BackfillSourceException? stop = null;
            try
            {
                await foreach (BackfillRun run in source
                    .ListRunsAsync(new BackfillQuery(context.DefaultBranch!, since, until), cancellationToken)
                    .ConfigureAwait(false))
                {
                    listed.Add(run);
                }
            }
            catch (BackfillSourceException ex)
            {
                stop = ex;
            }

            if (stop is null && listed.Count == 0)
            {
                pipeline.Print(
                    $"Nothing to backfill: the provider lists no default-branch run between {Time(since)} and {Time(until)}.");
                return ExitCodes.Success;
            }

            bool maxRunsReached = false;
            Diagnostic? pushStop = null;
            for (int i = stop is null ? listed.Count - 1 : -1; i >= 0; i--)
            {
                cancellationToken.ThrowIfCancellationRequested();
                BackfillRun run = listed[i];
                if (BackfillRuns.Check(run, context, since, until) is { } invalid)
                {
                    Skip(run, SkipReason.Invalid, invalid);
                    continue;
                }

                if (_known.Contains((run.Run.CommitSha!, run.Run.RunId!)))
                {
                    _inHistory++;
                    LogRun(Log, run.Run.RunId!, "already in history");
                    continue;
                }

                // Step 3: added runs only, flushed or pending.
                if (options.MaxRuns is { } max && _added + _batch.Count >= max)
                {
                    maxRunsReached = true;
                    break;
                }

                RunImport import;
                try
                {
                    import = await ImportAsync(run, cancellationToken).ConfigureAwait(false);
                }
                catch (BackfillSourceException ex)
                {
                    stop = ex;
                    break;
                }

                if (await AddAsync(run, import, cancellationToken).ConfigureAwait(false) is { } failure)
                {
                    if (failure.SetupFailure)
                        return ExitCodes.InputError;
                    pushStop = failure.Diagnostic;
                    break;
                }
            }

            // §5.3: the batch is flushed before a stop is reported; a cancel never gets here.
            if (pushStop is null && await FlushAsync(cancellationToken).ConfigureAwait(false) is { } last)
            {
                if (last.SetupFailure)
                    return ExitCodes.InputError;
                pushStop = last.Diagnostic;
            }

            // A refused token outranks a lost push: a rerun can't fix it, so it is
            // reported and decides the exit code even when the final flush also failed.
            bool denied = stop?.Failure == BackfillSourceFailure.Denied;
            string? stopCause = null;
            if (pushStop is not null)
            {
                pipeline.Raise(pushStop);
                stopCause = "XPD081";
            }

            if (stop is not null && (pushStop is null || denied))
            {
                pipeline.Raise(SourceStop(stop));
                stopCause = denied ? "XPD079" : "XPD081";
            }
            else if (pushStop is null && maxRunsReached)
            {
                stopCause = $"--max-runs {options.MaxRuns!.Value.ToString(CultureInfo.InvariantCulture)} reached";
            }

            Report(stopCause);
            return denied ? ExitCodes.InputError : ExitCodes.Success;
        }

        // §4.7 steps 4–8.
        private async Task<RunImport> ImportAsync(BackfillRun run, CancellationToken cancellationToken)
        {
            IReadOnlyList<BackfillJob> jobs = await source.ListJobsAsync(run, cancellationToken).ConfigureAwait(false);
            if (BackfillRuns.CheckJobs(run, jobs, since) is { } invalid)
                return RunImport.Skip(SkipReason.Invalid, invalid);
            if (BackfillRuns.InSettleTime(jobs, until))
                return new RunImport([], null, null, SettleTime: true, Expired: false);

            List<Projected> files = [];
            HashSet<string> paths = new(StringComparer.Ordinal);
            bool expired = false;
            foreach (BackfillJob job in jobs)
            {
                string directory = Path.Combine(temp, (++_jobs).ToString(CultureInfo.InvariantCulture));
                Directory.CreateDirectory(directory);
                try
                {
                    BackfillFetch fetch = await source.FetchAsync(job, directory, cancellationToken).ConfigureAwait(false);
                    if (Log.IsEnabled(LogLevel.Information))
                    {
                        string detail = $"fetch {fetch.State}" + (fetch.Reason is { } why ? ": " + Redaction.Scrub(why) : string.Empty);
                        LogJob(Log, run.Run.RunId!, job.JobAttempt, detail);
                    }
                    switch (fetch.State)
                    {
                        case BackfillFetchState.NoResults:
                            continue;
                        case BackfillFetchState.Expired:
                            expired = true;
                            continue;
                        case BackfillFetchState.Failed:
                            return RunImport.Skip(SkipReason.FetchFailed, fetch.Reason ?? "the job's results couldn't be read");
                    }

                    (IReadOnlyList<Projected> jobFiles, RunImport? skipped) =
                        await ImportJobAsync(run, job, directory, cancellationToken).ConfigureAwait(false);
                    if (skipped is not null)
                        return skipped;

                    // Two jobs with one key and attempt write one path: the first in job order is kept.
                    foreach (Projected file in jobFiles)
                    {
                        if (paths.Add(file.Path))
                            files.Add(file);
                        else if (Log.IsEnabled(LogLevel.Information))
                        {
                            string detail = $"{file.Path} is another job's path too; the first job's file is kept";
                            LogJob(Log, run.Run.RunId!, job.JobAttempt, detail);
                        }
                    }
                }
                finally
                {
                    DeleteFolder(directory);
                }
            }

            return new RunImport([.. files.OrderBy(file => file.Path, StringComparer.Ordinal)], null, null, SettleTime: false, expired);
        }

        // §4.7 steps 6–7 for one fetched job.
        private async Task<(IReadOnlyList<Projected> Files, RunImport? Skipped)> ImportJobAsync(
            BackfillRun run, BackfillJob job, string directory, CancellationToken cancellationToken)
        {
            SessionEnvironment built = BackfillRuns.Environment(job);
            RunContext block = run.Run with { RunAttempt = job.RunAttempt };

            // A literal folder: a walk (Spec 023 §4.2.1), no patterns, no identity scan.
            ResultListing listing = await pipeline._results
                .ListAsync(new ResultPatterns([directory], directory, FromCommandLine: true), directory, null, block, cancellationToken)
                .ConfigureAwait(false);
            ImportContext import = new(block, built, setup.Root, pipeline._time, Fingerprints: null);
            ResultRead read = await pipeline._results.ImportAsync(listing, import, cancellationToken).ConfigureAwait(false);

            // Import diagnostics go to the verbose log only: thousands of jobs would flood stderr.
            if (Log.IsEnabled(LogLevel.Information))
            {
                foreach (Diagnostic diagnostic in read.Diagnostics)
                {
                    string detail = $"{diagnostic.Code} {pipeline._scrubber.Scrub(diagnostic).Message}";
                    LogJob(Log, run.Run.RunId!, job.JobAttempt, detail);
                }
            }

            // A walk turns a broken file into a warning (XPD041); here it costs the run, so a
            // truncated report never becomes a partial run. So does a damaged capture group (XPD033).
            if (read.HasErrors
                || read.Files.Any(file => file.State == Evidence.Results.ResultFileState.Failed)
                || read.Diagnostics.Any(diagnostic => diagnostic.Code is DiagnosticCodes.ResultFileSkipped or DiagnosticCodes.StoredSessionUnreadable))
            {
                return ([], RunImport.Skip(SkipReason.ImportFailed, $"job {job.JobAttempt} has a result file that couldn't be imported"));
            }

            if (read.Inputs.Count == 0)
                return ([], null);

            RunAssembly assembly = RunAssembler.Assemble(read.Inputs);
            if (Log.IsEnabled(LogLevel.Information))
            {
                foreach (Diagnostic diagnostic in assembly.Diagnostics)
                {
                    string detail = $"{diagnostic.Code} {pipeline._scrubber.Scrub(diagnostic).Message}";
                    LogJob(Log, run.Run.RunId!, job.JobAttempt, detail);
                }
            }

            RunProjectionOptions projection = new()
            {
                Producer = new HistoryProducer(ProducerInfo.XpingName, XpingApp.InformationalVersion),
                Job = new RunJob(job.JobAttempt, job.JobStartedAt, job.AttemptStartedAt ?? run.RunStartedAt),
                RunAttempt = job.RunAttempt,
                RecordedAt = pipeline._time.GetUtcNow(),
                Backfilled = true,
                FailureMessages = setup.History.FailureMessages,
                StoredAliases = head.Aliases,
            };

            List<Projected> files = [];
            foreach (EnvironmentRun environment in assembly.Run.Environments)
            {
                RunProjectionResult result = RunProjection.Project(environment, projection);
                if (!result.Succeeded)
                    return ([], RunImport.Skip(SkipReason.ProjectionRefused, $"job {job.JobAttempt}: {result.Refusal}"));

                RunFile file = result.File;
                string path = RunFileNames.Path(file);
                if (file.Tests.Count == 0)
                {
                    if (Log.IsEnabled(LogLevel.Information))
                    {
                        string detail = $"{path} has no test to write; dropped";
                        LogJob(Log, run.Run.RunId!, job.JobAttempt, detail);
                    }
                    continue;
                }

                byte[] content;
                try
                {
                    content = HistoryJson.Write(file);
                }
                catch (HistoryWriteException)
                {
                    return ([], RunImport.Skip(SkipReason.TooLarge, $"{path} would be over 64 MiB"));
                }

                // §6: results that took the built environment, where the source couldn't rebuild every part.
                bool approximate = string.Equals(file.Environment.Key, built.Key, StringComparison.Ordinal)
                    && (!job.KeyIsExact || built.Job is null);
                files.Add(new Projected(path, file, content, approximate));
            }

            return (files, null);
        }

        // §4.7 step 8 and §4.8: counts the run, or puts it in the batch. A failure stops the walk.
        private async Task<FlushFailure?> AddAsync(BackfillRun run, RunImport import, CancellationToken cancellationToken)
        {
            string runId = run.Run.RunId!;
            if (import.Skipped is { } reason)
            {
                Skip(run, reason, import.Detail!);
                return null;
            }

            if (import.SettleTime)
            {
                _settling++;
                LogRun(Log, runId, "in settle time");
                return null;
            }

            if (import.Files.Count == 0)
            {
                if (import.Expired)
                    _expired++;
                else
                    _withoutResults++;
                LogRun(Log, runId, import.Expired ? "expired" : "without results");
                return null;
            }

            PendingRun pending = new(run, import.Files);
            long bytes = pending.Bytes;
            if (pending.Files.Count > pipeline._limits.MaxFiles || bytes > pipeline._limits.MaxBytes)
            {
                Skip(run, SkipReason.TooLarge, "its files are over one append's limits");
                return null;
            }

            if (_batchFiles + pending.Files.Count > pipeline._limits.MaxFiles || _batchBytes + bytes > pipeline._limits.MaxBytes)
            {
                if (await FlushAsync(cancellationToken).ConfigureAwait(false) is { } failure)
                    return failure;
            }

            _batch.Add(pending);
            _known.Add(pending.Key);
            _batchFiles += pending.Files.Count;
            _batchBytes += bytes;
            if (Log.IsEnabled(LogLevel.Information))
            {
                string outcome = $"{Count(pending.Files.Count, "run file")} pending";
                LogRun(Log, runId, outcome);
            }

            return _batch.Count >= pipeline._limits.BatchRuns ? await FlushAsync(cancellationToken).ConfigureAwait(false) : null;
        }

        // §4.8: one append for the batch, after dropping runs that landed meanwhile (§4.5).
        private async Task<FlushFailure?> FlushAsync(CancellationToken cancellationToken)
        {
            if (_batch.Count == 0)
                return null;

            PendingRun[] runs = [.. _batch];
            _batch.Clear();
            _batchFiles = 0;
            _batchBytes = 0;
            try
            {
                if (!options.DryRun)
                {
                    if (await store.OpenAsync(cancellationToken).ConfigureAwait(false) is { } fresh)
                    {
                        IReadOnlySet<(string, string)> now = BackfillRuns.InHistory(fresh.List(HistoryPaths.Runs));
                        PendingRun[] landed = [.. runs.Where(run => now.Contains(run.Key))];
                        foreach (PendingRun run in landed)
                            LogRun(Log, run.Run.Run.RunId!, "landed in history during the backfill; dropped");
                        _inHistory += landed.Length;
                        runs = [.. runs.Where(run => !now.Contains(run.Key))];
                    }

                    if (runs.Length == 0)
                        return null;
                }

                Projected[] files = [.. runs.SelectMany(run => run.Files).OrderBy(file => file.Path, StringComparer.Ordinal)];
                HashSet<string> added = new(StringComparer.Ordinal);
                if (options.DryRun)
                {
                    added.UnionWith(files.Select(file => file.Path));
                }
                else
                {
                    IReadOnlyList<AppendResult> results = await store
                        .AppendRunsAsync([.. files.Select(file => KeyValuePair.Create(file.Path, (ReadOnlyMemory<byte>)file.Content))], cancellationToken)
                        .ConfigureAwait(false);
                    for (int i = 0; i < files.Length; i++)
                    {
                        if (results[i] == AppendResult.Added)
                            added.Add(files[i].Path);
                        else
                            LogAlreadyExists(Log, files[i].Path);
                    }
                }

                Report(runs, added);
                return null;
            }
            catch (HistoryStoreException ex)
            {
                if (WriteRefusals.For(ex, setup.HistoryRef, Command, head.LooksLikeHistory || _added > 0) is { } setupFailure)
                {
                    pipeline.Raise(setupFailure);
                    return new FlushFailure(true, null);
                }

                return new FlushFailure(false, Stopped($"Backfill stopped: {WriteRefusals.TransientCause(ex.Failure)}; {Again}."));
            }
        }

        // §4.9: one line per batch. A run is added when any of its paths is.
        private void Report(PendingRun[] runs, HashSet<string> added)
        {
            List<PendingRun> addedRuns = [];
            int files = 0;
            foreach (PendingRun run in runs)
            {
                Projected[] own = [.. run.Files.Where(file => added.Contains(file.Path))];
                if (own.Length == 0)
                {
                    _inHistory++;
                    continue;
                }

                addedRuns.Add(run);
                files += own.Length;
                foreach (Projected file in own.Where(file => file.Approximate))
                {
                    _approximate++;
                    LogApproximate(Log, file.Path, file.File.Environment.Key);
                }
            }

            _added += addedRuns.Count;
            if (addedRuns.Count == 0)
                return;

            string verb = options.DryRun ? "Would add" : "Added";
            pipeline.Print(
                $"{verb} {Count(addedRuns.Count, "run")} ({Count(files, "run file")}) started "
                + $"{Day(addedRuns.Min(run => run.StartedAt))} to {Day(addedRuns.Max(run => run.StartedAt))}.");
        }

        // §4.9's summary, after XPD080 and XPD083.
        private void Report(string? stopCause)
        {
            if (_skipped.Count > 0)
                pipeline.Raise(NotBackfilled());
            if (_approximate > 0)
            {
                pipeline.Raise(DiagnosticCodes.Create(
                    DiagnosticCodes.BackfillKeyApproximate,
                    $"{Count(_approximate, "run file")} {(_approximate == 1 ? "has" : "have")} an environment key the provider's API couldn't fully rebuild; "
                    + "their baselines may not match runs recorded by record (Spec 052 §6)."));
            }

            List<string> counts = [options.DryRun ? $"{Count(_added, "run")} would be added" : $"{Count(_added, "run")} added"];
            AddCount(counts, _inHistory, "already in history");
            AddCount(counts, _withoutResults, "without results");
            AddCount(counts, _expired, "expired");
            AddCount(counts, _settling, "in settle time");
            AddCount(counts, _skipped.Count, "not imported (XPD080)");
            string list = string.Join(", ", counts);
            pipeline.Print(stopCause is null
                ? $"Backfill done: {list}."
                : $"Backfill stopped ({stopCause}): {list}; {Again}.");
            if (options.DryRun)
                pipeline.Print("Dry run: nothing written.");
        }

        private static void AddCount(List<string> counts, int count, string what)
        {
            if (count > 0)
                counts.Add(count.ToString(CultureInfo.InvariantCulture) + " " + what);
        }

        private Diagnostic NotBackfilled()
        {
            string perReason = string.Join(
                ", ",
                Enum.GetValues<SkipReason>()
                    .Select(reason => (Reason: reason, Count: _skipped.Count(skip => skip.Reason == reason)))
                    .Where(group => group.Count > 0)
                    .Select(group => $"{group.Count.ToString(CultureInfo.InvariantCulture)} {ReasonName(group.Reason)}"));
            string named = string.Join(
                ", ", _skipped.Take(NamedRuns).Select(skip => $"{WriteRefusals.Code(skip.RunId)} ({ReasonName(skip.Reason)})"));
            string more = _skipped.Count > NamedRuns
                ? $" and {(_skipped.Count - NamedRuns).ToString(CultureInfo.InvariantCulture)} more"
                : string.Empty;
            return DiagnosticCodes.Create(
                DiagnosticCodes.RunsNotBackfilled,
                $"{Count(_skipped.Count, "run")} not backfilled ({perReason}): {named}{more}. The next backfill tries them again; --verbose says why.");
        }

        private static string ReasonName(SkipReason reason) => reason switch
        {
            SkipReason.Invalid => "invalid",
            SkipReason.FetchFailed => "fetch failed",
            SkipReason.ImportFailed => "import failed",
            SkipReason.ProjectionRefused => "projection refused",
            _ => "too large",
        };

        private void Skip(BackfillRun run, SkipReason reason, string detail)
        {
            string runId = run.Run.RunId ?? "(none)";
            _skipped.Add((runId, reason));
            if (Log.IsEnabled(LogLevel.Information))
            {
                string outcome = $"{ReasonName(reason)}: {Redaction.Scrub(detail)}";
                LogRun(Log, runId, outcome);
            }
        }

        // §5.3: XPD081 for a stop a rerun fixes; XPD079 for a refused token.
        private Diagnostic SourceStop(BackfillSourceException ex)
        {
            string detail = ex.Message.TrimEnd().TrimEnd('.');
            return ex.Failure switch
            {
                BackfillSourceFailure.Denied => DiagnosticCodes.Create(
                    DiagnosticCodes.BackfillUnavailable,
                    $"backfill can't read past runs: {Provider} refused the token ({detail}); {Permission(context.Provider)}."),
                BackfillSourceFailure.RateLimited => Stopped(
                    $"Backfill stopped: {Provider} rate limit{(ex.RetryAt is { } at ? " until " + Time(at) : string.Empty)}; {Again}."),
                _ => Stopped($"Backfill stopped: {Provider} can't be reached ({detail}); {Again}."),
            };
        }
    }

    /// <summary>A flush that failed: a setup failure (exit 2, already raised), or a lost push (XPD081, to raise).</summary>
    private sealed record FlushFailure(bool SetupFailure, Diagnostic? Diagnostic);
}
