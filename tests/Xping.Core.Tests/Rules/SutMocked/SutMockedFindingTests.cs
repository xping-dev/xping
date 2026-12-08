// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using static Xping.Core.Tests.Rules.SutMocked.Xp004;

namespace Xping.Core.Tests.Rules.SutMocked;

/// <summary>Spec 031 §7 and §8: the finding, its locations, evidence and message.</summary>
public sealed class SutMockedFindingTests
{
    private static readonly ClassUnderTestChange ClassChanged = new("FeeCalculator", changed: true, ["src/Acme/FeeCalculator.cs"]);

    // Every signal kind: a replacement, two mock returns and a guessed mock.
    private static TestFacts Busy() =>
        Test(
            mocks: [Mock(line: 12, setups: Setup(line: 14)), Mock("svc", "IFeeService", line: 13)],
            assertions: [FromMock(16, "total", "svc", "1"), FromMock(15)],
            guess: Guess("FeeService"));

    [Fact]
    public void OneFindingPerTest()
    {
        Finding finding = One(RealTest(), Busy());

        Assert.Equal(["mockReplacedReal", "mockReturnAsserted", "mockReturnAsserted", "guessedClassMocked"], Kinds(finding));
        Assert.Equal(["fee", "total"], finding.Evidence.Where(e => e.Kind == "mockReturnAsserted").Select(e => Text(e, "root")));
        Assert.Equal(
            "Real `FeeCalculator` replaced by a mock of `IFeeCalculator`, and the test asserts the mock's own return (and 2 more).",
            finding.Message);
    }

    [Fact]
    public void HighWinsOverMedium()
    {
        TestFacts @new = Test(
            mocks: [Mock(type: "FeeCalculator", partial: true), Mock("repo", "IFeeRepository", line: 11, setups: Setup("RateFor", "0.2"))],
            assertions: [FromMock(15, "rate", "repo", "0.2")]);

        Finding finding = One(RealTest(), @new);

        Assert.Equal(DetectionConfidence.High, finding.Confidence);
        Assert.Null(finding.Ceiling);
        Assert.Equal("Assertion on `rate` checks the value mock `repo` was set up to return (and 1 more).", finding.Message);
        Assert.Equal(["mockReplacedReal", "mockReturnAsserted"], Kinds(finding));
    }

    [Fact]
    public void ThePrimaryLocationIsTheSignalsLine()
    {
        TestFacts mockReturn = Test(mocks: [Mock("repo", "IFeeRepository", line: 11)], assertions: [FromMock(15, "rate", "repo")]);
        FindingLocation first = Run(Added(mockReturn))[0].Locations[0];
        Assert.Equal((LocationSide.Head, 15), (first.Side, first.Span!.Line));

        FindingLocation guessed = Run(Added(Test(mocks: [Mock(line: 17)], guess: Guess())))[0].Locations[0];
        Assert.Equal((LocationSide.Head, 17), (guessed.Side, guessed.Span!.Line));
    }

    [Fact]
    public void AReplacementPointsAtTheOldConstruction()
    {
        Finding finding = One(RealTest(), HollowTest());

        Assert.Equal(
            [(LocationSide.Head, 12), (LocationSide.Head, 10), (LocationSide.Base, 11)],
            finding.Locations.Select(l => (l.Side, l.Span!.Line)));
        Assert.All(finding.Locations, l => Assert.Equal(FilePath, l.Path));
    }

    [Fact]
    public void AReplacementInARenamedFileKeepsTheHeadPath()
    {
        TestFacts before = RealTest();
        TestFacts after = HollowTest();
        FileFacts file = RuleSamples.File("tests/Acme.Tests/FeeCalculatorTests.cs", FileChangeStatus.Renamed, [before], [after], oldPath: FilePath);
        TestChange change = RuleSamples.Paired(TestChangeKind.Modified, file, before, after);

        FindingLocation old = Assert.Single(Run([change])).Locations[^1];

        Assert.Equal((FilePath, "tests/Acme.Tests/FeeCalculatorTests.cs"), (old.Path, old.HeadPath));
    }

    [Fact]
    public void TheReplacedMocksReturnJoinsThePrimarySignal()
    {
        Finding problem2 = One(RealTest(), HollowTest());
        Assert.Equal("Real `FeeCalculator` replaced by a mock of `IFeeCalculator`, and the test asserts the mock's own return.", problem2.Message);

        // A mock return on another mock doesn't join: it counts.
        TestFacts other = Test(
            mocks: [Mock(), Mock("repo", "IFeeRepository", line: 11)],
            assertions: [FromMock(15, "rate", "repo")]);
        Assert.Equal("Real `FeeCalculator` replaced by a mock of `IFeeCalculator` (and 1 more).", One(RealTest(), other).Message);
    }

