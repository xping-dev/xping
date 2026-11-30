// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules;
using static Xping.Core.Tests.Findings.FindingSamples;

namespace Xping.Core.Tests.Findings;

public sealed class FindingOrderTests
{
    [Fact]
    public void FindingsOrderByRulePathSideLineThenId()
    {
        Finding[] expected =
        [
            FileFinding(RuleIds.ExpectationChanged, "z.snap", new FindingLocation("z.snap", LocationSide.Head)),
            FileFinding(RuleIds.PipelineWeakened, "a.yml", new FindingLocation("a.yml", LocationSide.Head), "fileOnly"),
            FileFinding(RuleIds.PipelineWeakened, "a.yml", new FindingLocation("a.yml", LocationSide.Head, At(2, 9)), "line2col9"),
            FileFinding(RuleIds.PipelineWeakened, "a.yml", new FindingLocation("a.yml", LocationSide.Head, At(10, 1)), "line10"),
            FileFinding(RuleIds.PipelineWeakened, "a.yml", new FindingLocation("a.yml", LocationSide.Base, At(1, 1)), "base"),
            FileFinding(RuleIds.PipelineWeakened, "b.yml", new FindingLocation("b.yml", LocationSide.Head, At(1, 1)), "b"),
        ];

        Assert.Equal(expected, Sorted(expected.Reverse()));
    }

    [Fact]
    public void FindingsOnOneLineOrderByColumn()
    {
        // Same rule, path and discriminator give the same ID, so only the column can order them.
        Finding column9 = FileFinding(RuleIds.PipelineWeakened, "a.yml", new FindingLocation("a.yml", LocationSide.Head, At(4, 9)));
        Finding column2 = FileFinding(RuleIds.PipelineWeakened, "a.yml", new FindingLocation("a.yml", LocationSide.Head, At(4, 2)));

        Assert.True(FindingOrder.Compare(column2, column9) < 0);
        Assert.True(FindingOrder.Compare(column9, column2) > 0);
        Assert.Equal([column2, column9], Sorted([column9, column2]));
    }

    [Fact]
    public void TheIdBreaksATie()
    {
        FindingLocation same = new("a.yml", LocationSide.Head, At(4, 2));
        Finding one = FileFinding(RuleIds.PipelineWeakened, "a.yml", same, "one");
        Finding two = FileFinding(RuleIds.PipelineWeakened, "a.yml", same, "two");

        Finding[] sorted = Sorted([two, one]);

        Assert.True(string.CompareOrdinal(sorted[0].Id.Value, sorted[1].Id.Value) < 0);
        Assert.Equal(Math.Sign(string.CompareOrdinal(one.Id.Value, two.Id.Value)), Math.Sign(FindingOrder.Compare(one, two)));
    }

    [Fact]
    public void FindingsWithoutALocationComeLastInTheirRule()
    {
        Finding unlocated = FileFindingWithoutLocation(RuleIds.ExpectationChanged, "a.snap");
        Finding located = FileFinding(RuleIds.ExpectationChanged, "z.snap", new FindingLocation("z.snap", LocationSide.Base));
        Finding laterRule = FileFinding(RuleIds.PipelineWeakened, "a.yml", new FindingLocation("a.yml", LocationSide.Head));

        Assert.Equal([located, unlocated, laterRule], Sorted([laterRule, unlocated, located]));
    }

    private static Finding[] Sorted(IEnumerable<Finding> findings)
    {
        List<Finding> list = [.. findings];
        list.Sort(FindingOrder.Comparer);
        return [.. list];
    }
}
