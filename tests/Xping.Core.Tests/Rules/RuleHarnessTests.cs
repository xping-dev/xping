// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Core.Tests.Facts;
using Xping.Core.Tests.Findings;
using Xping.Session.Identity;
using Xping.Session.Models.Executions;
using Xunit.Sdk;
using static Xping.Core.Tests.Rules.RuleSamples;
using static Xping.Core.Tests.Rules.TestRules;

namespace Xping.Core.Tests.Rules;

public sealed class RuleHarnessTests
{
    private static readonly TestFacts Kept = Test("Shop.Tests.CartTests.Keeps", "cart-keeps", line: 10);
    private static readonly TestFacts Changed = Test("Shop.Tests.CartTests.Adds", "cart-adds", line: 30);
    private static readonly TestFacts Added = Test("Shop.Tests.CartTests.Clears", line: 50);
    private static readonly TestFacts Copy = Test("Shop.Tests.CartTests.AddsAgain", "cart-adds", line: 70);
    private static readonly TestFacts Gone = Test("Shop.Tests.LegacyTests.Refunds", line: 10);

    [Fact]
    public void TheEchoRulePassesAllThreeChecks() => AssertPassesAll(new EchoRule(), Inputs());

    [Fact]
    public void TheEchoRuleReadsHistoryWhenItIsThere()
    {
        IBaselineSource neverFails = AdversarialBaselines.All(Inputs()).Single(s => s.ToString() == "NeverFails");

        IReadOnlyList<Finding> findings = RuleHarness.Evaluate(new EchoRule(), Inputs() with { Baselines = neverFails });

        Assert.All(findings, f => Assert.Contains(f.Evidence, e => e.Source == EvidenceSource.History));
        Assert.All(findings, f => Assert.NotNull(f.HistoryConfidence));
    }

    [Fact]
    public void AHistoryLoweringRuleFailsTheHistoryCheckNamingTheFinding()
    {
        HistoryLoweringRule rule = new();
        string id = RuleHarness.Evaluate(rule, Inputs())[0].Id.Value;

        XunitException failure = Assert.ThrowsAny<XunitException>(() => RuleHarness.AssertHistoryInvariant(rule, Inputs()));

        Assert.Contains("NeverFails", failure.Message, StringComparison.Ordinal);
        Assert.Contains(id, failure.Message, StringComparison.Ordinal);
        RuleHarness.AssertDeterministic(rule, Inputs());
        RuleHarness.AssertWellFormed(rule, Inputs());
    }

    [Fact]
    public void AHistoryVerdictRulePassesTheHistoryCheck()
    {
        HistoryVerdictRule rule = new();
        IBaselineSource alwaysFails = AdversarialBaselines.All(Inputs()).Single(s => s.ToString() == "AlwaysFails");

        Assert.NotEqual(
            RuleHarness.Evaluate(rule, Inputs())[0].Message,
            RuleHarness.Evaluate(rule, Inputs() with { Baselines = alwaysFails })[0].Message);
        AssertPassesAll(rule, Inputs());
    }

    [Fact]
    public void AnOrderDependentRuleFailsTheDeterminismCheck()
    {
        OrderDependentRule rule = new();

        Assert.ThrowsAny<XunitException>(() => RuleHarness.AssertDeterministic(rule, Inputs()));
        RuleHarness.AssertHistoryInvariant(rule, Inputs());
        RuleHarness.AssertWellFormed(rule, Inputs());
    }

    [Fact]
    public void AnUndeclaredInputRuleFailsEveryCheck()
    {
        UndeclaredInputRule rule = new();

        Assert.Throws<UndeclaredRuleInputException>(() => RuleHarness.AssertHistoryInvariant(rule, Inputs()));
        Assert.Throws<UndeclaredRuleInputException>(() => RuleHarness.AssertDeterministic(rule, Inputs()));
        Assert.Throws<UndeclaredRuleInputException>(() => RuleHarness.AssertWellFormed(rule, Inputs()));
    }

    [Fact]
    public void ADuplicateIdRuleFailsTheWellFormedCheck() =>
        AssertMalformed(new DuplicateIdRule(), "returned 2 times");

    [Fact]
    public void ALongMessageRuleFailsTheWellFormedCheckOnItsMessage() =>
        AssertMalformed(new LongMessageRule(), "message is 201 code units");

    [Fact]
    public void AHistoryOnlyEvidenceRuleFailsTheWellFormedCheck() =>
        AssertMalformed(new HistoryOnlyEvidenceRule(), "no evidence from the diff or the results");

    [Fact]
    public void AnUngatedMediumRuleFailsTheWellFormedCheck() =>
        AssertMalformed(new UngatedMediumRule(), "medium confidence without ceiling info");

    [Fact]
    public void ACaseKeyFactsRuleFailsTheWellFormedCheck() =>
        AssertMalformed(new CaseKeyFactsRule(), "has a class or case part");

