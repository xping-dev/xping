// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using static Xping.Core.Tests.Rules.SutMocked.Xp004;

namespace Xping.Core.Tests.Rules.SutMocked;

/// <summary>Spec 031 §5.3: a new mock that matches the guessed class under test.</summary>
public sealed class SutMockedGuessedTests
{
    [Fact]
    public void AnAddedTestMockingItsNamedClassIsMedium()
    {
        Finding finding = Assert.Single(Run(Added(Test(mocks: [Mock("calc")], guess: Guess()))));

        Assert.Equal(DetectionConfidence.Medium, finding.Confidence);
        Assert.Equal(PolicyLevel.Info, finding.Ceiling);
        Assert.Equal("Mocks `IFeeCalculator`, which looks like the class under test `FeeCalculator`.", finding.Message);
        Evidence item = Item(finding, "guessedClassMocked");
        Assert.Equal(
            "Mock `calc` of `IFeeCalculator` matches `FeeCalculator`, the class under test guessed from the test class name.",
            item.Text);
        Assert.Equal(("FeeCalculator", "high", "head"), (Text(item, "type"), Text(item, "guessConfidence"), Text(item, "guessSide")));
        Assert.Equal(["name"], item.Data["guessFrom"].Items.Select(i => i.TextValue));
        Assert.False(Flag(item, "partial"));
    }

    [Fact]
    public void AMockOfTheOldGuessIsMedium()
    {
        // The old test got its object from CreateSut(): no construction to replace.
        TestFacts old = Test(assertions: [FromRealCall(15)], guess: Guess(confidence: Confidence.Medium, from: [ClassUnderTestSignal.Name, ClassUnderTestSignal.ActingCall]));

        Finding finding = One(old, Test(mocks: [Mock()], assertions: [FromRealCall(15)]));

        Evidence item = Item(finding, "guessedClassMocked");
        Assert.Equal(("medium", "base"), (Text(item, "guessConfidence"), Text(item, "guessSide")));
        Assert.Equal(["name", "actingCall"], item.Data["guessFrom"].Items.Select(i => i.TextValue));
        Assert.EndsWith("guessed from the test class name and an acting call.", item.Text, StringComparison.Ordinal);
        Assert.Equal(DetectionConfidence.Medium, finding.Confidence);
    }

    [Fact]
    public void UnsortedGuessSignalsAreWrittenInOneOrderInTextAndData()
    {
        TestFacts test = Test(mocks: [Mock()], guess: Guess(from: [ClassUnderTestSignal.ActingCall, ClassUnderTestSignal.Name, ClassUnderTestSignal.ActingCall]));

        Evidence item = Item(Assert.Single(Run(Added(test))), "guessedClassMocked");

        Assert.Equal(["name", "actingCall"], item.Data["guessFrom"].Items.Select(i => i.TextValue));
        Assert.EndsWith("guessed from the test class name and an acting call.", item.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void AGuessIsMatchedWithoutTypeArguments()
    {
        Finding finding = Assert.Single(Run(Added(Test(mocks: [Mock("repository", "IRepository<Invoice>")], guess: Guess("Repository<Order>")))));

        Assert.Equal("Repository<Order>", Text(Item(finding, "guessedClassMocked"), "type"));
    }

    [Fact]
    public void AMockTheOldTestAlreadyHadIsSilent() =>
        Assert.Empty(Run(
            Test(mocks: [Mock()], assertions: [FromRealCall(15)], guess: Guess()),
            Test(mocks: [Mock(line: 13)], assertions: [FromRealCall(16)], guess: Guess())));

    [Fact]
    public void APartialMockMadeFullIsNew()
    {
        TestFacts partial = Test(mocks: [Mock(type: "FeeCalculator", partial: true)], guess: Guess());
        TestFacts full = Test(mocks: [Mock(type: "FeeCalculator")], guess: Guess());

        Finding finding = One(partial, full);
        Assert.Equal(["guessedClassMocked"], Kinds(finding));

        Assert.Empty(Run(full, partial));
    }

    [Fact]
    public void AMockNextToARealActedOnClassIsSilent() =>
        Assert.Empty(Run(Added(Test(mocks: [Mock("inner")], constructions: [Real(line: 14)], guess: Guess()))));

    [Fact]
    public void AReplacementMockIsNotAlsoGuessed()
    {
        Finding finding = One(RealTest(), Test(mocks: [Mock()], guess: Guess()));

        Assert.Equal(["mockReplacedReal"], Kinds(finding));
    }

    [Fact]
    public void NoGuessIsSilent() => Assert.Empty(Run(Added(Test(mocks: [Mock()]))));

    [Fact]
    public void AGuessThatMatchesNoMockIsSilent() =>
        Assert.Empty(Run(Added(Test(mocks: [Mock("gateway", "IPriceGateway")], guess: Guess("PricePublisher")))));
}
