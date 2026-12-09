// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Xping.Core.Diagnostics;
using Xping.Core.Runs;
using Xping.History.Git;
using Xping.History.Projection;
using Xping.Providers;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Cli.Record;

/// <summary>
/// The XPD056 diagnostics of <c>record</c> (Spec 040 §5, §6.1), and the XPD059 split of the store's
/// failures (§6.2).
/// </summary>
/// <remarks>
/// Branch and ref names are code spans: on a push run they are set by whoever pushed, so they are
/// quoted, never trusted (Spec 008 §4.4). <see cref="Hosting.DiagnosticPrinter"/> makes them printable.
/// </remarks>
internal static class RecordRefusals
{
    /// <summary>No CI context: none detected, or <c>--provider none</c>.</summary>
    /// <param name="providerNone">Whether <c>--provider none</c> turned CI off.</param>
    /// <param name="command">The write command the message names: <c>record</c> or <c>history repair</c> (Spec 084 §6).</param>
    /// <returns>XPD056.</returns>
    public static Diagnostic NoContext(bool providerNone, string command = "record") => Refused(
        providerNone
            ? $"{command} runs only in CI: --provider none turns CI off."
            : $"{command} runs only in CI: no CI provider detected.");

    /// <summary>The gate (§4.2): why <see cref="ProviderCapabilities.HistoryWrite"/> is off.</summary>
    /// <param name="reason">The capability's reason.</param>
    /// <param name="context">The completed context.</param>
    /// <param name="command">The write command the message names: <c>record</c> or <c>history repair</c> (Spec 084 §6).</param>
    /// <returns>XPD056.</returns>
    public static Diagnostic For(CapabilityReason reason, ProviderContext context, string command = "record")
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

    /// <summary>A projection refused one environment (§4.7).</summary>
    /// <param name="refusal">Why.</param>
    /// <param name="environmentKey">The environment's key.</param>
    /// <returns>XPD056.</returns>
    public static Diagnostic For(RunProjectionRefusal refusal, string environmentKey)
    {
        string why = refusal switch
        {
            RunProjectionRefusal.NoRunId => "the provider's run id is unknown",
            RunProjectionRefusal.InvalidCommitSha => "the commit SHA is missing or not a full SHA",
            RunProjectionRefusal.InvalidJobAttempt => "the job attempt is empty",
            RunProjectionRefusal.NoStartTime => "no start time is known: no job or run start from the provider, and no result file has one",
            _ => refusal.ToString(),
        };
        return Refused($"Run not recorded ({Code(environmentKey)}): {why}.");
    }

    /// <summary>A run file over 64 MiB (§4.7, Spec 006 §9.3).</summary>
    /// <param name="path">Its path.</param>
    /// <returns>XPD056.</returns>
    public static Diagnostic TooLarge(string path) => Refused($"Run not recorded: {path} would be over 64 MiB.");

    /// <summary>No history remote (§4.6, Spec 026 §3.1).</summary>
    /// <param name="reason">Spec 026 §3.1's reason.</param>
    /// <returns>XPD056.</returns>
    public static Diagnostic NoRemote(string reason) => Refused($"History can't be written: {reason}.");

    /// <summary>A newer major in <c>meta.json</c> or <c>state.json</c> (§4.6).</summary>
    /// <param name="historyRef">The history ref.</param>
    /// <returns>XPD056.</returns>
    public static Diagnostic NewerHistory(string historyRef) =>
        Refused($"History on {Code(historyRef)} was written by a newer Xping; upgrade to record.");

    /// <summary>An invalid <c>meta.json</c> (§4.6).</summary>
    /// <param name="historyRef">The history ref.</param>
    /// <returns>XPD056.</returns>
    public static Diagnostic InvalidMeta(string historyRef) =>
        Refused($"History on {Code(historyRef)} has an invalid meta.json; record writes nothing into it.");

    /// <summary>A store failure (§6.1, §6.2).</summary>
    /// <param name="exception">The failure; its message is already scrubbed by the store.</param>
    /// <param name="historyRef">The history ref.</param>
    /// <param name="looksLikeHistory">
    /// The tip has <c>runs/</c> or <c>stats/</c>: a <c>NotHistory</c> refusal adds Spec 041 §4.4's hint.
    /// </param>
    /// <returns>XPD056 for a setup failure; null for a transient one, which is XPD059 (<see cref="NotWritten"/>).</returns>
    public static Diagnostic? For(HistoryStoreException exception, string historyRef, bool looksLikeHistory = false)
    {
        ArgumentNullException.ThrowIfNull(exception);
        string message = exception.Message.TrimEnd('.', ' ');
        return exception.Failure switch
        {
            HistoryStoreFailure.AuthenticationFailed => Refused($"The writer credential was rejected: {message}."),
            HistoryStoreFailure.RefProtected => Refused(
                $"The server refused the push to {Code(historyRef)}: {message}. "
                + "Let the writer credential push to that branch: exempt it from branch protection or rulesets, as `xping init`'s setup steps say."),
            HistoryStoreFailure.NotHistory => Refused(
                $"Branch {Code(historyRef)} exists and isn't Xping history (no meta.json); record never writes into it."
                + (looksLikeHistory
                    ? " If meta.json was deleted, `xping history verify` reports it and `xping history repair` restores it."
                    : string.Empty)),
            _ => null,
        };
    }

    /// <summary>XPD059: the store gave up on a transient failure (§6.2).</summary>
    /// <param name="failure">The failure.</param>
    /// <param name="notWritten">After a split append whose earlier calls landed: the run files not written.</param>
    /// <param name="total">How many run files there were in all.</param>
    /// <returns>XPD059.</returns>
    public static Diagnostic NotWritten(HistoryStoreFailure failure, IReadOnlyList<string>? notWritten = null, int total = 0)
    {
        string cause = failure switch
        {
            HistoryStoreFailure.Timeout => "the push timed out",
            HistoryStoreFailure.PushRetriesExhausted => "10 pushes lost the race",
            HistoryStoreFailure.Unreadable => "the history couldn't be read",
            _ => "the remote was unreachable",
        };
        string what = notWritten is null
            ? "this run is not in history"
            : $"{notWritten.Count} of {total} run files are not in history: {string.Join(", ", notWritten)}";
        return DiagnosticCodes.Create(DiagnosticCodes.HistoryNotWritten, $"History not written: {cause}; {what}.");
    }

    private static Diagnostic Refused(string message) => DiagnosticCodes.Create(DiagnosticCodes.RecordRefused, message);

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

    private static string Code(string? value) =>
        value is null ? "(unknown)" : "`" + value.Replace('`', '\'') + "`";
}
