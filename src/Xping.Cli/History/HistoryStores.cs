// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Hosting;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Core.Results;
using Xping.Core.Runs;
using Xping.History.Git;
using Xping.History.Model;
using Xping.Providers;

namespace Xping.Cli.History;

/// <summary>
/// The one place that opens a history store (Spec 026 §7). Commands never build
/// <see cref="GitHistoryStore"/> themselves: this picks the remote and the credential, runs the ref
/// checks, and lets only a default-branch CI run with the writer credential write.
/// </summary>
/// <param name="git">Runs every git call.</param>
/// <param name="time">The clock for <c>meta.json</c>, commit dates and the push back-off.</param>
internal sealed class HistoryStores(GitRunner git, TimeProvider time)
{
    private const string OriginHead = "refs/remotes/origin/HEAD";
    private const string OriginPrefix = "refs/remotes/origin/";

    /// <summary>Opens history for reading: <c>check</c>.</summary>
    /// <param name="provider">The resolved provider; no context outside CI.</param>
    /// <param name="historyRef">The resolved <c>history.ref</c> (config and <c>--history-ref</c>).</param>
    /// <param name="repoRoot">The repository's folder, for the local ref.</param>
    /// <param name="local">
    /// <c>check --local</c> or batch mode (Q21): read <c>refs/remotes/origin/&lt;ref&gt;</c> even in CI.
    /// </param>
    /// <param name="cancellationToken">Cancels the local git calls.</param>
    /// <returns>
    /// The store; or none with XPD042 when there is no remote (the command goes on without
    /// history); or a refusal with XPD043.
    /// </returns>
    public HistoryStoreOpening OpenForRead(
        ProviderResolution provider, string historyRef, string repoRoot, bool local, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentException.ThrowIfNullOrEmpty(historyRef);
        ArgumentException.ThrowIfNullOrEmpty(repoRoot);

        if (CheckRef(provider.Context, historyRef, repoRoot, cancellationToken) is { } refused)
            return HistoryStoreOpening.Refused(HistoryRefusalKind.RefRefused, refused);

        if (local || provider.Adapter is null || provider.Context is null)
            return HistoryStoreOpening.Opened(GitHistoryStore.LocalRef(git, repoRoot, historyRef), remote: null);

        HistoryRemoteResult remote = provider.Adapter.HistoryRemote(provider.Context, provider.Secrets);
        if (remote.Remote is null)
            return HistoryStoreOpening.WithoutHistory(Unavailable(remote));

        // A reader never holds the writer credential.
        return HistoryStoreOpening.Opened(Remote(remote.Remote with { Write = null }, historyRef, writable: false), remote.Remote with { Write = null });
    }

    /// <summary>
    /// Opens history for <c>history verify</c>: as <see cref="OpenForRead"/> with a remote, for
    /// <see cref="GitHistoryStore.FetchFullAsync"/>. A local ref can't be replayed against the server,
    /// so outside CI it is refused.
    /// </summary>
    /// <param name="provider">The resolved provider.</param>
    /// <param name="historyRef">The resolved <c>history.ref</c>.</param>
    /// <param name="repoRoot">The repository's folder.</param>
    /// <param name="cancellationToken">Cancels the local git calls.</param>
    /// <returns>The store, or a refusal.</returns>
    public HistoryStoreOpening OpenForVerify(
        ProviderResolution provider, string historyRef, string repoRoot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);
        if (provider.Adapter is null || provider.Context is null)
        {
            return HistoryStoreOpening.Refused(
                HistoryRefusalKind.NotInCi,
                "history verify runs only in CI: a local copy of the history branch can't be checked against the server.");
        }

