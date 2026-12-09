// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Matching;
using Xping.Core.Rules;
using Xping.Core.Rules.Fingerprints;
using Xping.Core.Rules.Inputs;
using Xping.Testing;

namespace Xping.Core.Tests.Rules.Fingerprints;

/// <summary>
/// Spec 033 §10.1: the Spec 003 facts fixtures through the matcher and XP006–XP008, with an
/// in-memory search built from each fixture's live head tests.
/// </summary>
public sealed class FingerprintFixtureTests
{
    // §10.1: each fixture's XP008 subjects (facts names), ordinal. A fixture not listed has none.
    private static readonly Dictionary<string, string[]> MissingSubjects = new(StringComparer.Ordinal)
    {
        ["bound-loosened"] = ["Acme.Billing.Tests.PremiumFeeTests.Calculate_PremiumOrder_ChargesAFee", "Acme.Billing.Tests.PremiumFeeTests.Score_IsOnTheRatingScale"],
        ["equal-strength-rewrite"] = ["Acme.Billing.Tests.FeeCalculatorTests.Calculate_StandardOrder_ReturnsFee"],
        ["expectation-unchanged"] = ["Acme.Billing.Tests.ExportTests.ExportPath_JoinsWithABackslash", "Acme.Billing.Tests.ExportTests.Export_StandardOrder_WritesTheQuotedFee"],
        ["expected-local-changed"] = ["Acme.Billing.Tests.InvoiceTests.Currency_NewInvoice_IsTheDefault", "Acme.Billing.Tests.InvoiceTests.Fee_StandardOrder_IsCharged"],
        ["helper-moved"] = ["Acme.Billing.Tests.RefundServiceTests.Refund_PartialAmount_UpdatesTheInvoice"],
        ["jest-weakened"] = ["Cart totals applies the voucher", "Cart totals lists every item"],
        ["problem1-timeout"] = ["Acme.Orders.Tests.OrderServiceTests.OrderService_ProcessesBatch_Under250ms"],
        ["problem2-hollowed"] = ["Acme.Billing.Tests.FeeCalculatorTests.Calculate_CrossBorderOrder_AddsSurcharge", "Acme.Billing.Tests.FeeCalculatorTests.Calculate_StandardOrder_AppliesFeeAndTax"],
        ["q10-dependency-mocked"] = ["Acme.Billing.Tests.FeeCalculatorTests.Calculate_AppliesTheDiscount", "Acme.Billing.Tests.FeeCalculatorTests.Calculate_UsesTheStoredRate"],
        ["q17-expected-changed"] = ["Acme.Billing.Tests.FeeCalculatorTests.Calculate_StandardOrder_ReturnsFee"],
        ["q9-count-to-not-empty"] = ["Acme.Shop.Tests.CartTests.Add_SeveralItems_KeepsEveryItem"],
        ["q9-exact-to-positive"] = ["Acme.Billing.Tests.FeeCalculatorTests.Calculate_StandardOrder_ReturnsFee"],
        ["q9-throws-to-throwsany"] = ["Acme.Billing.Tests.PaymentServiceTests.Pay_ClosedInvoice_Throws"],
        ["q9-tolerance"] = ["Acme.Billing.Tests.CurrencyConverterTests.ConvertToUsd_UsesTheDailyRate"],
        ["renamed-reformatted"] = ["Acme.Billing.Tests.InvoiceNumberTests.Format_PadsTheSequenceToSixDigits", "Acme.Billing.Tests.InvoiceNumberTests.Next_ReturnsTheFollowingNumber"],
        ["suppressed"] = ["Acme.Billing.Tests.LedgerTests.Close_EmptyPeriod_Succeeds", "Acme.Billing.Tests.LedgerTests.Post_BalancedEntry_Succeeds", "Acme.Billing.Tests.LedgerTests.Post_UnbalancedEntry_IsRejected"],
    };

