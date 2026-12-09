// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Xping.Core.Diagnostics;
using Xping.Core.Runs;
using Xping.History.Git;
using Xping.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.Pipeline;

/// <summary>
/// The XPD056 diagnostics every command that writes history shares (Spec 040 §5, §6.1; Spec 041 §5,
/// §8): <c>record</c>, <c>compact</c> and <c>history repair</c>. Each message names the command.
/// </summary>
/// <remarks>
/// Branch and ref names are code spans: on a push run they are set by whoever pushed, so they are
/// quoted, never trusted (Spec 008 §4.4). <see cref="Hosting.DiagnosticPrinter"/> makes them printable.
/// </remarks>
internal static class WriteRefusals
{
    /// <summary>No CI context: none detected, or <c>--provider none</c>.</summary>
    /// <param name="providerNone">Whether <c>--provider none</c> turned CI off.</param>
    /// <param name="command">The write command the message names.</param>
    /// <returns>XPD056.</returns>
    public static Diagnostic NoContext(bool providerNone, string command) => Refused(
        providerNone
            ? $"{command} runs only in CI: --provider none turns CI off."
            : $"{command} runs only in CI: no CI provider detected.");

    /// <summary>The gate: why <see cref="ProviderCapabilities.HistoryWrite"/> is off.</summary>
    /// <param name="reason">The capability's reason.</param>
    /// <param name="context">The completed context.</param>
    /// <param name="command">The write command the message names.</param>
    /// <returns>XPD056.</returns>
    public static Diagnostic For(CapabilityReason reason, ProviderContext context, string command)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Refused(reason switch
        {
            CapabilityReason.NotDefaultBranch when context.Event is RunEvent.Push or RunEvent.Scheduled or RunEvent.Manual =>
                $"History is written only from the default branch {Code(context.DefaultBranch)}; this run is on {Code(context.Branch)}.",
            CapabilityReason.NotDefaultBranch =>
                $"History is written only from default-branch runs; this is a {JsonNamingPolicy.CamelCase.ConvertName(context.Event.ToString())} run.",
            CapabilityReason.DefaultBranchUnknown =>
                $"The default branch is unknown, so {command} can't tell whether this run may write history." + UnknownBranchHint(context, command),
            CapabilityReason.NoToken =>
                $"XPING_HISTORY_TOKEN is not set. {command} writes history only with the writer credential, never the job token.",
            CapabilityReason.UnsupportedRepository =>
                "History can't be written: the repository isn't hosted by the CI provider.",
            _ => $"History can't be written from this run ({reason}).",
        });
    }

    /// <summary>No history remote (Spec 026 §3.1).</summary>
    /// <param name="reason">Spec 026 §3.1's reason.</param>
    /// <returns>XPD056.</returns>
    public static Diagnostic NoRemote(string reason) => Refused($"History can't be written: {reason}.");

    /// <summary>A newer major in <c>meta.json</c>, <c>state.json</c> or any other history file.</summary>
    /// <param name="historyRef">The history ref.</param>
    /// <param name="command">The write command the message names.</param>
    /// <returns>XPD056.</returns>
    public static Diagnostic NewerHistory(string historyRef, string command) =>
        Refused($"History on {Code(historyRef)} was written by a newer Xping; upgrade to {command}.");

    /// <summary>An invalid <c>meta.json</c>. <c>record</c> only: <c>compact</c> leaves it to verification (Spec 041 §4.4).</summary>
    /// <param name="historyRef">The history ref.</param>
    /// <param name="command">The write command the message names.</param>
    /// <returns>XPD056.</returns>
    public static Diagnostic InvalidMeta(string historyRef, string command) =>
        Refused($"History on {Code(historyRef)} has an invalid meta.json; {command} writes nothing into it.");

    /// <summary>The branch exists without <c>meta.json</c> (Spec 026 §3.2).</summary>
    /// <param name="historyRef">The history ref.</param>
    /// <param name="command">The write command the message names.</param>
    /// <param name="looksLikeHistory">The tip has <c>runs/</c> or <c>stats/</c>: adds Spec 084 §4.2's hint.</param>
    /// <returns>XPD056.</returns>
    public static Diagnostic NotHistory(string historyRef, string command, bool looksLikeHistory = false) => Refused(
        $"Branch {Code(historyRef)} exists and isn't Xping history (no meta.json); {command} never writes into it."
        + (looksLikeHistory
            ? " If meta.json was deleted, `xping history verify` reports it and `xping history repair` restores it."
            : string.Empty));

    /// <summary>A store failure (Spec 040 §6.1, Spec 041 §6.1).</summary>
    /// <param name="exception">The failure; its message is already scrubbed by the store.</param>
    /// <param name="historyRef">The history ref.</param>
    /// <param name="command">The write command the message names.</param>
    /// <param name="looksLikeHistory">The tip has <c>runs/</c> or <c>stats/</c>: a <c>NotHistory</c> refusal adds the repair hint.</param>
    /// <returns>XPD056 for a setup failure; null for a transient one, which is XPD059.</returns>
    public static Diagnostic? For(HistoryStoreException exception, string historyRef, string command, bool looksLikeHistory = false)
    {
        ArgumentNullException.ThrowIfNull(exception);
        string message = exception.Message.TrimEnd('.', ' ');
        return exception.Failure switch
        {
            HistoryStoreFailure.AuthenticationFailed => Refused($"The writer credential was rejected: {message}."),
            HistoryStoreFailure.RefProtected => Refused(
                $"The server refused the push to {Code(historyRef)}: {message}. "
                + "Let the writer credential push to that branch: exempt it from branch protection or rulesets, as `xping init`'s setup steps say."),
            HistoryStoreFailure.NotHistory => NotHistory(historyRef, command, looksLikeHistory),
            _ => null,
        };
    }

    /// <summary>The cause in an XPD059 message: what the store gave up on (Spec 040 §6.2, Spec 041 §6.3).</summary>
    /// <param name="failure">A transient failure.</param>
    /// <returns>The cause, lowercase, no final period.</returns>
    public static string TransientCause(HistoryStoreFailure failure) => failure switch
    {
        HistoryStoreFailure.Timeout => "the push timed out",
        HistoryStoreFailure.PushRetriesExhausted => "10 pushes lost the race",
        HistoryStoreFailure.Unreadable => "the history couldn't be read",
        _ => "the remote was unreachable",
    };

    /// <summary>An XPD056 with <paramref name="message"/>.</summary>
    /// <param name="message">The message.</param>
    /// <returns>XPD056.</returns>
    public static Diagnostic Refused(string message) => DiagnosticCodes.Create(DiagnosticCodes.HistoryWriteRefused, message);

    /// <summary>A branch or ref name as a code span.</summary>
    /// <param name="value">The name; null is "(unknown)".</param>
    /// <returns>The span.</returns>
    public static string Code(string? value) =>
        value is null ? "(unknown)" : "`" + value.Replace('`', '\'') + "`";

    // Spec 008 §6: GitHub and Azure DevOps name the default branch only through their API.
    private static string UnknownBranchHint(ProviderContext context, string command)
    {
        string hint = context.Branch is null
            ? BranchVariable(context) is { } variable
                ? $" The branch isn't known either: set {variable} (XPD020)."
                : " The branch isn't known either: XPD020 names the CI variable that is missing."
            : string.Empty;
        if (context.DefaultBranch is null)
        {
            hint += context.Provider switch
            {
                SessionCiProvider.GitHub => $" Map GITHUB_TOKEN into the {command} step so the default branch can be looked up.",
                SessionCiProvider.AzureDevOps => $" Map SYSTEM_ACCESSTOKEN into the {command} step so the default branch can be looked up.",
                _ => string.Empty,
            };
        }

        return hint;
    }

    // The variable each provider's context reader takes the branch from (Spec 008 §8).
    private static string? BranchVariable(ProviderContext context)
    {
        bool pullRequest = context.Event == RunEvent.PullRequest;
        return context.Provider switch
        {
            SessionCiProvider.GitHub => pullRequest ? "GITHUB_HEAD_REF" : "GITHUB_REF_NAME",
            SessionCiProvider.GitLab => pullRequest ? "CI_MERGE_REQUEST_SOURCE_BRANCH_NAME" : "CI_COMMIT_BRANCH",
            SessionCiProvider.AzureDevOps => pullRequest ? "SYSTEM_PULLREQUEST_SOURCEBRANCH" : "BUILD_SOURCEBRANCH",
            _ => null,
        };
    }
}
