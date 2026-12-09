// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.Logging;
using Xping.Cli.Commands;
using Xping.Cli.History;
using Xping.Cli.Hosting;
using Xping.Core;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Core.Stats;
using Xping.History;
using Xping.History.Git;
using Xping.History.Model;
using Xping.History.Reading;
using Xping.History.Serialization;
using Xping.History.Stores;
using Xping.Providers;
using Xping.Reporters.Stats;

namespace Xping.Cli.Stats;

/// <summary>
/// <c>xping stats</c> (Spec 083 §4): config and ref, open the local copy of the history ref, read all
/// of it, count, print. No provider, no fetch. The first stage that ends in an exit-2 error stops it.
/// </summary>
internal sealed partial class StatsPipeline
{
    private readonly CliContext _cli;
    private readonly IHistoryStoreFactory _stores;
    private readonly List<Diagnostic> _raised = [];
    private MessageScrubber _scrubber;

    /// <param name="cli">Where to write, the workspace, the reporters' destination, the verbose log.</param>
    /// <param name="stores">Opens the local ref; its git calls never fetch.</param>
    public StatsPipeline(CliContext cli, IHistoryStoreFactory stores)
    {
        ArgumentNullException.ThrowIfNull(cli);
        ArgumentNullException.ThrowIfNull(stores);
        _cli = cli;
        _stores = stores;
        _scrubber = Scrubber(null);
    }

    /// <summary>The pipeline over <paramref name="cli"/>'s services, as the command runs it.</summary>
    /// <param name="cli">The CLI context.</param>
    /// <returns>The pipeline.</returns>
    public static StatsPipeline Create(CliContext cli)
    {
        ArgumentNullException.ThrowIfNull(cli);
        return new StatsPipeline(cli, cli.History);
    }

    /// <summary>Every diagnostic raised so far, in order, as printed.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics => _raised;

