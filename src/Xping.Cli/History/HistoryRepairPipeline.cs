// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Microsoft.Extensions.Logging;
using Xping.Cli.Hosting;
using Xping.Cli.Pipeline;
using Xping.Core;
using Xping.Core.Changes;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Core.Results;
using Xping.History.Git;
using Xping.History.Verification;
using Xping.Providers;

namespace Xping.Cli.History;

/// <summary><c>xping history repair</c>'s options (Spec 084 §3).</summary>
/// <param name="HistoryRef"><c>--history-ref</c>; null for the config's.</param>
/// <param name="Provider"><c>--provider</c>.</param>
/// <param name="DryRun"><c>--dry-run</c>: every stage but the push.</param>
/// <param name="Verbose"><c>--verbose</c>: with a dry run, every path the rollback changes.</param>
internal sealed record HistoryRepairOptions(string? HistoryRef, ProviderChoice Provider, bool DryRun, bool Verbose);

/// <summary>
/// <c>xping history repair</c> (Spec 084 §6): fetch the whole history ref, verify it, and push one
/// rollback commit to its last good commit that keeps every run added since. Never forces. The first
/// stage that ends in an error stops it.
/// </summary>
internal sealed partial class HistoryRepairPipeline
{
    /// <summary>The command, as the refusals name it.</summary>
    public const string Command = "history repair";

    // Spec 026 §6.4's limit.
    private const int MaxPushes = 10;
    private const string RepairHint = "see docs/reference/history.md#repairing-history";

    private readonly CliContext _cli;
    private readonly ProviderStage _provider;
    private readonly GitRunner _gitRunner;
    private readonly GitChangeSource _git;
    private readonly IHistoryStoreFactory _history;
    private readonly TimeProvider _time;
    private readonly List<Diagnostic> _raised = [];
    private MessageScrubber _scrubber;

    /// <param name="cli">Where to write, the workspace, the verbose log.</param>
    /// <param name="provider">The provider stage.</param>
    /// <param name="gitRunner">Runs git: the repo root, <c>HEAD</c>, the ref check, the clone's reads.</param>
    /// <param name="git">Reads <c>.xping.yml</c> at <c>HEAD</c>.</param>
    /// <param name="history">Opens the store for writing.</param>
    /// <param name="time">The clock: a compaction dated over an hour after it is a mismatch.</param>
    public HistoryRepairPipeline(
        CliContext cli, ProviderStage provider, GitRunner gitRunner, GitChangeSource git, IHistoryStoreFactory history, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(cli);
        _cli = cli;
        _provider = provider;
        _gitRunner = gitRunner;
        _git = git;
        _history = history;
        _time = time;
        _scrubber = Scrubber(null);
    }

    /// <summary>The pipeline over <paramref name="cli"/>'s services, as the command runs it.</summary>
    /// <param name="cli">The CLI context.</param>
    /// <returns>The pipeline.</returns>
    public static HistoryRepairPipeline Create(CliContext cli)
    {
        ArgumentNullException.ThrowIfNull(cli);
        GitRunner git = new();
        return new HistoryRepairPipeline(cli, new ProviderStage(cli), git, new GitChangeSource(git), cli.History, cli.Time);
    }

    /// <summary>Every diagnostic raised so far, in order, as printed.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics => _raised;

