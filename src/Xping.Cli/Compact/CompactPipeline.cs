// SPDX-License-Identifier: MIT
// Copyright (c) Xping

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
using Xping.History;
using Xping.History.Fold;
using Xping.History.Git;
using Xping.History.Model;
using Xping.History.Serialization;
using Xping.History.Stores;
using Xping.History.Verification;
using Xping.Providers;

namespace Xping.Cli.Compact;

/// <summary>
/// <c>xping compact</c> (Spec 041 §4–§6): from the provider to one compaction commit on the history
/// branch, after verifying the history up to the snapshot it compacts. The first stage that ends in a
/// stopping error stops it.
/// </summary>
internal sealed partial class CompactPipeline
{
    /// <summary>The command, as the shared refusals name it.</summary>
    public const string Command = "compact";

    private const string RepairHint = "see docs/reference/history.md#repairing-history";

    private readonly CliContext _cli;
    private readonly ProviderStage _provider;
    private readonly GitRunner _gitRunner;
    private readonly GitChangeSource _git;
    private readonly IHistoryStoreFactory _history;
    private readonly IHistoryVerifier _verifier;
    private readonly TimeProvider _time;
    private readonly List<Diagnostic> _raised = [];
    private MessageScrubber _scrubber;

    /// <param name="cli">Where to write, the workspace, the verbose log.</param>
    /// <param name="provider">The provider stage.</param>
    /// <param name="gitRunner">Runs git: the repo root, <c>HEAD</c>, the XPD011 listing, the ref check.</param>
    /// <param name="git">Reads <c>.xping.yml</c> at <c>HEAD</c>.</param>
    /// <param name="history">Opens the store for writing.</param>
    /// <param name="verifier">Verifies the history up to the snapshot (§4.5).</param>
    /// <param name="time">The clock: the settle time, retention, verification and the stage times.</param>
    // TODO(spec 087): BadgeStage joins the constructor with §4.6.1's badge stage.
    public CompactPipeline(
        CliContext cli,
        ProviderStage provider,
        GitRunner gitRunner,
        GitChangeSource git,
        IHistoryStoreFactory history,
        IHistoryVerifier verifier,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(cli);
        _cli = cli;
        _provider = provider;
        _gitRunner = gitRunner;
        _git = git;
        _history = history;
        _verifier = verifier;
        _time = time;
        _scrubber = Scrubber(null);
    }

    /// <summary>The pipeline over <paramref name="cli"/>'s services, as the command runs it.</summary>
    /// <param name="cli">The CLI context.</param>
    /// <returns>The pipeline.</returns>
    public static CompactPipeline Create(CliContext cli)
    {
        ArgumentNullException.ThrowIfNull(cli);
        GitRunner git = new();
        return new CompactPipeline(
            cli, new ProviderStage(cli), git, new GitChangeSource(git), cli.History, new FullFetchHistoryVerifier(git), cli.Time);
    }

    /// <summary>Every diagnostic raised so far, in order, as printed.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics => _raised;

    /// <summary>§4.3: the settings the plan folds with, from the <c>history</c> section and <c>--retain-days</c>.</summary>
    /// <param name="history">The config's <c>history</c> section.</param>
    /// <param name="retainDays"><c>--retain-days</c>; null for the config's.</param>
    /// <returns>The plan's options.</returns>
    public static HistoryOptions OptionsFor(HistoryConfig history, int? retainDays)
    {
        ArgumentNullException.ThrowIfNull(history);
        return new HistoryOptions
        {
            Producer = new HistoryProducer(ProducerInfo.XpingName, XpingApp.InformationalVersion),
            Window = history.Window,
            RetainDays = ConfigPrecedence.RetainDays(retainDays, history),
            FailureMessages = history.FailureMessages,
        };
    }