        HistoryStoreOpening read = OpenForRead(provider, historyRef, repoRoot, local: false, cancellationToken);
        return read.Store is null && read.Refusal is null
            ? HistoryStoreOpening.Refused(HistoryRefusalKind.NoRemote, read.Diagnostics[0].Message, read.Diagnostics)
            : read;
    }

    /// <summary>
    /// Opens history for writing: <c>record</c>, <c>compact</c>, <c>backfill</c>, <c>history repair</c>.
    /// Only where <see cref="ProviderCapabilities.HistoryWrite"/> is available (a default-branch run
    /// with <c>XPING_HISTORY_TOKEN</c>), and only with the writer credential: never the job token or
    /// the API token (Q7).
    /// </summary>
    /// <param name="provider">The resolved provider.</param>
    /// <param name="historyRef">The resolved <c>history.ref</c>.</param>
    /// <param name="repoRoot">The repository's folder.</param>
    /// <param name="cancellationToken">Cancels the local git calls.</param>
    /// <returns>A writable store, or a refusal with the capability's reason.</returns>
    public HistoryStoreOpening OpenForWrite(
        ProviderResolution provider, string historyRef, string repoRoot, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentException.ThrowIfNullOrEmpty(historyRef);

        if (provider.Adapter is null || provider.Context is null)
            return HistoryStoreOpening.Refused(HistoryRefusalKind.NotInCi, "History is written only in CI, by a default-branch run.");

        Capability capability = provider.Context.Capabilities.HistoryWrite;
        if (!capability.IsAvailable)
        {
            return HistoryStoreOpening.Refused(
                HistoryRefusalKind.WriteUnavailable, WriteUnavailableMessage(capability.Reason), reason: capability.Reason);
        }

        if (CheckRef(provider.Context, historyRef, repoRoot, cancellationToken) is { } refused)
            return HistoryStoreOpening.Refused(HistoryRefusalKind.RefRefused, refused);

        HistoryRemoteResult remote = provider.Adapter.HistoryRemote(provider.Context, provider.Secrets);
        if (remote.Remote is null)
        {
            Diagnostic unavailable = Unavailable(remote);
            return HistoryStoreOpening.Refused(
                HistoryRefusalKind.WriteUnavailable, unavailable.Message, [unavailable], CapabilityReason.UnsupportedRepository);
        }

        // The capability says the writer token is set; the writer alone fetches and pushes.
        if (remote.Remote.Write is null)
        {
            return HistoryStoreOpening.Refused(
                HistoryRefusalKind.WriteUnavailable, WriteUnavailableMessage(CapabilityReason.NoToken), reason: CapabilityReason.NoToken);
        }

        GitHistoryRemote writer = remote.Remote with { Read = null };
        return HistoryStoreOpening.Opened(Remote(writer, historyRef, writable: true), writer);
    }

    private static string WriteUnavailableMessage(CapabilityReason reason) => reason switch
    {
        CapabilityReason.NoToken => "History is not written: XPING_HISTORY_TOKEN is not set.",
        CapabilityReason.NotDefaultBranch => "History is not written: only a push, scheduled or manual run on the default branch writes it.",
        CapabilityReason.DefaultBranchUnknown => "History is not written: the branch or the default branch is unknown.",
        CapabilityReason.UnsupportedRepository => "History is not written: the repository isn't hosted by the CI provider.",
        _ => $"History is not written ({reason}).",
    };

    private static Diagnostic Unavailable(HistoryRemoteResult remote) =>
        DiagnosticCodes.Create(DiagnosticCodes.HistoryUnavailable, $"History is unavailable: {remote.UnavailableReason}.");

    private GitHistoryStore Remote(GitHistoryRemote remote, string historyRef, bool writable)
    {
        // Spec 008 §7 registered the raw tokens; the header value is a second form a log could show.
        foreach (string secret in new[] { remote.Read, remote.Write }.SelectMany(c => c?.SecretForms ?? []))
            Redaction.AddSecret(secret);

        return GitHistoryStore.Remote(
            git,
            new GitHistoryStoreOptions(
                remote,
                historyRef,
                writable,
                new HistoryProducer(ProducerInfo.XpingName, XpingApp.InformationalVersion),
                time,
                (delay, ct) => Task.Delay(delay, time, ct),
                Jitter));
    }

    // Spreads retrying writers apart; timing only, never content.
#pragma warning disable CA5394 // Not security-relevant: back-off jitter.
    private static double Jitter() => 0.5 + (Random.Shared.NextDouble() * 0.5);