    /// <summary>Runs <c>stats</c> (§4).</summary>
    /// <param name="options">The command's options.</param>
    /// <param name="cancellationToken">Stops the run.</param>
    /// <returns>The exit code (§8): 0, 2, or 70 for an unexpected exception.</returns>
    /// <exception cref="OperationCanceledException">Cancelled.</exception>
    public async Task<int> RunAsync(StatsOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options);
        try
        {
            return await StatsAsync(options, cancellationToken).ConfigureAwait(false);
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

    private async Task<int> StatsAsync(StatsOptions options, CancellationToken cancellationToken)
    {
        // §4.1.
        if (ReadConfig(options) is not { } setup)
            return ExitCodes.InputError;

        // §4.2: never a provider, never a fetch. The store runs the ref guard (Spec 039 §4.5 step 1).
        ProviderResolution noProvider = new(null, null, ProviderSecrets.None, NoProviderApi.Instance, []);
        HistoryStoreOpening opening = _stores.OpenForRead(noProvider, setup.HistoryRef, setup.Root, local: true, cancellationToken);
        RaiseAll(opening.Diagnostics);
        if (opening.Refusal is not null)
            return ExitCodes.InputError;

        IHistoryStore? store = opening.Store;
        try
        {
            if (store is null)
            {
                Raise(Unreadable(setup.HistoryRef));
                return ExitCodes.InputError;
            }

            if (await ReadAsync(store, setup, cancellationToken).ConfigureAwait(false) is not { } report)
                return ExitCodes.InputError;

            // §4.5. The SemVer alone: build metadata names a commit, if only Xping's own.
            ProducerInfo producer = ProducerInfo.Xping(XpingApp.Version);
            IReadOnlyList<Diagnostic> written = await StatsOutput.WriteAsync(
                    report, producer, options.Format, _cli.Reporters.Destination(options.Output), _scrubber, cancellationToken)
                .ConfigureAwait(false);
            RaiseAll(written);
            return written.Count > 0 ? ExitCodes.InputError : ExitCodes.Success;
        }
        finally
        {
            if (store is IAsyncDisposable disposable)
                await disposable.DisposeAsync().ConfigureAwait(false);
        }
    }

    // §4.2, §4.3: the totals, or null after XPD071.
    private async Task<StatsReport?> ReadAsync(IHistoryStore store, Setup setup, CancellationToken cancellationToken)
    {
        string branch = Branch(setup.HistoryRef);
        try
        {
            if (await store.OpenAsync(cancellationToken).ConfigureAwait(false) is not { } snapshot)
            {
                Raise(Unavailable(
                    $"No local copy of the history branch `origin/{branch}`. "
                    + $"Fetch it first: `git fetch origin +refs/heads/{branch}:refs/remotes/origin/{branch}`."));
                return null;
            }

            // Spec 026 §3.2's readers take a branch without meta.json as empty history; zeros would mislead.
            if (await snapshot.ReadAsync(HistoryPaths.Meta, cancellationToken).ConfigureAwait(false) is null)
            {
                Raise(Unavailable($"`origin/{branch}` is not Xping history (no {HistoryPaths.Meta})."));
                return null;
            }

            HistoryView view = await HistoryView.LoadAsync(snapshot, new HistoryReadOptions { Window = setup.Window }, cancellationToken)
                .ConfigureAwait(false);
            RaiseAll(view.Diagnostics);
            if (view.IsUnusable)
            {
                Raise(Unreadable(setup.HistoryRef));
                return null;
            }

            if (await ChangesAsync(snapshot, setup.HistoryRef, cancellationToken).ConfigureAwait(false) is not { } changes)
                return null;

            return HistoryTotals.Compute(view, changes.Valid, changes.Skipped);
        }
        catch (HistoryStoreException ex)
        {
            // A blob a blobless clone lacks: the message has the --refetch hint (Spec 026 §5.5).
            Raise(ex.ToDiagnostic());
            Raise(Unreadable(setup.HistoryRef));
            return null;
        }
    }

    // §4.3 steps 3 and 4: every change file in one batch. One of a newer major makes the whole history unavailable.
    private async Task<ChangeFiles?> ChangesAsync(IHistorySnapshot snapshot, string historyRef, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> paths = snapshot.List(HistoryPaths.Changes);
        IReadOnlyDictionary<string, ReadOnlyMemory<byte>> files = paths.Count == 0
            ? new Dictionary<string, ReadOnlyMemory<byte>>(StringComparer.Ordinal)
            : await snapshot.ReadManyAsync(paths, cancellationToken).ConfigureAwait(false);

        HistoryRead<ChangeFile>[] reads =
        [
            .. paths.Where(files.ContainsKey).Order(StringComparer.Ordinal).Select(path => HistoryJson.ReadChange(files[path], path)),
        ];

        if (reads.FirstOrDefault(r => r.Status == HistoryReadStatus.NewerMajor) is { } newer)
        {
            Raise(newer.Diagnostic!);
            Raise(Unreadable(historyRef));
            return null;
        }

        HistoryRead<ChangeFile>[] invalid = [.. reads.Where(r => !r.IsValid)];
        RaiseAll(invalid.Select(r => r.Diagnostic!));
        return new ChangeFiles([.. reads.Where(r => r.IsValid).Select(r => r.Value!)], invalid.Length);
    }

    // §4.1: the repo root, .xping.yml from the working tree (Spec 005 §10's read commands), the ref.
    private Setup? ReadConfig(StatsOptions options)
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
                DiagnosticCodes.WorkspaceUnavailable, "The current directory is not in a git repository. Run `xping stats` inside the clone."));
            return null;
        }

        _scrubber = Scrubber(root);
        string? loadedRoot = null;
        RepoConfigLoad load = RepoConfig.Load(_cli, ref loadedRoot);
        RaiseAll(load.Diagnostics);
        if (load.Config is not { } config)
            return null;

        HistoryConfig history = config.Config.History;
        return new Setup(root, ConfigPrecedence.HistoryRef(options.HistoryRef, history), history.Window);
    }

    private static Diagnostic Unreadable(string historyRef) =>
        Unavailable($"History on `origin/{Branch(historyRef)}` can't be read; no totals printed.");

    private static Diagnostic Unavailable(string message) => DiagnosticCodes.Create(DiagnosticCodes.StatsHistoryUnavailable, message);

    private static string Branch(string historyRef)
    {
        const string Heads = "refs/heads/";
        return historyRef.StartsWith(Heads, StringComparison.Ordinal) ? historyRef[Heads.Length..] : historyRef;
    }

    private MessageScrubber Scrubber(string? root) => new(
        root ?? _cli.Workspace.CurrentDirectory,
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Redaction.Snapshot());

    // Each diagnostic on stderr once, as it is raised; never in the totals (§7).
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

    /// <summary>What §4.1 found.</summary>
    private sealed record Setup(string Root, string HistoryRef, int Window);

    /// <summary>§4.3's change files: the valid ones, and how many were skipped.</summary>
    private sealed record ChangeFiles(IReadOnlyList<ChangeFile> Valid, int Skipped);
}
