// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using static Xping.Core.Tests.Rules.SutMocked.Xp004;

namespace Xping.Core.Tests.Rules.SutMocked;

/// <summary>Spec 031 §5.2 and §5.4: an assertion on a value the test's own mock returns.</summary>
public sealed class SutMockedMockReturnTests
{
    private static MockFact Repo(string type = "IFeeRepository", bool partial = false, params MockSetup[] setups) =>
        Mock("repo", type, line: 11, partial: partial, setups: setups.Length == 0 ? [Setup("RateFor", "0.2")] : setups);

    // A test that acts on the real FeeCalculator with a mocked repository.
    private static TestFacts WithRepo(MockFact? repo = null, params AssertionFact[] assertions) =>
        Test(mocks: [repo ?? Repo()], constructions: [Real(line: 12)], assertions: assertions);

    [Fact]
    public void APairedTestNowAssertingAMockReturnFires()
    {
        Finding finding = One(WithRepo(null, FromRealCall(15, "rate", "0.2")), WithRepo(null, FromMock(15, "rate", "repo", "0.2")));

        Assert.Equal(["mockReturnAsserted"], Kinds(finding));
        Assert.Equal(DetectionConfidence.High, finding.Confidence);
        Assert.Null(finding.Ceiling);
        Assert.Equal("Assertion on `rate` checks the value mock `repo` was set up to return.", finding.Message);
    }

    [Fact]
    public void AnAddedTestAssertingItsMockReturnFires()
    {
        Finding finding = Assert.Single(Run(Added(WithRepo(null, FromMock(15, "rate", "repo", "0.2")))));

        Assert.Equal(["mockReturnAsserted"], Kinds(finding));
        Assert.Equal(DetectionConfidence.High, finding.Confidence);
    }

    [Fact]
    public void APreExistingMockReturnAssertionIsSilent() =>
        Assert.Empty(Run(
            WithRepo(null, FromMock(15, "rate", "repo", "0.2")),
            WithRepo(null, FromMock(16, "rate", "repo", "0.2"), FromRealCall(17))));

    [Fact]
    public void ANewMockReturnOnAnotherMockTypeFires()
    {
        Finding finding = One(
            WithRepo(null, FromMock(15, "rate", "repo", "0.2")),
            WithRepo(Repo("IRateTable"), FromMock(15, "rate", "repo", "0.2")));

        Assert.Equal("IRateTable", Text(Item(finding, "mockReturnAsserted"), "mockType"));
    }

    [Fact]
    public void AMockReturnOnAPartialMockIsHigh()
    {
        Finding finding = Assert.Single(Run(Added(WithRepo(Repo("FeeRepository", partial: true), FromMock(15, "rate", "repo", "0.2")))));

        Assert.Equal(DetectionConfidence.High, finding.Confidence);
        Assert.Null(finding.Ceiling);
    }

    [Fact]
    public void TheExpectedSetupReturnIsCited()
    {
        Finding finding = Assert.Single(Run(Added(WithRepo(null, FromMock(15, "rate", "repo", "0.2")))));

        Evidence item = Item(finding, "mockReturnAsserted");
        Assert.True(Flag(item, "expectsSetupReturn"));
        Assert.Equal(("RateFor", "0.2"), (Text(item, "member"), Text(item, "returns")));
        Assert.Equal(13, Whole(item, "setupLine"));
        Assert.Equal(("IFeeRepository", "moq"), (Text(item, "mockType"), Text(item, "library")));
        Assert.Equal(
            "`Assert.Equal(0.2, rate)` checks `rate`, which comes from mock `repo`, and expects what its setup returns: `0.2`.",
            item.Text);
    }

    [Fact]
    public void AnotherExpectedValueIsNotTheSetupReturn()
    {
        Finding finding = Assert.Single(Run(Added(WithRepo(null, FromMock(15, "rate", "repo", "0.3")))));

        Evidence item = Item(finding, "mockReturnAsserted");
        Assert.False(Flag(item, "expectsSetupReturn"));
        Assert.Equal(
            ["expectsSetupReturn", "library", "mockType", "mockVariable", "newLine", "root", "text"],
            item.Data.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("`Assert.Equal(0.3, rate)` checks `rate`, which comes from mock `repo`.", item.Text);
    }

    [Fact]
    public void TwoSetupsWithTheSameReturnCiteNone()
    {
        MockFact repo = Repo(setups: [Setup("RateFor", "0.2", 13), Setup("DefaultRate", "0.2", 14)]);

        Evidence item = Item(Assert.Single(Run(Added(WithRepo(repo, FromMock(15, "rate", "repo", "0.2"))))), "mockReturnAsserted");

        Assert.True(Flag(item, "expectsSetupReturn"));
        Assert.Equal("0.2", Text(item, "returns"));
        Assert.False(item.Data.ContainsKey("member"));
        Assert.False(item.Data.ContainsKey("setupLine"));
    }

    [Fact]
    public void AnOlderMockReturnOnTheSameTypeDoesNotHideANewOne()
    {
        Finding finding = One(
            WithRepo(null, FromMock(15, "rate", "repo", "0.2")),
            WithRepo(null, FromMock(15, "rate", "repo", "0.2"), FromMock(16, "fee", "repo", "0.2")));

        Assert.Equal("fee", Text(Item(finding, "mockReturnAsserted"), "root"));
    }

    [Fact]
    public void RealCallAndUnknownOriginsAreSilent()
    {
        AssertionFact unknown = FromRealCall(16, "total") with { ValueOrigin = new ValueOrigin { Kind = ValueOriginKind.Unknown } };
        AssertionFact literal = FromRealCall(17, "name") with { ValueOrigin = new ValueOrigin { Kind = ValueOriginKind.Literal } };

        Assert.Empty(Run(Added(WithRepo(null, FromRealCall(15), unknown, literal))));
    }

    [Fact]
    public void AnOriginWithoutAMockOrASubjectIsSilent()
    {
        AssertionFact noMock = FromMock(15, "rate") with { ValueOrigin = new ValueOrigin { Kind = ValueOriginKind.MockReturn } };
        AssertionFact noSubject = FromMock(16, "rate", "repo") with { Subject = null };

        Assert.Empty(Run(Added(WithRepo(null, noMock, noSubject))));
    }

    [Fact]
    public void AMissingMockFactFallsBackToTheVariable()
    {
        // No mock fact on the old side: the variables decide.
        TestFacts old = Test(assertions: [FromMock(15, "rate", "repo", "0.2")]);

        Assert.Empty(Run(old, WithRepo(null, FromMock(15, "rate", "repo", "0.2"))));

        Finding finding = One(old, Test(assertions: [FromMock(15, "rate", "table", "0.2")]));
        Evidence item = Item(finding, "mockReturnAsserted");
        Assert.False(item.Data.ContainsKey("mockType"));
        Assert.False(item.Data.ContainsKey("library"));
        Assert.False(Flag(item, "expectsSetupReturn"));
    }
}
