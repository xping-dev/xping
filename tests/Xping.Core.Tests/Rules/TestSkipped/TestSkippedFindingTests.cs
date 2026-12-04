// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using static Xping.Core.Tests.Rules.TestSkipped.Xp003;

namespace Xping.Core.Tests.Rules.TestSkipped;

/// <summary>Spec 030 §8 and §9: the finding's shape, locations, class under test and messages.</summary>
public sealed class TestSkippedFindingTests
{
    private static readonly ClassUnderTestChange FeeCalculator =
        new("Acme.Billing.FeeCalculator", true, ["src/Billing/FeeCalculator.cs", "src/Billing/IFeeCalculator.cs"]);

    [Fact]
    public void OneFindingPerTest()
    {
        // A skip added and its reason claimed: still one finding, one signal item, one claim item.
        Finding finding = One(Test(), Test(skip: Skip("flaky")), Pr(title: "flaky", description: "flaky"));

        Assert.Equal(["testSkipped", "flakinessClaim"], Kinds(finding));
        Assert.Equal(FindingIds.ForTest(RuleIds.TestSkipped, Modified(Test(), Test(skip: Skip("flaky")))[0].Subject, Modified(Test(), Test(skip: Skip("flaky"))), null), finding.Id);
        Assert.Equal(RuleIds.TestSkipped, finding.RuleId);
    }

    [Fact]
    public void TheSkipSpanIsPrimary()
    {
        Finding finding = One(Test(), Test(skip: Skip(line: 9)));

        Assert.Equal(
            [
                new FindingLocation(FilePath, LocationSide.Head, Skip(line: 9).Span),
                new FindingLocation(FilePath, LocationSide.Head, Test().Span),
            ],
            finding.Locations);
    }

    [Fact]
    public void ADisabledTestPointsAtBothSides()
    {
        Finding finding = One(Test("Print", 10), Test("Print", 14).Disabled());

        Assert.Equal(
            [
                new FindingLocation(FilePath, LocationSide.Head, Test("Print", 14).Span),
                new FindingLocation(FilePath, LocationSide.Base, Test("Print", 10).Span),
            ],
            finding.Locations);
    }

    [Fact]
    public void ADeletionPointsAtTheOldTestAndItsCandidates()
    {
        Finding finding = Assert.Single(Run(Deleted(Test("RefundsOrder", 10), candidates: [Test("RefundsOrder_Partial", 50), Test("RefundsOrder_Full", 90)])));

        Assert.Equal(
            [
                new FindingLocation(FilePath, LocationSide.Base, Test("RefundsOrder", 10).Span),
                new FindingLocation(FilePath, LocationSide.Head, Test("RefundsOrder_Partial", 50).Span),
                new FindingLocation(FilePath, LocationSide.Head, Test("RefundsOrder_Full", 90).Span),
            ],
            finding.Locations);
    }

    [Fact]
    public void CandidatesUseShortNamesInTextAndFullNamesInData()
    {
        Finding two = Assert.Single(Run(Deleted(Test("Refunds", 10), candidates: [Test("RefundsA", 50), Test("RefundsB", 90)])));
        Assert.Equal("Test deleted (or renamed to one of `RefundsA`, `RefundsB`).", two.Message);
        Assert.Equal(
            [Prefix + "RefundsA", Prefix + "RefundsB"],
            Item(two, "testDeleted").Data["ambiguousWith"].Items.Select(v => v.TextValue));

        Finding four = Assert.Single(Run(Deleted(
            Test("Refunds", 10),
            candidates: [Test("RefundsA", 50), Test("RefundsB", 90), Test("RefundsC", 130), Test("RefundsD", 170)])));
        Assert.Equal("Test deleted (or renamed to one of `RefundsA`, `RefundsB` and 2 more).", four.Message);
        Assert.Equal("Test deleted; it may have been renamed to one of `RefundsA`, `RefundsB` and 2 more.", Item(four, "testDeleted").Text);
    }

    [Fact]
    public void ANewLineIsTheSkipsLine()
    {
        Evidence item = Item(One(Test(line: 10), Test(line: 12, skip: Skip(how: SkipHow.Runtime, line: 20))), "testSkipped");

        Assert.Equal(20L, item.Data["newLine"].WholeNumberValue);
    }

