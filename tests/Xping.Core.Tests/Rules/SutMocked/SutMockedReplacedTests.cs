// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using static Xping.Core.Tests.Rules.SutMocked.Xp004;
using GuessFact = Xping.Core.Facts.ClassUnderTest;

namespace Xping.Core.Tests.Rules.SutMocked;

/// <summary>Spec 031 §5.1: a real acted-on object replaced by a mock.</summary>
public sealed class SutMockedReplacedTests
{
    [Fact]
    public void AMockedDependencyIsSilent()
    {
        TestFacts old = Test(
            constructions: [Real("InMemoryFeeRepository", "repository", actedOn: false, line: 11), Real(line: 12)],
            assertions: [FromRealCall(15)],
            guess: Guess(from: [ClassUnderTestSignal.Name, ClassUnderTestSignal.Construction, ClassUnderTestSignal.ActingCall]));
        TestFacts @new = Test(
            mocks: [Mock("repository", "IFeeCalculatorRepository", line: 11, setups: Setup("RateFor", "0.2"))],
            constructions: [Real(line: 12)],
            assertions: [FromRealCall(15)],
            guess: Guess(from: [ClassUnderTestSignal.Name, ClassUnderTestSignal.Construction, ClassUnderTestSignal.ActingCall]));

        Assert.Empty(Run(old, @new));
    }

    [Fact]
    public void AConstructionNotActedOnIsNeverReplaced() =>
        Assert.Empty(Run(Test(constructions: [Real(actedOn: false)]), Test(mocks: [Mock()])));

    [Theory]
    [InlineData("FeeCalculator", "IFeeCalculator")]
    [InlineData("IFeeCalculator", "FeeCalculator")]
    [InlineData("FeeCalculator", "FeeCalculator")]
    public void TheInterfacePrefixMatchesBothWays(string real, string mocked)
    {
        Finding finding = One(Test(constructions: [Real(real)]), Test(mocks: [Mock(type: mocked)]));

        Evidence item = Item(finding, "mockReplacedReal");
        Assert.Equal((real, mocked), (Text(item, "type"), Text(item, "mockType")));
        Assert.Equal(DetectionConfidence.High, finding.Confidence);
    }

    [Fact]
    public void ASubstringNeverMatches() =>
        Assert.Empty(Run(Test(constructions: [Real()]), Test(mocks: [Mock("repository", "IFeeCalculatorRepository")])));

    [Fact]
    public void TypeArgumentsMustMatch()
    {
        GuessFact guess = Guess("Repository<Order>");
        TestFacts old = Test(constructions: [Real("Repository<Order>", "repository")], guess: guess);

        Assert.Empty(Run(old, Test(mocks: [Mock("repository", "IRepository<Invoice>")], guess: guess)));
        Assert.Single(Run(old, Test(mocks: [Mock("repository", "IRepository<Order>")], guess: guess)));
    }

    [Fact]
    public void ATestStillActingOnTheRealClassIsSilent()
    {
        TestFacts @new = Test(mocks: [Mock("inner")], constructions: [Real(line: 14)], guess: Guess());

        Assert.Empty(Run(RealTest(), @new));
    }

    [Fact]
    public void ADeclaredSutReplacedByAMockFires()
    {
        Finding finding = One(Test(constructions: [Real(variable: "_sut", via: ConstructionVia.Declared)]), Test(mocks: [Mock()]));

        Evidence item = Item(finding, "mockReplacedReal");
        Assert.Equal(("declared", "_sut"), (Text(item, "via"), Text(item, "oldVariable")));
        Assert.Equal(DetectionConfidence.High, finding.Confidence);
    }

    [Fact]
    public void AFactoryConstructionReplacedByAMockFires()
    {
        Finding finding = One(Test(constructions: [Real(variable: null, via: ConstructionVia.Factory)]), Test(mocks: [Mock()]));

        Evidence item = Item(finding, "mockReplacedReal");
        Assert.Equal("factory", Text(item, "via"));
        Assert.False(item.Data.ContainsKey("oldVariable"));
    }

    [Fact]
    public void APartialMockIsMediumWithCeilingInfo()
    {
        Finding finding = One(RealTest(), Test(mocks: [Mock(type: "FeeCalculator", partial: true, setups: Setup("DiscountFor", "0.1"))]));

        Assert.Equal(DetectionConfidence.Medium, finding.Confidence);
        Assert.Equal(PolicyLevel.Info, finding.Ceiling);
        Assert.Equal("Real `FeeCalculator` replaced by a partial mock.", finding.Message);
        Evidence item = Item(finding, "mockReplacedReal");
        Assert.True(Flag(item, "partial"));
        Assert.Equal(
            "Real `FeeCalculator` replaced by a partial mock of `FeeCalculator`: `new Mock<FeeCalculator> { CallBase = true }`.",
            item.Text);
    }

    [Fact]
    public void AMockTheOldTestAlreadyHadIsNoReplacement()
    {
        // The old test wrapped a mock in a decorator; the new one builds it in CreateSut(), unseen.
        TestFacts old = Test(mocks: [Mock("inner")], constructions: [Real("FeeCalculator", "sut", line: 14)]);
        TestFacts @new = Test(mocks: [Mock("inner")], assertions: [FromRealCall(20)]);

        Assert.Empty(Run(old, @new));
    }

    [Fact]
    public void AnOldPartialMockDoesNotCoverANewFullOne()
    {
        TestFacts old = Test(mocks: [Mock(type: "FeeCalculator", partial: true)], constructions: [Real(line: 14)]);

        Assert.Single(Run(old, Test(mocks: [Mock(type: "FeeCalculator")])));
        Assert.Empty(Run(old with { Mocks = [Mock(type: "FeeCalculator")] }, Test(mocks: [Mock(type: "FeeCalculator", partial: true)])));
    }

    [Fact]
    public void AGuessWithConstructionAndActingCallMeansStillReal()
    {
        GuessFact strong = Guess(from: [ClassUnderTestSignal.Name, ClassUnderTestSignal.Construction, ClassUnderTestSignal.ActingCall]);

        Assert.Empty(Run(RealTest(), Test(mocks: [Mock()], guess: strong)));
        Assert.Single(Run(RealTest(), Test(mocks: [Mock()], guess: Guess(from: [ClassUnderTestSignal.Name, ClassUnderTestSignal.ActingCall]))));

        // A partial mock gets actingCall too, so the guess says nothing next to one.
        Finding partial = One(RealTest(), Test(mocks: [Mock(type: "FeeCalculator", partial: true)], guess: strong));
        Assert.Equal(["mockReplacedReal"], Kinds(partial));
    }
}
