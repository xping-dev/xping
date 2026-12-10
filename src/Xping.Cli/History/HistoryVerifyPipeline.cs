// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Microsoft.Extensions.Logging;
using Xping.Cli.Commands;
using Xping.Cli.Hosting;
using Xping.Cli.Pipeline;
using Xping.Core;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Core.Results;
using Xping.History.Git;
using Xping.History.Verification;
using Xping.Providers;

namespace Xping.Cli.History;

/// <summary><c>xping history verify</c>'s options (Spec 084 §3).</summary>
/// <param name="HistoryRef"><c>--history-ref</c>; null for the config's.</param>
/// <param name="Provider"><c>--provider</c>.</param>
/// <param name="Verbose"><c>--verbose</c>: every mismatch, not the capped list (§7.2).</param>
internal sealed record HistoryVerifyOptions(string? HistoryRef, ProviderChoice Provider, bool Verbose);

/// <summary>
/// <c>xping history verify</c> (Spec 084 §5): fetch the whole history ref and verify it. Writes
/// nothing. The first stage that ends in an error stops it.
/// </summary>
internal sealed partial class HistoryVerifyPipeline
{
    private const string RepairHint = " (see docs/reference/history.md#repairing-history)";

    private readonly CliContext _cli;
    private readonly ProviderStage _provider;
    private readonly GitRunner _git;
    private readonly IHistoryStoreFactory _history;
    private readonly TimeProvider _time;
    private readonly List<Diagnostic> _raised = [];
    private MessageScrubber _scrubber;

    /// <param name="cli">Where to write, the workspace, the verbose log.</param>
    /// <param name="provider">The provider stage.</param>
    /// <param name="git">Runs git: the ref check and the clone's reads.</param>
    /// <param name="history">Opens the store.</param>
    /// <param name="time">The clock: a compaction dated over an hour after it is a mismatch.</param>
    public HistoryVerifyPipeline(CliContext cli, ProviderStage provider, GitRunner git, IHistoryStoreFactory history, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(cli);
        _cli = cli;
        _provider = provider;
        _git = git;
        _history = history;
        _time = time;
        _scrubber = Scrubber(null);
    }

    /// <summary>The pipeline over <paramref name="cli"/>'s services, as the command runs it.</summary>
    /// <param name="cli">The CLI context.</param>
    /// <returns>The pipeline.</returns>
    public static HistoryVerifyPipeline Create(CliContext cli)
    {
        ArgumentNullException.ThrowIfNull(cli);
        return new HistoryVerifyPipeline(cli, new ProviderStage(cli), new GitRunner(), cli.History, cli.Time);
    }

    /// <summary>Every diagnostic raised so far, in order, as printed.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics => _raised;