    [Fact]
    public void AnEchoResultsRulePassesAllThreeChecks()
    {
        EchoResultsRule rule = new();
        RuleInputs inputs = ResultsInputs();

        IReadOnlyList<Finding> findings = RuleHarness.Evaluate(rule, inputs);

        Assert.Equal(3, findings.Count);
        Assert.All(findings, f => Assert.Contains('#', Assert.IsType<TestSubject>(f.Subject).Key));
        AssertPassesAll(rule, inputs);
    }

    [Fact]
    public void AdversarialSourcesAnswerTheEmptyEnvironmentOfASessionWithoutOne()
    {
        RuleInputs inputs = new(Results: TestRules.Run(
        [
            NewSession(null, FindingSamples.Execution(IdentityKeys.ForRunName("Shop.Tests.CartTests.Adds", null), "Shop.Tests.CartTests.Adds")),
            NewSession("linux-x64"),
        ]));

        foreach (IBaselineSource source in AdversarialBaselines.All(inputs).Where(s => s.ToString() != "Empty"))
        {
            IReadOnlyList<TestBaseline> found = source.ForDeclaration(["fqn:Shop.Tests.CartTests.Adds"]);

            Assert.Equal(
                ["", "linux-x64", AdversarialBaselines.UnrelatedEnvironment],
                found.Select(b => b.EnvironmentKey).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        }
    }

    [Fact]
    public void ARuleWithoutBaselinesPassesTheHistoryCheckTrivially() =>
        RuleHarness.AssertHistoryInvariant(new OrderDependentRule(), Inputs());

    [Fact]
    public void ARuleRunsFromFactsFixturesAlone()
    {
        ChangeSetFacts facts = FactsFixtures.Read("problem2-hollowed");
        RuleInputs inputs = new(TestChanges: PairByName(facts));
        EchoRule rule = new();

        IReadOnlyList<Finding> findings = RuleHarness.Evaluate(rule, inputs);

        Assert.Equal(
            [
                "fqn:Acme.Billing.Tests.FeeCalculatorTests.Calculate_StandardOrder_AppliesFeeAndTax",
                "fqn:Acme.Billing.Tests.FeeCalculatorTests.Calculate_CrossBorderOrder_AddsSurcharge",
            ],
            findings.Select(f => Assert.IsType<TestSubject>(f.Subject).Key));
        Assert.All(findings, f => Assert.Equal(
            new FindingLocation("tests/Acme.Billing.Tests/FeeCalculatorTests.cs", LocationSide.Head, f.PrimaryLocation!.Span),
            f.PrimaryLocation));
        AssertPassesAll(rule, inputs);
    }

    private static void AssertPassesAll(IRule rule, RuleInputs inputs)
    {
        RuleHarness.AssertHistoryInvariant(rule, inputs);
        RuleHarness.AssertDeterministic(rule, inputs);
        RuleHarness.AssertWellFormed(rule, inputs);
    }

    private static void AssertMalformed(IRule rule, string problem)
    {
        XunitException failure = Assert.ThrowsAny<XunitException>(() => RuleHarness.AssertWellFormed(rule, Inputs()));
        Assert.Contains(problem, failure.Message, StringComparison.Ordinal);
    }

    // Changed, added, deleted from a renamed file, an unchanged test, and a copy sharing a
    // fingerprint: enough to tell shuffles apart and to exercise the shared-key part.
    private static RuleInputs Inputs()
    {
        FileFacts cart = File(
            "tests/CartTests.cs",
            old: [Kept, Changed],
            @new: [Kept, Changed with { Span = Changed.Span with { EndLine = 40 } }, Added, Copy]);
        FileFacts legacy = File("tests/Core/LegacyTests.cs", FileChangeStatus.Renamed, old: [Gone], @new: [], oldPath: "tests/Legacy/LegacyTests.cs");
        TestChange[] changes =
        [
            Paired(TestChangeKind.Unchanged, cart, Kept, Kept),
            Paired(TestChangeKind.Modified, cart, Changed, cart.New!.Tests[1]),
            RuleSamples.Added(cart, Added),
            RuleSamples.Added(cart, Copy),
            Deleted(legacy, Gone),
        ];
        return new RuleInputs(TestChanges: changes);
    }

    private static RuleInputs ResultsInputs()
    {
        TestExecution Failing(string fqn, string? caseId, string? target = null) =>
            FindingSamples.Execution(IdentityKeys.ForRunName(fqn, caseId), fqn, caseId: caseId, target: target) with
            {
                Failure = new Failure
                {
                    Signature = new FailureSignature
                    {
                        Version = 1,
                        Hash = "0123456789abcdef",
                        Dialect = SignatureDialect.DotNet,
                        Quality = SignatureQuality.Full,
                    },
                },
            };

        return new RuleInputs(Results: TestRules.Run(
        [
            NewSession("linux-x64", Failing("Shop.Tests.CartTests.Adds", "1"), Failing("Shop.Tests.CartTests.Adds", "2", "net8.0")),
            NewSession("windows-x64", Failing("Shop.Tests.CartTests.Adds", "1")),
        ]));
    }
}
