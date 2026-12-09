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

    /// <summary>The stored totals plus the files folded now; the stored totals when no file is folded.</summary>
    /// <exception cref="OverflowException">A sum no longer fits the file's integers.</exception>
    public static ChangeTotals? Fold(ChangeTotals? stored, IEnumerable<ChangeFile> folded)
    {
        var tally = new ChangeTally();
        if (stored is not null)
            tally.Add(stored);
        foreach (ChangeFile change in folded)
            tally.Add(change);

        return tally.Analyzed == 0
            ? null
            : new ChangeTotals(
                checked((int)tally.Analyzed),
                checked((int)tally.WithFindings),
                tally.First!.Value,
                tally.Last!.Value,
                [.. tally.Findings.Select(f => new ChangeFindingCount(f.RuleId, checked((int)f.Count), checked((int)f.Suppressed)))]);
    }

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
