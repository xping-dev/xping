// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.History.Fold;

namespace Xping.Cli.Compact;

/// <summary>What one compaction did, as Spec 041 §4.8's stdout lines say it.</summary>
/// <param name="FoldedRuns">The runs folded.</param>
/// <param name="ShardsWritten">The shard files written.</param>
/// <param name="ShardsRemoved">The shard files deleted: emptied by an alias merge or a window cut.</param>
/// <param name="PrunedRuns">The folded runs deleted by retention.</param>
/// <param name="Cutoff">now − retainDays: runs started before it are pruned.</param>
/// <param name="RetainDays">The retention used.</param>
/// <param name="DroppedRuns">The pending runs retention already passed, deleted unfolded.</param>
/// <param name="PrunedBefore">The stored <c>prunedBefore</c> (§4.4) the dropped runs started before.</param>
/// <param name="FoldedChanges">The change files folded into the change totals and deleted (Spec 083 §5.4).</param>
internal sealed record CompactSummary(
    int FoldedRuns,
    int ShardsWritten,
    int ShardsRemoved,
    int PrunedRuns,
    DateTimeOffset Cutoff,
    int RetainDays,
    IReadOnlyList<string> DroppedRuns,
    DateTimeOffset? PrunedBefore,
    int FoldedChanges)
{
    /// <summary>The summary of a plan.</summary>
    /// <param name="plan">A plan that isn't empty.</param>
    /// <param name="now">The time the compaction runs.</param>
    /// <param name="retainDays">The retention used.</param>
    /// <param name="prunedBefore">The stored <c>prunedBefore</c>, read before the plan.</param>
    /// <returns>The summary.</returns>
    public static CompactSummary Of(CompactionPlan plan, DateTimeOffset now, int retainDays, DateTimeOffset? prunedBefore)
    {
        ArgumentNullException.ThrowIfNull(plan);
        int written = plan.Shards.Count(shard => shard.Value is not null);
        return new CompactSummary(
            plan.FoldedRuns.Count,
            written,
            plan.Shards.Count - written,
            plan.DeletedRuns.Count - plan.DroppedRuns.Count,
            now.ToUniversalTime().AddDays(-retainDays),
            retainDays,
            plan.DroppedRuns,
            prunedBefore,
            plan.FoldedChanges.Count);
    }

    /// <summary>The stdout lines (§4.8), before the printable-text rule. A line whose count is zero is left out.</summary>
    /// <param name="dryRun">"Would …", then "Dry run: nothing written.".</param>
    /// <returns>The lines.</returns>
    public IReadOnlyList<string> Lines(bool dryRun)
    {
        List<string> lines = [];
        if (FoldedRuns > 0)
        {
            string removed = ShardsRemoved > 0 ? $"; removed {Count(ShardsRemoved, "empty shard")}" : string.Empty;
            lines.Add($"{(dryRun ? "Would fold" : "Folded")} {Count(FoldedRuns, "run")} into {Count(ShardsWritten, "stats shard")}{removed}.");
        }

        if (PrunedRuns > 0)
        {
            lines.Add($"{(dryRun ? "Would delete" : "Deleted")} {Count(PrunedRuns, "run")} started before {Time(Cutoff)} "
                + $"(retainDays {RetainDays.ToString(CultureInfo.InvariantCulture)}).");
        }

        if (FoldedChanges > 0)
            lines.Add($"{(dryRun ? "Would fold" : "Folded")} {Count(FoldedChanges, "change file")} into the change totals.");

        string before = PrunedBefore is { } prunedBefore ? $"started before {Time(prunedBefore)}" : "started before the last prune";
        foreach (string run in DroppedRuns)
            lines.Add($"{(dryRun ? "Would drop" : "Dropped")} {run}: {before}, which retention already passed.");

        // TODO(spec 087): "Updated badge: <message>." / "Would update badge: <message>." (§4.6.1).
        if (dryRun)
            lines.Add("Dry run: nothing written.");
        return lines;
    }

    private static string Time(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string Count(int count, string noun) =>
        count.ToString(CultureInfo.InvariantCulture) + " " + noun + (count == 1 ? string.Empty : "s");
}
