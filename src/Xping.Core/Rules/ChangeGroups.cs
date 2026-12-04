// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules;

/// <summary>
/// The old and new test versions a rule compares as one (Spec 028 §4): a pair, a split or a merge.
/// </summary>
/// <param name="Primary">The change the finding goes on (Spec 017 §9).</param>
/// <param name="Old">The base versions, ordered by path, then span.</param>
/// <param name="New">The head versions, in the same order.</param>
public sealed record ChangeGroup(
    TestChange Primary,
    IReadOnlyList<TestVersion> Old,
    IReadOnlyList<TestVersion> New);

/// <summary>Folds test changes into the groups rules compare (Spec 028 §4, Spec 017 §9).</summary>
public static class ChangeGroups
{
    private static readonly Comparer<TestVersion> VersionOrder = Comparer<TestVersion>.Create(CompareVersions);

    /// <summary>
    /// Groups the changes. Pure. Every change with both versions is in exactly one group; added
    /// and deleted tests are in none. A split is one group per old version, a merge one per new
    /// version, any other paired change a group of one.
    /// </summary>
    /// <param name="changes">The context's test changes, in any order.</param>
    /// <returns>The groups, ordered by the primary change's subject version.</returns>
    public static IReadOnlyList<ChangeGroup> Of(IReadOnlyList<TestChange> changes)
    {
        ArgumentNullException.ThrowIfNull(changes);

        List<ChangeGroup> groups = [];
        Dictionary<TestVersion, List<TestChange>> splits = [];
        Dictionary<TestVersion, List<TestChange>> merges = [];
        foreach (TestChange change in changes)
        {
            if (change.Old is not { } old || change.New is not { } @new)
                continue;

            switch (change.Kind)
            {
                case TestChangeKind.Split:
                    Add(splits, old, change);
                    break;
                case TestChangeKind.Merged:
                    Add(merges, @new, change);
                    break;
                default:
                    groups.Add(new ChangeGroup(change, [old], [@new]));
                    break;
            }
        }

        foreach ((TestVersion old, List<TestChange> pieces) in splits)
        {
            pieces.Sort((a, b) => VersionOrder.Compare(a.New!, b.New!));
            TestChange primary = pieces.FirstOrDefault(p => p.IsPrimary) ?? pieces[0];
            groups.Add(new ChangeGroup(primary, [old], [.. pieces.Select(p => p.New!)]));
        }

        foreach ((TestVersion @new, List<TestChange> sources) in merges)
        {
            sources.Sort((a, b) => VersionOrder.Compare(a.Old!, b.Old!));
            groups.Add(new ChangeGroup(sources[0], [.. sources.Select(s => s.Old!)], [@new]));
        }

        groups.Sort((a, b) => VersionOrder.Compare(a.Primary.Subject, b.Primary.Subject));
        return groups;
    }

    private static void Add(Dictionary<TestVersion, List<TestChange>> map, TestVersion key, TestChange change)
    {
        if (!map.TryGetValue(key, out List<TestChange>? list))
            map[key] = list = [];
        list.Add(change);
    }

    // Path, then span start and end; then side, name and position, so equal spans still order.
    private static int CompareVersions(TestVersion left, TestVersion right)
    {
        int order = string.CompareOrdinal(left.Path, right.Path);
        if (order == 0)
            order = Span.Compare(left.Test.Span, right.Test.Span);
        if (order == 0)
            order = left.Side.CompareTo(right.Side);
        if (order == 0)
            order = string.CompareOrdinal(left.Test.Name, right.Test.Name);
        if (order == 0)
            order = left.Ordinal.CompareTo(right.Ordinal);
        return order;
    }
}