    /// <summary>Runs <c>compact</c> (§4–§6).</summary>
    /// <param name="options">The command's options.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    /// <returns>The exit code: 0, 2, 4, or 70 for an unexpected exception (§6).</returns>
    /// <exception cref="OperationCanceledException">Cancelled.</exception>
    public async Task<int> RunAsync(CompactOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        // One time for the whole run: the settle time and retention count from the job start (§4.6).
        DateTimeOffset now = _time.GetUtcNow();
        StageClock clock = new(_time, now);
        try
        {
            return await CompactAsync(options, clock, now, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // §6.4, as Spec 040 §6.3: type and message on stderr, scrubbed; the stack trace to the verbose log.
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

    private async Task<int> CompactAsync(CompactOptions options, StageClock clock, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // §4.1: detection and reads; the job's tokens are known to redaction before anything is written.
        ProviderResolution resolution = clock.Run(CheckStages.Provider, () => _provider.Read(options.Provider));
        _scrubber = Scrubber(null);
        RaiseAll(resolution.Diagnostics);
        if (resolution.IsAmbiguous)
            return ExitCodes.InputError;

        bool providerNone = options.Provider == ProviderChoice.None;
        if (resolution.Context is not { } read)
        {
            Raise(WriteGate.Check(null, providerNone, Command)!);
            return ExitCodes.InputError;
        }

        (ProviderContext context, IReadOnlyList<Diagnostic> lookups) = await clock.RunAsync(
                CheckStages.Provider, () => _provider.CompleteAsync(read, resolution.Api, ContextNeeds.DefaultBranch, cancellationToken))
            .ConfigureAwait(false);
        RaiseAll(lookups);

        // §4.2: before the config, so a compact step in a PR job stops on the first line.
        if (WriteGate.Check(context, providerNone, Command) is { } refused)
        {
            Raise(refused);
            return ExitCodes.InputError;
        }

        // §4.3.
        if (clock.Run(CheckStages.Git, () => ReadConfig(options, context, cancellationToken)) is not { } setup)
            return ExitCodes.InputError;

        // §4.4–§4.8.
        return await WriteAsync(resolution with { Context = context }, setup, options, clock, now, cancellationToken).ConfigureAwait(false);
    }

    // §4.3: the repo root, .xping.yml at HEAD, history.ref and its guard. Null after an exit-2 error.
    private Setup? ReadConfig(CompactOptions options, ProviderContext context, CancellationToken cancellationToken)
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
                DiagnosticCodes.WorkspaceUnavailable, "The current directory is not in a git repository. Run `xping compact` inside the clone."));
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

        // Spec 005 §10: compact reads only the history section; on the default branch both sides are one file.
        HistoryConfig history = ConfigSides.Single(config).History;
        string historyRef = ConfigPrecedence.HistoryRef(options.HistoryRef, history);
        if (HistoryRefs.Check(_gitRunner, context, historyRef, root, cancellationToken) is { } refused)
        {
            Raise(refused);
            return null;
        }

        return new Setup(root, historyRef, OptionsFor(history, options.RetainDays));
    }

    // §4.4–§4.8: open, verify, plan, commit.
    private async Task<int> WriteAsync(
        ProviderResolution provider, Setup setup, CompactOptions options, StageClock clock, DateTimeOffset now, CancellationToken cancellationToken)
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
        bool looksLikeHistory = false;