    /// <summary>Runs <c>history verify</c> (§5).</summary>
    /// <param name="options">The command's options.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    /// <returns>The exit code (§8): 0, 2, 4, or 70 for an unexpected exception.</returns>
    /// <exception cref="OperationCanceledException">Cancelled.</exception>
    public async Task<int> RunAsync(HistoryVerifyOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        try
        {
            return await VerifyAsync(options, cancellationToken).ConfigureAwait(false);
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

    private async Task<int> VerifyAsync(HistoryVerifyOptions options, CancellationToken cancellationToken)
    {
        // §5 step 1: detection and reads, no lookups.
        ProviderResolution resolution = _provider.Read(options.Provider);
        _scrubber = Scrubber(null);
        RaiseAll(resolution.Diagnostics);
        if (resolution.IsAmbiguous)
            return ExitCodes.InputError;
        if (resolution.Context is not { } context)
        {
            Raise(NotVerified("History can't be verified outside CI: no CI provider detected."));
            return ExitCodes.InputError;
        }

        // §5 step 2.
        if (ReadConfig(options, context, cancellationToken) is not { } setup)
            return ExitCodes.InputError;

        // §5 step 3.
        HistoryStoreOpening opening = _history.OpenForVerify(resolution, setup.HistoryRef, setup.Root, cancellationToken);
        if (opening.Refusal is { } refusal)
        {
            Raise(refusal.Kind switch
            {
                HistoryRefusalKind.RefRefused => opening.Diagnostics[0],
                HistoryRefusalKind.NoRemote => CouldNotVerify(setup.HistoryRef, refusal.Message),
                _ => NotVerified(refusal.Message),
            });
            return ExitCodes.InputError;
        }

        IAsyncDisposable? owned = opening.Store as IAsyncDisposable;
        try
        {
            if (opening.Store is not GitHistoryStore store)
                throw new InvalidOperationException("history verify needs a git history store: only it fetches the whole ref.");

            return await FetchAndVerifyAsync(store, setup.HistoryRef, options.Verbose, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            if (owned is not null)
                await owned.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task<int> FetchAndVerifyAsync(GitHistoryStore store, string historyRef, bool verbose, CancellationToken cancellationToken)
    {
        HistoryVerification verification;
        try
        {
            if (await store.FetchFullAsync(cancellationToken).ConfigureAwait(false) is not { } clone)
            {
                DiagnosticPrinter.WriteLine(_cli.Output, $"No history on {Code(historyRef)} yet; nothing to verify.");
                return ExitCodes.Success;
            }

            // §5 step 4.
            GitHistoryLog log = new(_git, clone);
            verification = await HistoryVerifier.VerifyAsync(log, clone.Tip, upTo: null, _time.GetUtcNow(), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (HistoryStoreException ex)
        {
            Raise(CouldNotVerify(historyRef, ex.Message));
            return ExitCodes.InputError;
        }

        // §5 step 5.
        if (verification.NewerMajor)
        {
            RaiseAll(verification.Diagnostics);
            Raise(NotVerified($"History on {Code(historyRef)} was written by a newer Xping; upgrade to verify."));
            return ExitCodes.InputError;
        }

        if (!verification.Passed)
        {
            RaiseAll(verification.MismatchDiagnostics(all: verbose));
            Raise(NotVerified(verification.LastGood is { } lastGood
                ? $"History on {Code(historyRef)} failed verification; last good commit {HistoryMismatch.ShortSha(lastGood)}{RepairHint}."
                : $"History on {Code(historyRef)} failed verification and has no good commit; reset it{RepairHint}."));
        }

        foreach (HistoryRollbackSeen rollback in verification.RolledBack)
            DiagnosticPrinter.WriteLine(_cli.Output, RollbackLine(rollback));
        DiagnosticPrinter.WriteLine(_cli.Output, SummaryLine(historyRef, verification));
        return verification.Passed ? ExitCodes.Success : ExitCodes.HistoryVerificationFailed;
    }

    /// <summary>§7.1: one line per rollback that cleared mismatches.</summary>
    /// <param name="rollback">The rollback.</param>
    /// <returns>The line, before the printable-text rule.</returns>
    internal static string RollbackLine(HistoryRollbackSeen rollback)
    {
        ArgumentNullException.ThrowIfNull(rollback);
        string undone = rollback.FirstUndone == rollback.LastUndone
            ? $"Commit {HistoryMismatch.ShortSha(rollback.FirstUndone)} was"
            : $"Commits {HistoryMismatch.ShortSha(rollback.FirstUndone)}..{HistoryMismatch.ShortSha(rollback.LastUndone)} were";
        return $"{undone} rolled back to {HistoryMismatch.ShortSha(rollback.Target)} by {HistoryMismatch.ShortSha(rollback.Commit)}.";
    }

    /// <summary>§7.1: the last stdout line.</summary>
    /// <param name="historyRef">The history ref.</param>
    /// <param name="verification">The report.</param>
    /// <returns>The line, before the printable-text rule.</returns>
    internal static string SummaryLine(string historyRef, HistoryVerification verification)
    {
        ArgumentNullException.ThrowIfNull(verification);
        string counts = $"{Count(verification.Commits, "commit")}, {Count(verification.Compactions, "compaction")} replayed, "
            + $"{Count(verification.Files, "file")} checked";
        string outcome = verification.Passed
            ? "Passed."
            : $"Failed: {Count(verification.Mismatches.Count, "mismatch", "mismatches")} in "
                + $"{Count(verification.Mismatches.Select(m => m.Commit ?? verification.Verified).Distinct(StringComparer.Ordinal).Count(), "commit")}.";
        return $"Verified {Code(historyRef)} up to {HistoryMismatch.ShortSha(verification.Verified)}: {counts}. {outcome}";
    }

    // §5 step 2: the repo root, .xping.yml from the working tree (Spec 005 §10's read commands), the ref and its guard.
    private Setup? ReadConfig(HistoryVerifyOptions options, ProviderContext context, CancellationToken cancellationToken)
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
                DiagnosticCodes.WorkspaceUnavailable, "The current directory is not in a git repository. Run `xping history verify` inside the clone."));
            return null;
        }

        _scrubber = Scrubber(root);
        string? loadedRoot = null;
        RepoConfigLoad load = RepoConfig.Load(_cli, ref loadedRoot);
        RaiseAll(load.Diagnostics);
        if (load.Config is not { } config)
            return null;

        string historyRef = ConfigPrecedence.HistoryRef(options.HistoryRef, config.Config.History);
        if (HistoryRefs.Check(_git, context, historyRef, root, cancellationToken) is { } refused)
        {
            Raise(refused);
            return null;
        }

        return new Setup(root, historyRef);
    }

    private static Diagnostic NotVerified(string message) => DiagnosticCodes.Create(DiagnosticCodes.HistoryNotVerified, message);

    private static Diagnostic CouldNotVerify(string historyRef, string reason) =>
        NotVerified($"History on {Code(historyRef)} couldn't be verified: {reason.TrimEnd().TrimEnd('.')}.");

    private static string Count(int count, string noun, string? plural = null) =>
        count.ToString(CultureInfo.InvariantCulture) + " " + (count == 1 ? noun : plural ?? noun + "s");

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

    /// <summary>What §5 step 2 found.</summary>
    private sealed record Setup(string Root, string HistoryRef);
}