    /// <summary>Runs <c>history repair</c> (§6).</summary>
    /// <param name="options">The command's options.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    /// <returns>The exit code (§8): 0, 2, 4, or 70 for a bug.</returns>
    /// <exception cref="OperationCanceledException">Cancelled.</exception>
    public async Task<int> RunAsync(HistoryRepairOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        try
        {
            return await RepairAsync(options, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            Raise(DiagnosticCodes.Create(DiagnosticCodes.InternalError, $"{ex.GetType().FullName}: {ex.Message}"));
            if (_cli.Log.IsEnabled(LogLevel.Information))
            {
                string detail = Redaction.Scrub(ex.ToString());
                LogInternalError(_cli.Log, detail);
            }

            return ExitCodes.InternalError;
        }
    }

    /// <summary>§7.3: the stdout line of a rollback.</summary>
    /// <param name="historyRef">The history ref.</param>
    /// <param name="plan">The rollback.</param>
    /// <param name="dryRun">"Would roll back".</param>
    /// <returns>The line, before the printable-text rule.</returns>
    internal static string RolledBackLine(string historyRef, HistoryRollbackPlan plan, bool dryRun)
    {
        ArgumentNullException.ThrowIfNull(plan);
        List<string> parts = [];
        if (plan.Undone > 0)
            parts.Add("undid " + Count(plan.Undone, "commit"));

        string? kept = (plan.KeptRuns, plan.KeptChanges) switch
        {
            ( > 0, > 0) => $"{Count(plan.KeptRuns, "run file")} and {Count(plan.KeptChanges, "change file")}",
            ( > 0, _) => Count(plan.KeptRuns, "run file"),
            (_, > 0) => Count(plan.KeptChanges, "change file"),
            _ => null,
        };
        if (kept is not null)
            parts.Add($"kept {kept} added since");
        if (plan.Removed > 0)
            parts.Add($"removed {Count(plan.Removed, "invalid file")}");

        string verb = dryRun ? "Would roll back" : "Rolled back";
        string what = parts.Count > 0 ? ": " + string.Join(", ", parts) : string.Empty;
        return $"{verb} {Code(historyRef)} to {HistoryMismatch.ShortSha(plan.Target)}{what}.";
    }

    private async Task<int> RepairAsync(HistoryRepairOptions options, CancellationToken cancellationToken)
    {
        // §6 step 1: detection and reads; the job's tokens are known to redaction before anything is written.
        ProviderResolution resolution = _provider.Read(options.Provider);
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

        (ProviderContext context, IReadOnlyList<Diagnostic> lookups) =
            await _provider.CompleteAsync(read, resolution.Api, ContextNeeds.DefaultBranch, cancellationToken).ConfigureAwait(false);
        RaiseAll(lookups);

        // The gate, before the config: a pull request job stops on the first line.
        if (WriteGate.Check(context, providerNone, Command) is { } refused)
        {
            Raise(refused);
            return ExitCodes.InputError;
        }

        // §6 step 2.
        if (ReadConfig(options, context, cancellationToken) is not { } setup)
            return ExitCodes.InputError;

        // §6 step 3.
        HistoryStoreOpening opening = _history.OpenForWrite(resolution with { Context = context }, setup.HistoryRef, setup.Root, cancellationToken);
        if (opening.Refusal is { } refusal)
        {
            // The gate and the guard already passed: anything but a missing remote is a bug.
            if (refusal.Kind != HistoryRefusalKind.NoRemote)
                throw new InvalidOperationException($"The history store was refused after the gate: {refusal.Message}");
            Raise(WriteRefusals.NoRemote(refusal.Message));
            return ExitCodes.InputError;
        }

        IAsyncDisposable? owned = opening.Store as IAsyncDisposable;
        try
        {
            if (opening.Store is not GitHistoryStore store)
                throw new InvalidOperationException("history repair needs a git history store: only it fetches the whole ref.");

            return await RepairWithAsync(store, setup.HistoryRef, options, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (owned is not null)
                await owned.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task<int> RepairWithAsync(GitHistoryStore store, string historyRef, HistoryRepairOptions options, CancellationToken cancellationToken)
    {
        try
        {
            if (await store.FetchFullAsync(cancellationToken).ConfigureAwait(false) is not { } clone)
            {
                DiagnosticPrinter.WriteLine(_cli.Output, $"No history on {Code(historyRef)} yet; nothing to repair.");
                return ExitCodes.Success;
            }

            for (int push = 1; ; push++)
            {
                // §6 step 4. Every round verifies the whole tip again: a commit that landed since the
                // last push may be an append, which the plan keeps, or anything else.
                GitHistoryLog log = new(_gitRunner, clone);
                DateTimeOffset now = _time.GetUtcNow();
                HistoryVerification verification = await HistoryVerifier.VerifyAsync(log, clone.Tip, upTo: null, now, cancellationToken)
                    .ConfigureAwait(false);
                if (verification.NewerMajor)
                {
                    RaiseAll(verification.Diagnostics);
                    Raise(DiagnosticCodes.Create(
                        DiagnosticCodes.HistoryNotVerified, $"History on {Code(historyRef)} was written by a newer Xping; upgrade to repair."));
                    return ExitCodes.InputError;
                }

                if (verification.Passed)
                {
                    DiagnosticPrinter.WriteLine(_cli.Output, $"History on {Code(historyRef)} verifies; nothing to repair.");
                    return ExitCodes.Success;
                }

                // §6 step 5. The mismatches are verify's to report; repair says only what it does.
                HistoryRollbackResult planned = await HistoryRollback.PlanAsync(log, verification, cancellationToken).ConfigureAwait(false);
                if (planned.Plan is not { } plan)
                {
                    Raise(NotRepaired($"History on {Code(historyRef)} can't be rolled back: {planned.Refusal}; reset it ({RepairHint})."));
                    return ExitCodes.HistoryVerificationFailed;
                }

                // §6 steps 6 and 7: every commit pushed passes verification first.
                string commit = await store.CommitRollbackAsync(clone, plan, cancellationToken).ConfigureAwait(false);
                HistoryVerification check = await HistoryVerifier.VerifyAsync(log, commit, upTo: null, now, cancellationToken)
                    .ConfigureAwait(false);
                if (!check.Passed)
                {
                    string why = check.Mismatches.Count > 0 ? check.Mismatches[0].Message : "a newer major";
                    Raise(DiagnosticCodes.Create(
                        DiagnosticCodes.InternalError,
                        $"The rollback commit {HistoryMismatch.ShortSha(commit)} fails verification ({why.TrimEnd('.')}); nothing was pushed. Please report it."));
                    return ExitCodes.InternalError;
                }

                // §6 step 8.
                if (options.DryRun)
                {
                    DiagnosticPrinter.WriteLine(_cli.Output, RolledBackLine(historyRef, plan, dryRun: true));
                    if (options.Verbose)
                    {
                        foreach (KeyValuePair<string, string?> path in plan.Paths.OrderBy(p => p.Key, StringComparer.Ordinal))
                            DiagnosticPrinter.WriteLine(_cli.Output, (path.Value is null ? "Would remove " : "Would restore ") + path.Key);
                    }

                    DiagnosticPrinter.WriteLine(_cli.Output, "Dry run: nothing written.");
                    return ExitCodes.Success;
                }

                if (await store.PushFromCloneAsync(clone, commit, cancellationToken).ConfigureAwait(false))
                {
                    DiagnosticPrinter.WriteLine(_cli.Output, RolledBackLine(historyRef, plan, dryRun: false));
                    return ExitCodes.Success;
                }

                if (push == MaxPushes)
                {
                    Raise(NotRepaired(string.Create(
                        CultureInfo.InvariantCulture,
                        $"History on {Code(historyRef)} wasn't repaired: {MaxPushes} pushes lost the race to other writers.")));
                    return ExitCodes.InputError;
                }

                // The tip moved: wait, then fetch only the new commits.
                await store.BackOffAsync(push + 1, cancellationToken).ConfigureAwait(false);
                if (await store.RefreshFullAsync(clone, cancellationToken).ConfigureAwait(false) is not { } refreshed)
                {
                    Raise(NotRepaired($"History on {Code(historyRef)} was deleted while repair ran."));
                    return ExitCodes.InputError;
                }

                clone = refreshed;
            }
        }
        catch (HistoryStoreException ex)
        {
            // The writer credential fails on the full fetch first, as record's on its tip fetch.
            Raise(ex.Failure is HistoryStoreFailure.AuthenticationFailed or HistoryStoreFailure.RefProtected
                && WriteRefusals.For(ex, historyRef, Command) is { } refused
                    ? refused
                    : NotRepaired($"History on {Code(historyRef)} wasn't repaired: {ex.Message.TrimEnd().TrimEnd('.')}."));
            return ExitCodes.InputError;
        }
    }

    // §6 step 2, as Spec 041 §4.3: the repo root, .xping.yml at HEAD, history.ref and its guard.
    private Setup? ReadConfig(HistoryRepairOptions options, ProviderContext context, CancellationToken cancellationToken)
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
                DiagnosticCodes.WorkspaceUnavailable, "The current directory is not in a git repository. Run `xping history repair` inside the clone."));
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

        string historyRef = ConfigPrecedence.HistoryRef(options.HistoryRef, ConfigSides.Single(config).History);
        if (HistoryRefs.Check(_gitRunner, context, historyRef, root, cancellationToken) is { } refused)
        {
            Raise(refused);
            return null;
        }

        return new Setup(root, historyRef);
    }

    private static Diagnostic NotRepaired(string message) => DiagnosticCodes.Create(DiagnosticCodes.HistoryNotRepaired, message);

    private static string Count(int count, string noun) =>
        count.ToString(CultureInfo.InvariantCulture) + " " + noun + (count == 1 ? string.Empty : "s");

    private static string Code(string value) => "`" + value.Replace('`', '\'') + "`";

    private MessageScrubber Scrubber(string? root) => new(
        root ?? _cli.Workspace.CurrentDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Redaction.Snapshot());

    // Each diagnostic on stderr once, as it is raised; scrubbed, as record's (Spec 040 §4.9).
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

    [LoggerMessage(Level = LogLevel.Information, Message = "internal error: {Detail}")]
    private static partial void LogInternalError(ILogger logger, string detail);

    /// <summary>What §6 step 2 found.</summary>
    private sealed record Setup(string Root, string HistoryRef);
}
