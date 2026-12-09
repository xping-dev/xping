// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using static Xping.Core.Tests.Rules.AssertionRemoved.Xp001;
using static Xping.Core.Tests.Rules.ExpectationChanged.Xp009;

namespace Xping.Core.Tests.Rules.ExpectationChanged;

/// <summary>Spec 085 §7: the finding's shape, locations, evidence and message.</summary>
public sealed class ExpectationFindingTests
{
    private const string TestPath = AssertionRemoved.Xp001.Path;

    private static readonly ClassUnderTestChange Changed = new("FeeCalculator", true, ["src/FeeCalculator.cs"]);
    private static readonly ClassUnderTestChange Unchanged = new("FeeCalculator", false, []);
    private static readonly ClassUnderTestChange Unknown = new("FeeCalculator", null, []);

    [Fact]
    public void OneFindingPerTestWithOneItemPerChange()
    {
        AssertionFact Both(int line, string expected, int count) =>
            A(line, "items", expected: expected, parameters: [P(ParameterRole.ExactCount, count)]);

        Finding finding = Xp009.One([Both(20, "1", 1), Times(21, 1), Equal(22, "fee", "42")], [Both(20, "2", 2), Times(21, 3), Equal(22, "fee", "40")]);

        Assert.Equal(["expectedChanged", "exactCountChanged", "exactCountChanged", "expectedChanged"], Kinds(finding));
        Assert.Equal(["items", "items", "gateway.Send", "fee"], finding.Evidence.Select(e => Text(e, "root")));
        Assert.Equal("Expected value on `items` changed from `1` to `2` (and 3 more).", finding.Message);
        Assert.All(finding.Evidence, e => Assert.Equal(EvidenceSource.Diff, e.Source));
        Assert.Null(finding.Discriminator);
    }

    [Fact]
    public void ThePrimaryLocationIsTheFirstChangesNewLine()
    {
        TestFacts old = Test("Calculate", 10, Equal(20, "fee", "42"), Equal(21, "tax", "8"));
        TestFacts @new = Test("Calculate", 12, Equal(30, "tax", "9"), Equal(31, "fee", "40"));
        FileFacts file = RuleSamples.File(TestPath, FileChangeStatus.Renamed, old: [old], @new: [@new], oldPath: "tests/Acme.Tests/OldFeeTests.cs");

        Finding finding = Assert.Single(Xp009.Run([RuleSamples.Paired(TestChangeKind.Moved, file, old, @new)]));

        Assert.Equal(
            [
                new FindingLocation(TestPath, LocationSide.Head, @new.Assertions[1].Span),
                new FindingLocation(TestPath, LocationSide.Head, @new.Span),
                new FindingLocation("tests/Acme.Tests/OldFeeTests.cs", LocationSide.Base, old.Assertions[0].Span, TestPath),
                new FindingLocation("tests/Acme.Tests/OldFeeTests.cs", LocationSide.Base, old.Assertions[1].Span, TestPath),
            ],
            finding.Locations);
    }

    [Fact]
    public void TheMessageFollowsTheClassUnderTestFlag()
    {
        Assert.Equal("Behaviour change in `FeeCalculator`: expected value on `fee` changed from `42.5` to `40`. Confirm it's intended.", Fee(Changed).Message);
        Assert.Equal("Expected value on `fee` changed from `42.5` to `40` with no change to `FeeCalculator`. Was the old value wrong?", Fee(Unchanged).Message);
        Assert.Equal("Expected value on `fee` changed from `42.5` to `40`.", Fee(Unknown).Message);
        Assert.Equal("Expected value on `fee` changed from `42.5` to `40`.", Fee(null).Message);
    }

    [Fact]
    public void UnknownIsNeverOnlyTheTestChanged()
    {
        Finding finding = Fee(Unknown);

        Assert.DoesNotContain("no change", finding.Message, StringComparison.Ordinal);
        Evidence item = Item(finding, "classUnderTest");
        Assert.Equal("Class under test `FeeCalculator`; whether it changed is unknown.", item.Text);
        Assert.Equal(["classUnderTest"], item.Data.Keys);
    }

    [Fact]
    public void ValuesAreShownOnlyWhenBothAreShortLiterals()
    {
        string forty = new('1', 40);
        string fortyOne = new('1', 41);

        Assert.Equal($"Expected value on `fee` changed from `42` to `{forty}`.", Xp009.One([Equal(20, "fee", "42")], [Equal(20, "fee", forty)]).Message);
        Assert.Equal($"Expected value of `Assert.Equal({fortyOne}, fee)` changed.", Xp009.One([Equal(20, "fee", "42")], [Equal(20, "fee", fortyOne)]).Message);
        Assert.Equal(
            "Expected value of `Assert.Equal(Quotes.Premium().Fee, fee)` changed.",
            Xp009.One([Named(20, "fee", "Quotes.Standard().Fee")], [Named(20, "fee", "Quotes.Premium().Fee")]).Message);
    }