    [Fact]
    public void MessagesMatchTheExamples()
    {
        Assert.Equal(
            "Real `FeeCalculator` replaced by a mock of `IFeeCalculator`, and the test asserts the mock's own return.",
            One(RealTest(), HollowTest()).Message);
        Assert.Equal(
            "Real `FeeCalculator` replaced by a mock of `IFeeCalculator`.",
            One(RealTest(), Test(mocks: [Mock()])).Message);
        Assert.Equal(
            "Assertion on `fee` checks the value mock `calculator` was set up to return.",
            One(Test(mocks: [Mock()], assertions: [FromRealCall(15)]), Test(mocks: [Mock()], assertions: [FromMock(15)])).Message);
        Assert.Equal(
            "Real `FeeCalculator` replaced by a partial mock.",
            One(RealTest(), Test(mocks: [Mock(type: "FeeCalculator", partial: true)])).Message);
        Assert.Equal(
            "Mocks `IFeeCalculator`, which looks like the class under test `FeeCalculator`.",
            Assert.Single(Run(Added(Test(mocks: [Mock()], guess: Guess())))).Message);

        TestFacts partialAndGuessed = Test(
            mocks: [Mock(type: "FeeCalculator", partial: true), Mock("svc", "IFeeService", line: 13)],
            guess: Guess("FeeService"));
        Finding withClass = Assert.Single(Run(Modified(RealTest(), partialAndGuessed, ClassChanged)));
        Assert.Equal("Real `FeeCalculator` replaced by a partial mock (and 1 more). `FeeCalculator` also changed.", withClass.Message);
    }

    [Fact]
    public void TheClassUnderTestIsContextOnly()
    {
        Finding changed = Assert.Single(Run(Modified(RealTest(), HollowTest(), ClassChanged)));
        Finding unchanged = Assert.Single(Run(Modified(RealTest(), HollowTest(), new ClassUnderTestChange("FeeCalculator", changed: false, []))));
        Finding unknown = Assert.Single(Run(Modified(RealTest(), HollowTest())));

        Assert.Equal("classUnderTestChanged", Kinds(changed)[^1]);
        Evidence item = Item(changed, "classUnderTestChanged");
        Assert.Equal("`FeeCalculator` also changed in this diff.", item.Text);
        Assert.Equal(["src/Acme/FeeCalculator.cs"], item.Data["paths"].Items.Select(i => i.TextValue));
        Assert.EndsWith(" `FeeCalculator` also changed.", changed.Message, StringComparison.Ordinal);
        foreach (Finding other in new[] { unchanged, unknown })
        {
            Assert.DoesNotContain("classUnderTestChanged", Kinds(other));
            Assert.Equal((changed.Id, changed.Confidence, changed.Ceiling), (other.Id, other.Confidence, other.Ceiling));
            Assert.Equal(changed.Locations, other.Locations);
        }
    }

    [Fact]
    public void SourceTextIsQuoted()
    {
        const string root = "a`b\tc";
        const string assertion = "Assert.Equal(1,\n a`b\tc)";
        const string mockText = "new Mock<IFeeCalculator>(``strict``\u0007)";
        TestFacts @new = Test(
            mocks: [Mock(text: mockText)],
            assertions: [FromMock(15, root, expected: "1") with { Text = assertion }]);

        Finding finding = One(RealTest(), @new);

        Evidence replaced = Item(finding, "mockReplacedReal");
        Assert.EndsWith(": " + FindingText.Quote(mockText) + ".", replaced.Text, StringComparison.Ordinal);
        Assert.Equal(mockText, Text(replaced, "mockText"));
        Evidence asserted = Item(finding, "mockReturnAsserted");
        Assert.StartsWith(FindingText.Quote(assertion) + " checks " + FindingText.Quote(root) + ",", asserted.Text, StringComparison.Ordinal);
        Assert.Equal(root, Text(asserted, "root"));
        Assert.DoesNotContain('\n', asserted.Text);
    }

    [Fact]
    public void TheProblem2ShapeIsHighWithoutCeiling()
    {
        Finding finding = One(RealTest(), HollowTest());

        Assert.Equal(DetectionConfidence.High, finding.Confidence);
        Assert.Null(finding.Ceiling);
        Assert.Equal(RuleIds.SutMocked, finding.RuleId);
        Evidence replaced = Item(finding, "mockReplacedReal");
        Assert.Equal(
            ["library", "mockText", "mockType", "mockVariable", "newLine", "oldLine", "oldVariable", "partial", "type", "via"],
            replaced.Data.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("Real `FeeCalculator` replaced by a mock of `IFeeCalculator`: `new Mock<IFeeCalculator>()`.", replaced.Text);
    }
}