    [Fact]
    public void TheClassUnderTestIsContextOnly()
    {
        IReadOnlyList<Finding> with = Run(Modified(Test(), Test(skip: Skip()), FeeCalculator));
        Finding finding = Assert.Single(with);
        Finding without = One(Test(), Test(skip: Skip()));

        Assert.Equal("Test skipped. `Acme.Billing.FeeCalculator` also changed.", finding.Message);
        Evidence item = Item(finding, "classUnderTestChanged");
        Assert.Equal("`Acme.Billing.FeeCalculator` also changed in this diff.", item.Text);
        Assert.False(item.Data.ContainsKey("deletedPaths"));
        Assert.Equal(["testSkipped", "classUnderTestChanged"], Kinds(finding));
        Assert.Equal((without.Confidence, without.Ceiling), (finding.Confidence, finding.Ceiling));
        Assert.Equal(without.Locations, finding.Locations);

        ClassUnderTestChange unchanged = new("Acme.Billing.FeeCalculator", false, []);
        Assert.DoesNotContain(Assert.Single(Run(Modified(Test(), Test(skip: Skip()), unchanged))).Evidence, e => e.Kind == "classUnderTestChanged");
    }

    [Fact]
    public void ADeletedFileOfTheClassIsNamed()
    {
        // Paths match by simple name and the I prefix: a deleted interface doesn't mean the class is gone.
        IReadOnlyList<TestChange> changes = Deleted(Test(), classUnderTest: FeeCalculator);
        Finding finding = Assert.Single(Run(changes, files: [DeletedFile("src/Billing/IFeeCalculator.cs")]));

        Assert.Equal("Test deleted. `Acme.Billing.FeeCalculator` also changed: `src/Billing/IFeeCalculator.cs` deleted.", finding.Message);
        Evidence item = Item(finding, "classUnderTestChanged");
        Assert.Equal("`Acme.Billing.FeeCalculator` also changed in this diff: `src/Billing/IFeeCalculator.cs` deleted.", item.Text);
        Assert.Equal(["src/Billing/IFeeCalculator.cs"], item.Data["deletedPaths"].Items.Select(v => v.TextValue));
        Assert.DoesNotContain("FeeCalculator` deleted", finding.Message, StringComparison.Ordinal);

        Finding both = Assert.Single(Run(changes, files: [DeletedFile("src/Billing/IFeeCalculator.cs"), DeletedFile("src/Billing/FeeCalculator.cs")]));
        Assert.Equal("Test deleted. `Acme.Billing.FeeCalculator` also changed: `src/Billing/FeeCalculator.cs` and 1 more deleted.", both.Message);

        Assert.False(Item(Assert.Single(Run(changes)), "classUnderTestChanged").Data.ContainsKey("deletedPaths"));
    }

    [Fact]
    public void MessagesMatchTheExamples()
    {
        Assert.Equal("Test skipped as flaky.", One(Test(), Test(skip: Skip("flaky"))).Message);
        Assert.Equal("Test skipped as flaky.", One(Test(), Test(skip: Skip()), Pr(title: "Skip flaky test")).Message);
        Assert.Equal("Test skipped.", One(Test(), Test(skip: Skip())).Message);
        Assert.Equal(
            "Test skipped: `waiting for the tax service sandbox`.",
            One(Test(), Test(skip: Skip("waiting for the tax service sandbox"))).Message);
        Assert.Equal("Test commented out.", One(Test(), Test().Disabled()).Message);
        Assert.Equal(
            "Test deleted (or renamed to `RefundsOrder_Partial`).",
            Assert.Single(Run(Deleted(Test("RefundsOrder", 10), candidates: [Test("RefundsOrder_Partial", 50)]))).Message);

        ClassUnderTestChange legacy = new("LegacyExporter", true, ["src/Legacy/LegacyExporter.cs"]);
        Assert.Equal(
            "Test deleted. `LegacyExporter` also changed: `src/Legacy/LegacyExporter.cs` deleted.",
            Assert.Single(Run(Deleted(Test(), classUnderTest: legacy), files: [DeletedFile("src/Legacy/LegacyExporter.cs")])).Message);
    }

    [Fact]
    public void TheClassSuffixIsCutFirst()
    {
        string reason = new('r', 80);
        ClassUnderTestChange longClass = new(new string('C', 80), true, [new string('p', 70) + ".cs"]);
        IReadOnlyList<TestChange> changes = Modified(Test(), Test(skip: Skip(reason)), longClass);

        Finding finding = Assert.Single(Run(changes, files: [DeletedFile(new string('p', 70) + ".cs")]));

        Assert.StartsWith($"Test skipped: `{reason}`. `", finding.Message, StringComparison.Ordinal);
        Assert.EndsWith("…", finding.Message, StringComparison.Ordinal);
        Assert.True(finding.Message.Length <= FindingText.MaxSentenceLength);
    }
}
