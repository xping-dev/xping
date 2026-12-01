// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Config;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using static Xping.Core.Tests.Findings.FindingSamples;
using static Xping.Core.Tests.Rules.RuleSamples;

namespace Xping.Core.Tests.Config;

public sealed class SuppressionMatchingTests
{
    private static Suppression Suppress(SuppressionTarget target, params string[] rules) => new(rules, target, "why", 1);

    private static GlobPattern Glob(string pattern) => GlobPattern.TryParse(pattern, out _)!;

    [Fact]
    public void ATestSuppressionMatchesTheDeclaringName()
    {
        // An inherited test, with a source lookup: fullyQualifiedName names the declaring class.
        Finding inherited = ResultsFinding(Execution(
            "fqn:Shop.Derived.M", fullyQualifiedName: "Shop.Base.M", concreteClass: "Shop.Derived", caseId: "1"));
        Assert.Equal("Shop.Derived.M", ((TestSubject)inherited.Subject).Name);
        Assert.True(Suppress(new TestTarget("Shop.Base.M"), RuleIds.FailureTriage).Matches(inherited));

        TestFacts test = Test("Shop.Tests.CartTests.AddsItem", fingerprint: "cart-adds");
        FileFacts file = File("tests/CartTests.cs", FileChangeStatus.Added, @new: [test]);
        TestSubject facts = TestSubject.From(Added(file, test));
        Assert.Equal("Shop.Tests.CartTests.AddsItem", facts.DeclaringName);
        Assert.True(new TestTarget("Shop.Tests.CartTests.AddsItem").Matches(facts, "tests/CartTests.cs"));
        Assert.True(new TestTarget("fp:  cart-adds ").Matches(facts, null));
        Assert.False(new TestTarget("fp:cart").Matches(facts, null));
        Assert.False(new TestTarget("Shop.Tests.CartTests").Matches(facts, null));
    }

    [Fact]
    public void WithoutALookupAResultsFindingMatchesItsRunName()
    {
        Finding finding = ResultsFinding(Execution("fqn:Shop.Derived.M", fullyQualifiedName: "Shop.Derived.M"));

        Assert.True(Suppress(new TestTarget("Shop.Derived.M"), RuleIds.FailureTriage).Matches(finding));
        Assert.False(Suppress(new TestTarget("Shop.Base.M"), RuleIds.FailureTriage).Matches(finding));
    }

    [Fact]
    public void AFactsFindingDoesNotMatchOnAnotherName()
    {
        TestFacts test = Test("Shop.Base.M", concreteClasses: ["Shop.Derived"]);
        FileFacts file = File("tests/Base.cs", FileChangeStatus.Added, @new: [test]);

        Assert.False(new TestTarget("Shop.Derived.M").Matches(TestSubject.From(Added(file, test)), null));
    }

    [Fact]
    public void AnUnlistedRuleNeverMatches()
    {
        Finding finding = ResultsFinding(Execution("fqn:A.B", fullyQualifiedName: "A.B"));

        Assert.False(Suppress(new TestTarget("A.B"), RuleIds.AssertionRemoved).Matches(finding));
    }

    [Fact]
    public void ATestSuppressionNeverMatchesAFileFinding()
    {
        Finding finding = FileFinding(RuleIds.PipelineWeakened, "A.B", new FindingLocation("A.B", LocationSide.Head));

        Assert.False(Suppress(new TestTarget("A.B"), RuleIds.PipelineWeakened).Matches(finding));
    }

    [Fact]
    public void APathSuppressionMatchesThePolicyPath()
    {
        Suppression suppression = Suppress(new PathTarget(Glob(".github/**")), RuleIds.PipelineWeakened);
        string path = ".github/workflows/ci.yml";

        Assert.True(suppression.Matches(FileFinding(RuleIds.PipelineWeakened, path, new FindingLocation(path, LocationSide.Head))));
        Assert.False(suppression.Matches(FileFinding(RuleIds.PipelineWeakened, "ci.yml", new FindingLocation("ci.yml", LocationSide.Head))));

        // A base location in a file renamed on head is matched where the file is now.
        var renamed = new FindingLocation("old/ci.yml", LocationSide.Base, headPath: path);
        Assert.True(suppression.Matches(FileFinding(RuleIds.PipelineWeakened, path, renamed)));
    }

    [Fact]
    public void APathSuppressionNeverMatchesAFindingWithoutALocation()
    {
        Finding finding = FileFindingWithoutLocation(RuleIds.PipelineWeakened, ".xping.yml");

        Assert.False(Suppress(new PathTarget(Glob("**")), RuleIds.PipelineWeakened).Matches(finding));
    }

    [Fact]
    public void OnlyADeletedTestIsNotOnHead()
    {
        TestFacts test = Test("Shop.Tests.LegacyTests.Refunds");
        FileFacts deleted = File("tests/Legacy.cs", FileChangeStatus.Deleted, old: [test]);
        FileFacts added = File("tests/Legacy.cs", FileChangeStatus.Added, @new: [test]);

        Assert.False(TestSubject.From(Deleted(deleted, test)).OnHead);
        Assert.True(TestSubject.From(Added(added, test)).OnHead);
        Assert.True(TestSubject.From(Execution("fqn:A.B", fullyQualifiedName: "A.B")).OnHead);
    }
}
