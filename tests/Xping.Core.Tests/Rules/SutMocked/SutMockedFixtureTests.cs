// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Core.Tests.Rules.TestSkipped;

namespace Xping.Core.Tests.Rules.SutMocked;

/// <summary>Spec 031 §10.1: the Spec 003 facts fixtures through the matcher and XP004.</summary>
public sealed class SutMockedFixtureTests
{
    private static readonly string[] Reporting = ["problem2-hollowed", "q10-dependency-mocked"];

    public static TheoryData<string> Fixtures => TestSkippedFixtureTests.Fixtures;

    public static TheoryData<string> SilentFixtures { get; } =
        [.. TestSkippedFixtureTests.Fixtures.Select(row => row.Data).Where(f => !Reporting.Contains(f, StringComparer.Ordinal))];

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void EveryFixturePassesTheHarness(string fixture)
    {
        RuleInputs inputs = new(TestChanges: TestSkippedFixtureTests.Changes(fixture));

        RuleHarness.AssertWellFormed(Xp004.Rule, inputs);
        RuleHarness.AssertDeterministic(Xp004.Rule, inputs);
        RuleHarness.AssertHistoryInvariant(Xp004.Rule, inputs);
    }

    [Fact]
    public void TheProblem2FixtureFiresWithBothHighSignals()
    {
        Finding finding = Assert.Single(Run("problem2-hollowed"));

        Assert.EndsWith(".Calculate_StandardOrder_AppliesFeeAndTax", Xp004.Name(finding), StringComparison.Ordinal);
        Assert.Equal(DetectionConfidence.High, finding.Confidence);
        Assert.Null(finding.Ceiling);
        Assert.Equal(
            "Real `FeeCalculator` replaced by a mock of `IFeeCalculator`, and the test asserts the mock's own return.",
            finding.Message);
        Assert.Equal(["mockReplacedReal", "mockReturnAsserted"], Xp004.Kinds(finding));

        Evidence replaced = Xp004.Item(finding, "mockReplacedReal");
        Assert.Equal(
            ("FeeCalculator", "new", "calculator", "IFeeCalculator", "moq"),
            (Xp004.Text(replaced, "type"), Xp004.Text(replaced, "via"), Xp004.Text(replaced, "oldVariable"), Xp004.Text(replaced, "mockType"), Xp004.Text(replaced, "library")));
        Assert.False(Xp004.Flag(replaced, "partial"));

        Evidence asserted = Xp004.Item(finding, "mockReturnAsserted");
        Assert.Equal(
            ("fee", "calculator", "Calculate", "42.5"),
            (Xp004.Text(asserted, "root"), Xp004.Text(asserted, "mockVariable"), Xp004.Text(asserted, "member"), Xp004.Text(asserted, "returns")));
        Assert.True(Xp004.Flag(asserted, "expectsSetupReturn"));
    }

    [Fact]
    public void TheQ10FixtureFiresOnlyOnThePartialReplacement()
    {
        Finding finding = Assert.Single(Run("q10-dependency-mocked"));

        Assert.EndsWith(".Calculate_AppliesTheDiscount", Xp004.Name(finding), StringComparison.Ordinal);
        Assert.Equal(["mockReplacedReal"], Xp004.Kinds(finding));
        Assert.True(Xp004.Flag(Xp004.Item(finding, "mockReplacedReal"), "partial"));
        Assert.Equal("Real `FeeCalculator` replaced by a partial mock.", finding.Message);
        Assert.Equal(DetectionConfidence.Medium, finding.Confidence);
        Assert.Equal(PolicyLevel.Info, finding.Ceiling);
    }

    [Theory]
    [MemberData(nameof(SilentFixtures))]
    public void OtherFixturesAreSilent(string fixture) => Assert.Empty(Run(fixture));

    private static IReadOnlyList<Finding> Run(string fixture) =>
        RuleHarness.Evaluate(Xp004.Rule, new RuleInputs(TestChanges: TestSkippedFixtureTests.Changes(fixture)));
}
