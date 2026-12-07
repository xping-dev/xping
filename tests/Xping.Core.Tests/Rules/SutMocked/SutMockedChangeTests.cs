// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using Xping.Core.Tests.Rules.AssertionRemoved;
using Xping.Core.Tests.Rules.TestSkipped;
using static Xping.Core.Tests.Rules.SutMocked.Xp004;

namespace Xping.Core.Tests.Rules.SutMocked;

/// <summary>Spec 031 §4: which changes and versions XP004 judges.</summary>
public sealed class SutMockedChangeTests
{
    [Fact]
    public void AnUnchangedTestIsNotRead()
    {
        TestFacts old = RealTest();
        TestFacts @new = HollowTest();
        FileFacts file = RuleSamples.File(FilePath, old: [old], @new: [@new]);

        Assert.Empty(Run([RuleSamples.Paired(TestChangeKind.Unchanged, file, old, @new)]));
    }

    [Fact]
    public void ADisabledPieceDoesNotSilenceTheOthers()
    {
        IReadOnlyList<TestChange> changes = Xp001.Split(
            RealTest("Calculate"),
            HollowTest("Calculate_Mocked", 10),
            RealTest("Calculate_Off", 50).Disabled());

        Finding finding = Assert.Single(Run(changes));

        Assert.Equal(Prefix + "Calculate_Mocked", Name(finding));
    }

    [Fact]
    public void AReEnabledTestIsNotJudged() => Assert.Empty(Run(RealTest().Disabled(), HollowTest()));

    [Fact]
    public void ASkippedTestIsStillRead()
    {
        TestFacts skipped = HollowTest() with { Skip = Xp003.Skip("flaky") };

        Finding finding = One(RealTest(), skipped);

        Assert.Equal(["mockReplacedReal", "mockReturnAsserted"], Kinds(finding));
    }

    [Fact]
    public void EachSplitPieceIsJudgedOnItsOwn()
    {
        IReadOnlyList<TestChange> changes = Xp001.Split(
            RealTest("Calculate"),
            RealTest("Calculate_Real", 10),
            HollowTest("Calculate_Mocked", 50));

        Finding finding = Assert.Single(Run(changes));

        Assert.Equal(Prefix + "Calculate_Mocked", Name(finding));
        Assert.Equal(DetectionConfidence.High, finding.Confidence);
    }

    [Fact]
    public void AMergeIsOneFinding()
    {
        IReadOnlyList<TestChange> changes = Xp001.Merge(
            HollowTest("Calculate", 10),
            RealTest("Calculate_A", 10),
            RealTest("Calculate_B", 50));

        Finding finding = Assert.Single(Run(changes));

        Assert.Equal(Prefix + "Calculate", Name(finding));
        // The first old version in group order holds the replaced construction.
        Assert.Equal(11, Whole(Item(finding, "mockReplacedReal"), "oldLine"));
    }

    [Fact]
    public void AnAddedTestIsJudgedWithoutOldVersions()
    {
        Finding finding = Assert.Single(Run(Added(HollowTest())));

        Assert.Equal(["mockReturnAsserted", "guessedClassMocked"], Kinds(finding));
        Assert.Equal(DetectionConfidence.High, finding.Confidence);
        Assert.Equal("Assertion on `fee` checks the value mock `calculator` was set up to return (and 1 more).", finding.Message);
    }

    [Fact]
    public void AnAddedDisabledTestIsNotJudged() => Assert.Empty(Run(Added(HollowTest().Disabled())));

    [Fact]
    public void ADeletedTestIsIgnored()
    {
        TestFacts old = HollowTest();
        FileFacts file = RuleSamples.File(FilePath, old: [old], @new: []);

        Assert.Empty(Run([RuleSamples.Deleted(file, old)]));
    }

    [Fact]
    public void ChangesDoNotDependOnInputOrder()
    {
        // Run shuffles the changes three times (Spec 004 §8) and asserts the same findings.
        List<TestChange> changes =
        [
            .. Xp003.Pairs(
                (RealTest("A", 10), HollowTest("A", 10)),
                (RealTest("B", 50), RealTest("B", 50)),
                (RealTest("C", 90), HollowTest("C", 90))),
        ];
        FileFacts added = RuleSamples.File("tests/Acme.Tests/NewTests.cs", FileChangeStatus.Added, @new: [HollowTest("D", 10), HollowTest("E", 50)]);
        changes.AddRange(added.New!.Tests.Select(t => RuleSamples.Added(added, t)));

        Assert.Equal(4, Run(changes).Count);
    }
}