    [Fact]
    public void MoreChangesAddTheSuffix()
    {
        TestFacts old = Test("Calculate", 10, Equal(20, "fee", "42"), Equal(21, "tax", "8"));
        TestFacts @new = Test("Calculate", 10, Equal(20, "fee", "40"), Equal(21, "tax", "9"));
        string Message(ClassUnderTestChange? flag) => Assert.Single(Xp009.Run(Modified(old, @new, flag))).Message;

        Assert.Equal("Behaviour change in `FeeCalculator`: expected value on `fee` changed from `42` to `40` (and 1 more). Confirm it's intended.", Message(Changed));
        Assert.Equal("Expected value on `fee` changed from `42` to `40` (and 1 more) with no change to `FeeCalculator`. Was the old value wrong?", Message(Unchanged));
        Assert.Equal("Expected value on `fee` changed from `42` to `40` (and 1 more).", Message(null));
    }

    [Fact]
    public void TheClassUnderTestItemComesLast()
    {
        Finding changed = Fee(Changed);
        Finding unchanged = Fee(Unchanged);

        Assert.Equal(["expectedChanged", "classUnderTest"], Kinds(changed));
        Assert.Equal("Class under test `FeeCalculator` also changed.", changed.Evidence[1].Text);
        Assert.True(changed.Evidence[1].Data["changed"].BooleanValue);
        Assert.Equal(["src/FeeCalculator.cs"], changed.Evidence[1].Data["paths"].Items.Select(i => i.TextValue));
        Assert.Equal("Class under test `FeeCalculator` didn't change.", unchanged.Evidence[1].Text);
        Assert.False(unchanged.Evidence[1].Data["changed"].BooleanValue);
        Assert.False(unchanged.Evidence[1].Data.ContainsKey("paths"));
        Assert.Equal(["expectedChanged"], Kinds(Fee(null)));
    }

    [Theory]
    [InlineData("IFeeCalculator", "FeeCalculator")]
    [InlineData("Acme.Billing.Repository<Order>", "Repository")]
    [InlineData("Invoice", "Invoice")]
    public void TheClassIsGroupedByItsSimpleName(string type, string name) =>
        Assert.Equal(name, Text(Item(Fee(new ClassUnderTestChange(type, false, [])), "classUnderTest"), "classUnderTest"));

    [Fact]
    public void TheFlagNeverChangesExistenceOrLevel()
    {
        Finding none = Fee(null);

        Assert.All([Fee(Changed), Fee(Unchanged), Fee(Unknown)], f =>
        {
            Assert.Equal((none.Id, none.Confidence, none.Ceiling), (f.Id, f.Confidence, f.Ceiling));
            Assert.Equal(none.Locations, f.Locations);
        });
    }

    [Fact]
    public void ConfidenceIsAlwaysHigh()
    {
        // XP001 lowers a level drop next to a helper call it can't see; XP009 sees the change either way.
        TestFacts old = Test("Calculate", 10, Equal(20, "fee", "42"));
        TestFacts @new = Test("Calculate", 10, Equal(20, "fee", "40"), Unrecognized(21)) with { HelperCalls = [Helper("AssertFee", 22)] };

        Assert.All(
            [Assert.Single(Xp009.Run(Modified(old, @new, Unknown))), Fee(null), Assert.Single(Xp009.Run(Snapshot("a.verified.txt")))],
            f => Assert.Equal((DetectionConfidence.High, null), (f.Confidence, f.Ceiling)));
    }

    [Fact]
    public void SourceTextIsQuoted()
    {
        const string Value = "\"a`b\u0007  c\"";

        Finding finding = Xp009.One([Equal(20, "fee`s", "42")], [Equal(20, "fee`s", Value)]);

        Assert.Equal("Expected value on ``fee`s`` changed from `42` to ``\"a`b   c\"``.", finding.Message);
        Assert.Equal(Value, Text(Item(finding, "expectedChanged"), "newExpected"));
    }

    private static Finding Fee(ClassUnderTestChange? flag) =>
        Assert.Single(Xp009.Run(Modified(Test("Calculate", 10, Equal(20, "fee", "42.5")), Test("Calculate", 10, Equal(20, "fee", "40")), flag)));
}