        // Open, verify, plan and commit are one "history" stage: StageClock knows only Spec 038's names.
        long started = clock.Start(CheckStages.History);
        try
        {
            // §4.4 step 2.
            if (await store.OpenAsync(cancellationToken).ConfigureAwait(false) is not { } snapshot)
            {
                DiagnosticPrinter.WriteLine(_cli.Output, $"No history on {WriteRefusals.Code(historyRef)} yet; nothing to compact.");
                return ExitCodes.Success;
            }

            // §4.4 step 3.
            looksLikeHistory = snapshot.List(HistoryPaths.Runs).Count > 0 || snapshot.List(HistoryPaths.Stats).Count > 0;
            Head head = await ReadHeadAsync(snapshot, historyRef, looksLikeHistory, cancellationToken).ConfigureAwait(false);
            if (head.Refused)
                return ExitCodes.InputError;

            // §4.5.
            if (await VerifyAsync(store, snapshot, historyRef, now, options.Verbose, cancellationToken).ConfigureAwait(false) is { } failed)
                return failed;

            // §4.6.
            CompactionPlan plan = await HistoryCompaction.PlanAsync(snapshot, setup.Options, now, cancellationToken).ConfigureAwait(false);
            if (plan.Refused)
            {
                RaiseAll(plan.Diagnostics);
                Raise(plan.Refusal == CompactionRefusal.NewerMajor
                    ? WriteRefusals.NewerHistory(historyRef, Command)
                    : WriteRefusals.Refused(
                        $"History on {WriteRefusals.Code(historyRef)} is damaged ({DamageReason(plan, head.StateMissing)}); compact writes nothing into it."));
                return ExitCodes.InputError;
            }

            RaiseAll(plan.Diagnostics);

            // TODO(spec 087): §4.6.1's badge stage runs here, also on an empty plan; a changed badge commits.
            if (plan.IsEmpty)
            {
                DiagnosticPrinter.WriteLine(_cli.Output, "Nothing to compact.");
                return ExitCodes.Success;
            }

            IReadOnlyDictionary<string, ReadOnlyMemory<byte>?> changes;
            try
            {
                changes = plan.Changes();
            }
            catch (HistoryWriteException ex)
            {
                Raise(WriteRefusals.Refused($"Compaction not written: {TooLargePath(ex)} would be over 64 MiB."));
                return ExitCodes.InputError;
            }

            CompactSummary summary = CompactSummary.Of(plan, now, setup.Options.RetainDays, head.PrunedBefore);

            // §4.7.
            if (!options.DryRun
                && await store.CommitCompactionAsync(snapshot, changes, cancellationToken).ConfigureAwait(false) == CompactResult.Conflict)
            {
                DiagnosticPrinter.WriteLine(_cli.Output, "Another compaction landed first; nothing written.");
                return ExitCodes.Success;
            }

            // §4.8.
            foreach (string line in summary.Lines(options.DryRun))
                DiagnosticPrinter.WriteLine(_cli.Output, line);
            return ExitCodes.Success;
        }
        catch (HistoryStoreException ex)
        {
            // §6.1: the tip fetch uses the writer credential, so a bad token fails there first.
            if (WriteRefusals.For(ex, historyRef, Command, looksLikeHistory) is { } setupFailure)
            {
                Raise(setupFailure);
                return ExitCodes.InputError;
            }

            // §6.3: the snapshot fetch, the plan's reads or the push.
            Raise(DiagnosticCodes.Create(
                DiagnosticCodes.HistoryNotWritten,
                $"Compaction not written: {WriteRefusals.TransientCause(ex.Failure)}; the next compact retries."));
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

    // §4.4 step 3: meta.json and state.json, before verification, so a newer history says "upgrade".
    private async Task<Head> ReadHeadAsync(
        IHistorySnapshot snapshot, string historyRef, bool looksLikeHistory, CancellationToken cancellationToken)
    {
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> files = await snapshot
            .ReadManyAsync([HistoryPaths.Meta, HistoryPaths.State], cancellationToken)
            .ConfigureAwait(false);

        // Checked here, though the store would refuse the commit anyway, to refuse before the full fetch.
        if (!files.TryGetValue(HistoryPaths.Meta, out ReadOnlyMemory<byte> metaBytes))
        {
            Raise(WriteRefusals.NotHistory(historyRef, Command, looksLikeHistory));
            return Head.Refusal;
        }

        // An invalid meta.json or state.json is left to verification, which fails on it.
        HistoryRead<HistoryMeta> meta = HistoryJson.ReadMeta(metaBytes, HistoryPaths.Meta);
        if (meta.Status == HistoryReadStatus.NewerMajor)
        {
            Raise(meta.Diagnostic!);
            Raise(WriteRefusals.NewerHistory(historyRef, Command));
            return Head.Refusal;
        }

        if (!files.TryGetValue(HistoryPaths.State, out ReadOnlyMemory<byte> stateBytes))
            return new Head(false, null, StateMissing: true);

        HistoryRead<StatsState> state = HistoryJson.ReadState(stateBytes, HistoryPaths.State);
        if (state.Status == HistoryReadStatus.NewerMajor)
        {
            Raise(state.Diagnostic!);
            Raise(WriteRefusals.NewerHistory(historyRef, Command));
            return Head.Refusal;
        }

        return new Head(false, state.Value?.PrunedBefore);
    }

    // §4.5: null when verification passed; else the exit code.
    private async Task<int?> VerifyAsync(
        IHistoryStore store, IHistorySnapshot snapshot, string historyRef, DateTimeOffset now, bool verbose, CancellationToken cancellationToken)
    {
        HistoryVerification? verification;
        try
        {
            verification = await _verifier.VerifyAsync(store, snapshot, now, cancellationToken).ConfigureAwait(false);
        }
        catch (HistoryStoreException ex)
        {
            // Exit 2, not a transient warning: the full fetch grows with history and would fail every day.
            Raise(NotVerified(
                $"History on {WriteRefusals.Code(historyRef)} couldn't be verified: {ex.Message.TrimEnd().TrimEnd('.')}; compact writes nothing."));
            return ExitCodes.InputError;
        }

        if (verification is null)
        {
            Raise(NotVerified($"History on {WriteRefusals.Code(historyRef)} was deleted while compact ran."));
            return ExitCodes.HistoryVerificationFailed;
        }

        if (verification.NewerMajor)
        {
            RaiseAll(verification.Diagnostics);
            Raise(WriteRefusals.NewerHistory(historyRef, Command));
            return ExitCodes.InputError;
        }

        if (!verification.Passed)
        {
            RaiseAll(verification.MismatchDiagnostics(all: verbose));
            Raise(NotVerified(
                $"History on {WriteRefusals.Code(historyRef)} failed verification; compact writes nothing until it is repaired ({RepairHint})."));
            return ExitCodes.HistoryVerificationFailed;
        }

        return null;
    }

    // §4.6: the plan's reason. The plan names a missing state.json with the same XPD013 as an invalid one,
    // so §4.4's read tells them apart; otherwise the first diagnostic that names the file.
    private static string DamageReason(CompactionPlan plan, bool stateMissing)
    {
        if (stateMissing)
            return $"shards without {HistoryPaths.State}";
        return plan.Diagnostics.FirstOrDefault(d => d.Code == DiagnosticCodes.HistoryFileInvalid)?.File is { } path
            ? $"{path} is invalid"
            : "an invalid file";
    }

    // CompactionPlan.Changes names the file first: "<path>: <reason>".
    private static string TooLargePath(HistoryWriteException ex)
    {
        int colon = ex.Message.IndexOf(": ", StringComparison.Ordinal);
        return colon > 0 ? ex.Message[..colon] : "a stats file";
    }

    private static Diagnostic NotVerified(string message) => DiagnosticCodes.Create(DiagnosticCodes.HistoryNotVerified, message);

    private MessageScrubber Scrubber(string? root) => new(
        root ?? _cli.Workspace.CurrentDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Redaction.Snapshot());

    // §4.8: each diagnostic on stderr once, as it is raised; scrubbed, as record's (Spec 040 §4.9).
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

    /// <summary>What §4.3 found.</summary>
    private sealed record Setup(string Root, string HistoryRef, HistoryOptions Options);

    /// <summary>What §4.4 step 3 read.</summary>
    private sealed record Head(bool Refused, DateTimeOffset? PrunedBefore, bool StateMissing = false)
    {
        public static Head Refusal { get; } = new(true, null);
    }
}