#pragma warning restore CA5394

    /// <summary>
    /// The ref checks (§3.2): in CI the context's default branch, and its branch where it is the one
    /// being built; outside CI <c>origin/HEAD</c>'s target and the checked-out branch.
    /// </summary>
    private Diagnostic? CheckRef(ProviderContext? context, string historyRef, string repoRoot, CancellationToken cancellationToken)
    {
        if (context is not null)
        {
            string? current = context.Event is RunEvent.Push or RunEvent.Scheduled or RunEvent.Manual ? context.Branch : null;
            return HistoryRefGuard.Check(historyRef, context.DefaultBranch, current);
        }

        return HistoryRefGuard.Check(historyRef, LocalDefaultBranch(repoRoot, cancellationToken), LocalBranch(repoRoot, cancellationToken));
    }

    private string? LocalDefaultBranch(string repoRoot, CancellationToken cancellationToken)
    {
        string? target = SymbolicRef(repoRoot, ["symbolic-ref", "--quiet", OriginHead], cancellationToken);
        return target is not null && target.StartsWith(OriginPrefix, StringComparison.Ordinal) && target.Length > OriginPrefix.Length
            ? target[OriginPrefix.Length..]
            : null;
    }

    private string? LocalBranch(string repoRoot, CancellationToken cancellationToken) =>
        SymbolicRef(repoRoot, ["symbolic-ref", "--quiet", "--short", "HEAD"], cancellationToken);

    // Unknown (no origin/HEAD, a detached HEAD, not a repo) isn't checked.
    private string? SymbolicRef(string repoRoot, string[] arguments, CancellationToken cancellationToken)
    {
        try
        {
            GitResult result = git.Run(repoRoot, arguments, cancellationToken);
            return result.Succeeded && result.FirstLine.Length > 0 ? result.FirstLine : null;
        }
        catch (GitException)
        {
            return null;
        }
    }
}

/// <summary>Why <see cref="HistoryStores"/> refused to open a store.</summary>
internal enum HistoryRefusalKind
{
    /// <summary><c>history.ref</c> is the default or current branch (XPD043, exit 2).</summary>
    RefRefused,

    /// <summary>The command needs CI: a write, or <c>history verify</c> (exit 2 for verify).</summary>
    NotInCi,

    /// <summary><c>history verify</c> in CI with no remote (XPD042 says why).</summary>
    NoRemote,

    /// <summary>
    /// <see cref="ProviderCapabilities.HistoryWrite"/> is off, or there is no remote to write to: the
    /// write commands (Specs 040, 041) map the reason to their message and exit code.
    /// </summary>
    WriteUnavailable,
}

/// <summary>Why a store wasn't opened.</summary>
/// <param name="Kind">The kind of refusal.</param>
/// <param name="Message">What to tell the user; never a secret.</param>
/// <param name="Reason">For <see cref="HistoryRefusalKind.WriteUnavailable"/>: the capability's reason.</param>
internal sealed record HistoryRefusal(HistoryRefusalKind Kind, string Message, CapabilityReason? Reason)
{
    /// <summary>
    /// <see cref="ExitCodes.InputError"/> for a wrong <c>history.ref</c> and for <c>history verify</c>
    /// outside CI or without a remote; null where the write command decides.
    /// </summary>
    public int? ExitCode => Kind == HistoryRefusalKind.WriteUnavailable ? null : ExitCodes.InputError;
}

/// <summary>
/// What <see cref="HistoryStores"/> opened: a store, or none with XPD042 (a read goes on without
/// history), or a refusal. The caller disposes the store.
/// </summary>
/// <param name="Store">The store.</param>
/// <param name="Remote">The remote it talks to, with only the credential it uses; null for the local ref.</param>
/// <param name="Diagnostics">XPD042 or XPD043.</param>
/// <param name="Refusal">Why nothing was opened when the command must stop or decide.</param>
internal sealed record HistoryStoreOpening(
    GitHistoryStore? Store, GitHistoryRemote? Remote, IReadOnlyList<Diagnostic> Diagnostics, HistoryRefusal? Refusal)
{
    public static HistoryStoreOpening Opened(GitHistoryStore store, GitHistoryRemote? remote) => new(store, remote, [], null);

    public static HistoryStoreOpening WithoutHistory(Diagnostic unavailable) => new(null, null, [unavailable], null);

    public static HistoryStoreOpening Refused(HistoryRefusalKind kind, Diagnostic diagnostic) =>
        new(null, null, [diagnostic], new HistoryRefusal(kind, diagnostic.Message, null));

    public static HistoryStoreOpening Refused(
        HistoryRefusalKind kind, string message, IReadOnlyList<Diagnostic>? diagnostics = null, CapabilityReason? reason = null) =>
        new(null, null, diagnostics ?? [], new HistoryRefusal(kind, message, reason));
}
