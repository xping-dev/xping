// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using static Xping.Core.Tests.Rules.AssertionRemoved.Xp001;

namespace Xping.Core.Tests.Rules.AssertionRemoved;

/// <summary>Spec 028 §9: the finding's shape, locations, evidence and message.</summary>
public sealed class AssertionFindingTests
{
    [Fact]
    public void OneFindingPerTestWithOneItemPerSignal()
    {
        Finding finding = One(
            [Equal(20, "total"), Equal(21, "fee"), Approx(22, 0.001)],
            [Above(21, "fee"), Approx(22, 0.5)]);

        Assert.Equal(["assertionCount", "assertionRemoved", "levelDropped", "parameterLoosened"], Kinds(finding));
        Assert.Equal("Assertion removed: `Assert.Equal(42, total)` (and 2 more).", finding.Message);
        Assert.Equal(DetectionConfidence.High, finding.Confidence);
        Assert.Null(finding.Ceiling);
        Assert.Null(finding.Discriminator);
        Assert.All(finding.Evidence, e => Assert.Equal(EvidenceSource.Diff, e.Source));
    }

    [Fact]
    public void ThePrimaryLocationIsTheMessagesLine()
    {
        Finding finding = One([Equal(20, "fee")], [Above(24, "fee")]);

        Assert.Equal(
            [
                new FindingLocation(Xp001.Path, LocationSide.Head, Equal(24, "fee").Span),
                new FindingLocation(Xp001.Path, LocationSide.Head, Test("Calculate", 10).Span),
            ],
            finding.Locations);
    }

    [Fact]
    public void TwoBoundsOfOneAssertionHaveAFixedOrder()
    {
        Finding finding = One([Range(20, 1, 10)], [Range(20, 0, 20)]);

        Assert.Equal("Lower bound on `x` lowered from 1 to 0 (and 1 more).", finding.Message);
        Assert.Equal(["lowerBound", "upperBound"], finding.Evidence.Select(e => Text(e, "role")));
    }

    [Fact]
    public void ARemovalPointsAtTheTestAndTheOldLines()
    {
        TestFacts old = Test("Calculate", 10, Equal(20, "fee"), Equal(21, "tax"), Equal(22, "total"));
        TestFacts @new = Test("Calculate", 12, Equal(22, "fee"));
        FileFacts file = RuleSamples.File(Xp001.Path, FileChangeStatus.Renamed, old: [old], @new: [@new], oldPath: "tests/Acme.Tests/OldFeeTests.cs");
        TestChange change = RuleSamples.Paired(TestChangeKind.Moved, file, old, @new);

        Finding finding = Assert.Single(Run([change]));

        Assert.Equal(
            [
                new FindingLocation(Xp001.Path, LocationSide.Head, @new.Span),
                new FindingLocation("tests/Acme.Tests/OldFeeTests.cs", LocationSide.Base, Equal(21, "tax").Span, Xp001.Path),
                new FindingLocation("tests/Acme.Tests/OldFeeTests.cs", LocationSide.Base, Equal(22, "total").Span, Xp001.Path),
            ],
            finding.Locations);
    }

    [Fact]
    public void MessagesFollowThePriority()
    {
        Finding finding = One(
            [Equal(20, "fee"), Equal(21, "tax")],
            [A(22, "fee", swallowed: true, expected: "42"), NotNull(23, "tax")]);

        Assert.Equal("Assertion on `fee` is now inside a catch that swallows its failure (and 1 more).", finding.Message);
        Assert.Equal(["assertionSwallowed", "levelDropped"], Kinds(finding));
        Assert.Equal(22, finding.PrimaryLocation!.Span!.Line);
    }

    [Fact]
    public void RemovedItemsAreOneSignalInTheSuffix()
    {
        Finding finding = One([Equal(20, "fee"), Equal(21, "tax"), Equal(22, "total"), Equal(23, "currency")], [Equal(20, "fee")]);

        Assert.Equal("3 assertions removed: `Assert.Equal(42, tax)` and 2 more.", finding.Message);
    }

    [Fact]
    public void TheClassUnderTestIsContextOnly()
    {
        TestFacts old = Test("Calculate", 10, Equal(20, "fee"));
        TestFacts @new = Test("Calculate", 10, Above(20, "fee"));
        Finding Of(ClassUnderTestChange? flag) => Assert.Single(Run(Modified(old, @new, flag)));

        Finding changed = Of(new ClassUnderTestChange("FeeCalculator", true, ["src/FeeCalculator.cs"]));
        Finding unchanged = Of(new ClassUnderTestChange("FeeCalculator", false, []));
        Finding unknown = Of(new ClassUnderTestChange("FeeCalculator", null, []));
        Finding none = Of(null);

        Assert.Equal("Exact value → lower bound 0 on `fee`. `FeeCalculator` also changed.", changed.Message);
        Assert.Equal(["levelDropped", "classUnderTestChanged"], Kinds(changed));
        Assert.Equal(["src/FeeCalculator.cs"], Item(changed, "classUnderTestChanged").Data["paths"].Items.Select(i => i.TextValue));
        Assert.All([unchanged, unknown, none], f =>
        {
            Assert.Equal("Exact value → lower bound 0 on `fee`.", f.Message);
            Assert.Equal(["levelDropped"], Kinds(f));
            Assert.Equal((changed.Id, changed.Confidence, changed.Ceiling), (f.Id, f.Confidence, f.Ceiling));
        });
    }

    [Fact]
    public void EvidenceCarriesTheMatcher()
    {
        Finding removal = One([Equal(20, "fee"), Equal(21, "tax")], [Equal(20, "fee")]);
        Finding drop = One([Equal(20, "fee")], [Above(20, "fee")]);
        Finding loosened = One([Approx(20, 0.001)], [Approx(20, 0.5)]);

        Assert.Equal("xunit:Assert.Equal", Text(Item(removal, "assertionRemoved"), "matcher"));
        Assert.Equal(("xunit:Assert.Equal", "xunit:Assert.True"), (Text(Item(drop, "levelDropped"), "oldMatcher"), Text(Item(drop, "levelDropped"), "newMatcher")));
        Assert.Equal("fluentassertions:BeApproximately", Text(Item(loosened, "parameterLoosened"), "matcher"));
    }

    [Fact]
    public void SourceTextIsQuoted()
    {
        const string Root = "a`b\u0007\nc";

        Finding finding = One([Equal(20, Root)], [Above(20, Root)]);

        Assert.Equal("Exact value → lower bound 0 on ``a`b c``.", finding.Message);
        Assert.Equal(Root, Text(Item(finding, "levelDropped"), "root"));
    }

    private static AssertionFact Approx(int line, double tolerance) =>
        A(line, "x", AssertionLevel.Bounded, "fluentassertions:BeApproximately", expected: "108.25", parameters: [P(ParameterRole.Tolerance, tolerance)]);

    private static AssertionFact Range(int line, double lower, double upper) =>
        A(line, "x", AssertionLevel.Bounded, "xunit:Assert.InRange", parameters: [P(ParameterRole.LowerBound, lower), P(ParameterRole.UpperBound, upper)]);
}
