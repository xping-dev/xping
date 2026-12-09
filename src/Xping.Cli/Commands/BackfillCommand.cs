// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.CommandLine;
using System.Globalization;
using Xping.Cli.Backfill;
using Xping.Providers.Backfill;

namespace Xping.Cli.Commands;

/// <summary><c>xping backfill</c>: import past default-branch test results from the CI provider's API (Spec 052).</summary>
internal static class BackfillCommand
{
    public static Command Create(CliContext context)
    {
        var since = new Option<DateTimeOffset?>("--since")
        {
            Description = "Import runs that started on or after this time (ISO 8601; a date alone is midnight UTC). "
                + "Default: now minus history.retainDays.",
            CustomParser = result =>
            {
                string value = result.Tokens.Count == 0 ? string.Empty : result.Tokens[^1].Value;
                if (ParseSince(value) is { } parsed)
                    return parsed;
                result.AddError($"--since '{value}' is not an ISO 8601 date or time.");
                return null;
            },
        };
        var maxRuns = new Option<int?>("--max-runs")
        {
            Description = "Add at most this many runs; runs already in history or without results don't count. Default: no limit.",
        };
        maxRuns.Validators.Add(result =>
        {
            // Read from the token: the parser runs validators even when conversion failed.
            if (result.Tokens.Count > 0
                && int.TryParse(result.Tokens[^1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
                && value < 1)
            {
                result.AddError("--max-runs must be 1 or more.");
            }
        });

        var historyRef = CommonOptions.HistoryRef();
        var dryRun = CommonOptions.DryRun();
        var provider = CommonOptions.Provider();

        var command = new Command(
            "backfill",
            "Import past default-branch test results from the CI provider into history. "
                + "Runs once, in a manual default-branch job with the writer credential, followed by compact.")
        {
            since, maxRuns, historyRef, dryRun, provider,
        };

        // TODO(spec 055): --artifact and --workflow, parsed into BackfillSourceOptions.
        command.SetAction((parseResult, cancellationToken) =>
        {
            BackfillOptions options = new(
                parseResult.GetValue(since),
                parseResult.GetValue(maxRuns),
                parseResult.GetValue(historyRef),
                parseResult.GetValue(provider),
                parseResult.GetValue(dryRun),
                BackfillSourceOptions.None);
            return BackfillPipeline.Create(context).RunAsync(options, cancellationToken);
        });
        return command;
    }

    /// <summary>§3: ISO 8601; a date alone, or a time without an offset, is UTC.</summary>
    /// <param name="value">The token.</param>
    /// <returns>The time; null when it doesn't parse.</returns>
    internal static DateTimeOffset? ParseSince(string value) =>
        DateTimeOffset.TryParseExact(
            value, IsoFormats, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset parsed)
            ? parsed
            : null;

    // Exact forms only: a culture parse would read 1/2/2026 as a US date and skip the exit 64.
    private static readonly string[] IsoFormats =
    [
        "yyyy-MM-dd",
        "yyyy-MM-dd'T'HH:mm",
        "yyyy-MM-dd'T'HH:mm:ss",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF",
        "yyyy-MM-dd'T'HH:mmK",
        "yyyy-MM-dd'T'HH:mm:ssK",
        "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK",
    ];
}
