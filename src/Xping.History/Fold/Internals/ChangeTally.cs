// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.History.Model;

namespace Xping.History.Fold.Internals;

/// <summary>
/// Sums change files and stored change totals (Spec 083 §4.4, §6). Compaction folds with it and
/// <c>HistoryTotals</c> counts with it, so the two can't disagree on what a change "with findings" is.
/// </summary>
internal sealed class ChangeTally
{
    private readonly SortedDictionary<string, (long Count, long Suppressed)> _findings = new(StringComparer.Ordinal);

    public long Analyzed { get; private set; }

    public long WithFindings { get; private set; }

    public DateTimeOffset? First { get; private set; }

    public DateTimeOffset? Last { get; private set; }

    /// <summary>Per rule, ordinal; rules with neither count are left out.</summary>
    public IEnumerable<(string RuleId, long Count, long Suppressed)> Findings =>
        _findings.Where(f => f.Value.Count > 0 || f.Value.Suppressed > 0).Select(f => (f.Key, f.Value.Count, f.Value.Suppressed));

    public void Add(ChangeTotals totals)
    {
        Analyzed += totals.Analyzed;
        WithFindings += totals.WithFindings;
        Span(totals.FirstRecordedAt);
        Span(totals.LastRecordedAt);
        AddFindings(totals.Findings);
    }

    public void Add(ChangeFile change)
    {
        Analyzed++;

        // A change whose findings were all suppressed has none (§4.4).
        if (change.Findings.Any(f => f.Count > 0))
            WithFindings++;
        Span(change.RecordedAt);
        AddFindings(change.Findings);
    }

    /// <summary>
    /// Adds the file unless a sum would no longer fit <c>state.changeTotals</c>'s integers. Each file
    /// can be valid while their sum isn't (forged counts, Spec 083 §14); compaction leaves such a file
    /// in place, as an invalid one, so it never writes totals it can't hold.
    /// </summary>
    public bool TryAdd(ChangeFile change)
    {
        bool fits = Fits(Analyzed + 1)
            && Fits(WithFindings + 1)
            && change.Findings.All(f =>
            {
                (long count, long suppressed) = _findings.GetValueOrDefault(f.RuleId);
                return Fits(count + f.Count) && Fits(suppressed + f.Suppressed);
            });
        if (fits)
            Add(change);
        return fits;
    }

    /// <summary>The totals as <c>state.changeTotals</c> stores them; null when nothing is tallied.</summary>
    /// <exception cref="OverflowException">A sum doesn't fit; never after <see cref="TryAdd"/> alone.</exception>
    public ChangeTotals? ToTotals() =>
        Analyzed == 0
            ? null
            : new ChangeTotals(
                checked((int)Analyzed),
                checked((int)WithFindings),
                First!.Value,
                Last!.Value,
                [.. Findings.Select(f => new ChangeFindingCount(f.RuleId, checked((int)f.Count), checked((int)f.Suppressed)))]);

    private static bool Fits(long value) => value <= int.MaxValue;

    private void Span(DateTimeOffset at)
    {
        if (First is null || at < First)
            First = at;
        if (Last is null || at > Last)
            Last = at;
    }

    private void AddFindings(IEnumerable<ChangeFindingCount> findings)
    {
        foreach (ChangeFindingCount finding in findings)
        {
            (long count, long suppressed) = _findings.GetValueOrDefault(finding.RuleId);
            _findings[finding.RuleId] = (count + finding.Count, suppressed + finding.Suppressed);
        }
    }
}