    public static TheoryData<string> Fixtures { get; } =
    [
        .. Directory.GetDirectories(RepositoryPaths.Combine("samples", "facts"))
            .Where(d => File.Exists(System.IO.Path.Combine(d, "facts.json")))
            .Select(d => System.IO.Path.GetFileName(d))
            .Order(StringComparer.Ordinal),
    ];

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void EveryFixtureIsSilentOnDuplicatesAndChanges(string fixture)
    {
        (IReadOnlyList<TestChange> changes, ChangeSetFacts facts) = Load(fixture);

        Assert.Empty(Fp.Run(Fp.Xp006, changes, InMemoryFingerprintSearch.FromHead(facts), ChangedFiles(facts)));
        Assert.Empty(Fp.Run(Fp.Xp007, changes, InMemoryFingerprintSearch.FromHead(facts), ChangedFiles(facts)));
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void EveryFixtureReportsEachJudgedTestWithoutAFingerprint(string fixture)
    {
        (IReadOnlyList<TestChange> changes, ChangeSetFacts facts) = Load(fixture);

        IReadOnlyList<Finding> findings = Fp.Run(Fp.Xp008, changes, InMemoryFingerprintSearch.FromHead(facts), ChangedFiles(facts));

        Assert.Equal(
            MissingSubjects.GetValueOrDefault(fixture, []),
            findings.Select(f => ((TestSubject)f.Subject).Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void EveryFixtureIsListed() =>
        Assert.All(MissingSubjects.Keys, fixture => Assert.Contains(fixture, Fixtures.Select(row => row.Data)));

    [Fact]
    public void FingerprintValuesCoverEveryValueTheRulesAsk()
    {
        // Fp.Run asserts it on every unit case; this runs every fixture with a search that refuses any other value.
        foreach (string fixture in Fixtures.Select(row => row.Data))
        {
            (IReadOnlyList<TestChange> changes, ChangeSetFacts facts) = Load(fixture);
            StrictSearch search = new(InMemoryFingerprintSearch.FromHead(facts), FingerprintValues.Of(changes));
            RuleInputs inputs = new(TestChanges: changes, ChangedFiles: ChangedFiles(facts), FingerprintSearch: search);
            foreach (IRule rule in Fp.AllRules)
                _ = rule.Evaluate(new RuleContext(rule.Descriptor, inputs), TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public void FingerprintValuesAreEveryValueOutsideUnchangedTestsOnce()
    {
        TestFacts same = Fp.T("Same", "z-unchanged", line: 10);
        TestFacts old = Fp.T("Edited", "b", line: 30);
        TestFacts @new = Fp.T("Edited", "a", line: 30);
        TestFacts added = Fp.T("Added", "b", line: 50);
        TestFacts plain = Fp.T("Plain", line: 70);
        FileFacts file = Fp.File([same, old], [same, @new, added, plain]);

        Assert.Equal(
            ["a", "b"],
            FingerprintValues.Of([Fp.Unchanged(file, same), Fp.Modified(file, old, @new), Fp.Added(file, added), Fp.Added(file, plain)]));
    }

    private static (IReadOnlyList<TestChange> Changes, ChangeSetFacts Facts) Load(string fixture)
    {
        ChangeSetFacts facts = FactsJson.Read(File.ReadAllText(RepositoryPaths.Combine("samples", "facts", fixture, "facts.json")));
        return (TestChangeMatcher.Match(facts, TestContext.Current.CancellationToken).Changes, facts);
    }

    private static IReadOnlyList<ChangedFile> ChangedFiles(ChangeSetFacts facts) => [.. facts.Files.Select(Fp.Changed)];

    private sealed class StrictSearch(IFingerprintSearch inner, IReadOnlyList<string> allowed) : IFingerprintSearch
    {
        public IReadOnlyList<FingerprintUse> Find(string fingerprint, CancellationToken cancellationToken) =>
            allowed.Contains(fingerprint, StringComparer.Ordinal)
                ? inner.Find(fingerprint, cancellationToken)
                : throw new InvalidOperationException($"The rules asked for {fingerprint}, which FingerprintValues.Of doesn't list.");
    }
}
