// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Pipeline;
using Xping.Core.Diagnostics;
using Xping.History.Git;
using Xping.History.Projection;

namespace Xping.Cli.Record;

/// <summary>
/// <c>record</c>'s own diagnostics: the projection refusals and <c>TooLarge</c> (XPD056, Spec 040 §8),
/// and its XPD059 message (§6.2). The refusals every write command shares are <see cref="WriteRefusals"/>.
/// </summary>
internal static class RecordRefusals
{
    /// <summary>The command, as the shared refusals name it.</summary>
    public const string Command = "record";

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
        return WriteRefusals.Refused($"Run not recorded ({WriteRefusals.Code(environmentKey)}): {why}.");
    }

    /// <summary>A run file over 64 MiB (§4.7, Spec 006 §9.3).</summary>
    /// <param name="path">Its path.</param>
    /// <returns>XPD056.</returns>
    public static Diagnostic TooLarge(string path) => WriteRefusals.Refused($"Run not recorded: {path} would be over 64 MiB.");

    /// <summary>XPD059: the store gave up on a transient failure (§6.2).</summary>
    /// <param name="failure">The failure.</param>
    /// <param name="notWritten">After a split append whose earlier calls landed: the run files not written.</param>
    /// <param name="total">How many run files there were in all.</param>
    /// <returns>XPD059.</returns>
    public static Diagnostic NotWritten(HistoryStoreFailure failure, IReadOnlyList<string>? notWritten = null, int total = 0)
    {
        string what = notWritten is null
            ? "this run is not in history"
            : $"{notWritten.Count} of {total} run files are not in history: {string.Join(", ", notWritten)}";
        return DiagnosticCodes.Create(
            DiagnosticCodes.HistoryNotWritten, $"History not written: {WriteRefusals.TransientCause(failure)}; {what}.");
    }
}
