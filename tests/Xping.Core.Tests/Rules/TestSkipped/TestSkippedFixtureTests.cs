// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Matching;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Testing;

namespace Xping.Core.Tests.Rules.TestSkipped;

/// <summary>Spec 030 §12.1: the Spec 003 facts fixtures through the matcher and XP003.</summary>
public sealed class TestSkippedFixtureTests
{
    private static readonly string[] Reporting = ["problem2-hollowed", "disabled", "jest-weakened"];

    public static TheoryData<string> Fixtures { get; } =
    [
        .. Directory.GetDirectories(RepositoryPaths.Combine("samples", "facts"))
            .Where(d => File.Exists(System.IO.Path.Combine(d, "facts.json")))
            .Select(d => System.IO.Path.GetFileName(d))
            .Order(StringComparer.Ordinal),
    ];

    public static TheoryData<string> SilentFixtures { get; } =
        [.. Fixtures.Select(row => row.Data).Where(f => !Reporting.Contains(f, StringComparer.Ordinal))];

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void EveryFixturePassesTheHarness(string fixture)
    {
        RuleInputs inputs = new(TestChanges: Changes(fixture), PullRequestText: new PullRequestText("Skip flaky tests", null, []));

        RuleHarness.AssertWellFormed(Xp003.Rule, inputs);
        RuleHarness.AssertDeterministic(Xp003.Rule, inputs);
        RuleHarness.AssertHistoryInvariant(Xp003.Rule, inputs);
        Xp003.AssertClaimInvariant(inputs);
    }

    [Fact]
    public void TheProblem2FixtureReportsTheFlakySkip()
    {
        Finding finding = Assert.Single(Run("problem2-hollowed"));

        Assert.EndsWith(".Calculate_CrossBorderOrder_AddsSurcharge", Xp003.Name(finding), StringComparison.Ordinal);
        Assert.Equal("Test skipped as flaky.", finding.Message);
        Assert.Equal(DetectionConfidence.High, finding.Confidence);
        Evidence skipped = Xp003.Item(finding, "testSkipped");
        Assert.Equal(("added", "attribute", "flaky"), (Xp003.Text(skipped, "change"), Xp003.Text(skipped, "how"), Xp003.Text(skipped, "reason")));
        Evidence claim = Xp003.Item(finding, "flakinessClaim");
        Assert.Equal(("skipReason", "flaky"), (Xp003.Text(claim, "from"), Xp003.Text(claim, "keyword")));
    }

    [Fact]
    public void TheDisabledFixtureReportsEveryHow()
    {
        IReadOnlyList<Finding> findings = Run("disabled");

        Assert.Equal(3, findings.Count);
        Assert.All(findings, f => Assert.Contains("ReceiptTests", Xp003.Name(f), StringComparison.Ordinal));
        Assert.All(findings, f => Assert.Equal(DetectionConfidence.High, f.Confidence));
        Assert.Equal(
            ["attributeRemoved", "commentedOut", "preprocessor"],
            findings.Select(f => Xp003.Text(Xp003.Item(f, "testDisabled"), "how")).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["Test attribute removed.", "Test commented out.", "Test compiled out."],
            findings.Select(f => f.Message).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void TheJestFixtureReportsTheVoucherSkip()
    {
        Finding finding = Assert.Single(Run("jest-weakened"));

        Assert.Contains("voucher", Xp003.Name(finding), StringComparison.Ordinal);
        Assert.Equal("Test skipped.", finding.Message);
    }

    [Theory]
    [MemberData(nameof(SilentFixtures))]
    public void OtherFixturesAreSilent(string fixture) => Assert.Empty(Run(fixture));

    internal static IReadOnlyList<TestChange> Changes(string fixture)
    {
        ChangeSetFacts facts = FactsJson.Read(File.ReadAllText(RepositoryPaths.Combine("samples", "facts", fixture, "facts.json")));
        return TestChangeMatcher.Match(facts, TestContext.Current.CancellationToken).Changes;
    }

    private static IReadOnlyList<Finding> Run(string fixture) =>
        RuleHarness.Evaluate(Xp003.Rule, new RuleInputs(TestChanges: Changes(fixture)));
}
