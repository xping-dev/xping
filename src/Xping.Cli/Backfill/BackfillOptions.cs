// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.History.Stores;
using Xping.Providers;
using Xping.Providers.Backfill;

namespace Xping.Cli.Backfill;

/// <summary><c>xping backfill</c>'s options (Spec 052 §3, §10).</summary>
/// <param name="Since"><c>--since</c>; null for now − <c>history.retainDays</c>.</param>
/// <param name="MaxRuns"><c>--max-runs</c>; null for no limit.</param>
/// <param name="HistoryRef"><c>--history-ref</c>; null for the config's.</param>
/// <param name="Provider"><c>--provider</c>.</param>
/// <param name="DryRun"><c>--dry-run</c>: every stage, nothing appended.</param>
/// <param name="SourceOptions">The source options (§3), passed to <c>CreateBackfillSource</c> (§4.4).</param>
internal sealed record BackfillOptions(
    DateTimeOffset? Since,
    int? MaxRuns,
    string? HistoryRef,
    ProviderChoice Provider,
    bool DryRun,
    BackfillSourceOptions SourceOptions);

/// <summary>
/// One batch's limits (§4.8): <see cref="BatchRuns"/> runs, and the store's own per-call limits
/// (Spec 026 §6.2). Tests lower them.
/// </summary>
/// <param name="BatchRuns">The most runs per append.</param>
/// <param name="MaxFiles">The most files per append.</param>
/// <param name="MaxBytes">The most bytes per append.</param>
internal sealed record BackfillLimits(int BatchRuns = 100, int MaxFiles = AppendLimits.MaxFiles, long MaxBytes = AppendLimits.MaxBytes);
