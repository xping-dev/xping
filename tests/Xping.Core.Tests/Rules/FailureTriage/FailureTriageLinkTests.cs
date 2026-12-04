// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules.FailureTriage;
using Xping.Core.Rules.Inputs;
using Xping.Session.Models;
using Xping.Session.Models.Executions;
using static Xping.Core.Tests.Rules.FailureTriage.Xp005;

namespace Xping.Core.Tests.Rules.FailureTriage;

/// <summary>The change link (Spec 032 §7).</summary>
public sealed class FailureTriageLinkTests
{
    private static Finding Linked(
        IReadOnlyList<TestChange> changes,
        IReadOnlyList<ChangedFile>? files = null,
        TestExecution? execution = null) =>
        One(Inputs([Initial(execution ?? Exec(TestOutcome.Failed))], changes, files ?? []));

    private static Evidence Link(Finding finding) => Item(finding, "changeLink");

    private static bool? IsLinked(Finding finding) =>
        Item(finding, "triageVerdict").Data.TryGetValue("linked", out EvidenceValue? linked) ? linked.BooleanValue : null;

    [Theory]
    [InlineData(TestChangeKind.Added, "added", "This change adds the test.")]
    [InlineData(TestChangeKind.Modified, "modified", "This change modifies the test.")]
    [InlineData(TestChangeKind.Renamed, "renamed", "This change renames the test.")]
    [InlineData(TestChangeKind.Moved, "moved", "This change moves the test.")]
    [InlineData(TestChangeKind.Split, "split", "This change splits the test.")]
    [InlineData(TestChangeKind.Merged, "merged", "This change merges the test.")]
    public void AChangedTestIsLinked(TestChangeKind kind, string change, string text)
    {
        Finding finding = Linked([Change(kind)]);

        Evidence link = Link(finding);
        Assert.Equal("testChanged", link.Data["link"].TextValue);
        Assert.Equal(change, link.Data["change"].TextValue);
        Assert.Equal(["tests/Shop.Tests/CheckoutTests.cs"], link.Data["paths"].Items.Select(i => i.TextValue));
        Assert.Equal(text, link.Text);
        Assert.True(IsLinked(finding));
    }

    [Fact]
    public void AChangedClassIsLinked()
    {
        ClassUnderTestChange flag = new("Shop.Checkout", changed: true, ["src/Shop/Checkout.cs"]);

        Evidence link = Link(Linked([Change(TestChangeKind.Unchanged, classUnderTest: flag)]));

        Assert.Equal("classUnderTestChanged", link.Data["link"].TextValue);
        Assert.Equal("Shop.Checkout", link.Data["type"].TextValue);
        Assert.Equal(["src/Shop/Checkout.cs"], link.Data["paths"].Items.Select(i => i.TextValue));
        Assert.Equal("`Shop.Checkout` changed in this diff.", link.Text);
        Assert.False(link.Data.ContainsKey("change"));
    }

    [Fact]
    public void AChangedTestBeatsAChangedClass()
    {
        ClassUnderTestChange flag = new("Shop.Checkout", changed: true, ["src/Shop/Checkout.cs"]);

        Assert.Equal("testChanged", Link(Linked([Change(TestChangeKind.Modified, classUnderTest: flag)])).Data["link"].TextValue);
    }

    [Fact]
    public void AnUnchangedTestInAChangedFileIsLinked()
    {
        Evidence link = Link(Linked([Change(TestChangeKind.Unchanged)]));

        Assert.Equal("testFileChanged", link.Data["link"].TextValue);
        Assert.Equal("The test's file changed in this diff.", link.Text);
    }

    [Fact]
    public void ASourceFileInTheDiffIsLinked()
    {
        Evidence link = Link(Linked(
            [],
            [TestSource("tests/Shop.Tests/CheckoutTests.cs")],
            Exec(TestOutcome.Failed, file: "tests/Shop.Tests/CheckoutTests.cs")));

        Assert.Equal("testFileChanged", link.Data["link"].TextValue);
        Assert.Equal(["tests/Shop.Tests/CheckoutTests.cs"], link.Data["paths"].Items.Select(i => i.TextValue));
    }

    [Theory]
    [InlineData("Billing.Tests.FeeCalculatorTests.Adds_Surcharge", null)]
    [InlineData("Billing.Tests.FeeCalculatorTest.Adds_Surcharge", null)]
    [InlineData("Billing.Tests.FeeCalculatorSpec.Adds_Surcharge", null)]
    [InlineData("Billing.Tests.FeeCalculatorSpecs.Adds_Surcharge", null)]
    [InlineData("Billing.Tests.FeeCalculatorTests+WhenNegative.Adds_Surcharge", null)]
    [InlineData("Billing.Tests.FeeCalculatorTests<System.Int32>.Adds_Surcharge", null)]
    [InlineData("Billing.Tests.FeeCalculatorTests`1[[System.Int32, System.Private.CoreLib]].Adds_Surcharge", null)]
    [InlineData("Billing.Tests.BaseTests.Adds_Surcharge", "Billing.Tests.FeeCalculatorTests")]
    [InlineData("FeeCalculatorTests.Adds_Surcharge", null)]
    public void ATestClassNameMatchesAProductionFile(string fqn, string? concreteClass)
    {
        Finding finding = Linked(
            [],
            [Production("src/Billing/FeeCalculator.cs"), Production("src/Billing/Other.cs"), TestSource("src/Billing/Tax.cs")],
            Exec(TestOutcome.Failed, fqn: fqn, concreteClass: concreteClass));

        Evidence link = Link(finding);
        Assert.Equal("namesChangedFile", link.Data["link"].TextValue);
        Assert.Equal(["src/Billing/FeeCalculator.cs"], link.Data["paths"].Items.Select(i => i.TextValue));
        Assert.Equal("`src/Billing/FeeCalculator.cs` changed in this diff; it matches the test class's name.", link.Text);
    }

    [Theory]
    [InlineData("Billing.Tests.FeeCalculatorTestsHelper.Adds_Surcharge")]
    [InlineData("Billing.Tests.Tests.Adds_Surcharge")]
    [InlineData("Adds_Surcharge")]
    [InlineData("Billing.Tests.FeeCalculatorTests.Adds_Surcharge")]
    public void ANameThatMatchesNoProductionFileIsNoLink(string fqn)
    {
        // The last case: FeeCalculator.cs changed, but as a test file, not production.
        Finding finding = Linked(
            [],
            [Production("src/Billing/Tests.cs"), TestSource("src/Billing/FeeCalculator.cs"), Production("src/Billing/FeeCalculatorTestsHelper.cs.bak")],
            Exec(TestOutcome.Failed, fqn: fqn));

        Assert.Empty(Items(finding, "changeLink"));
        Assert.False(IsLinked(finding));
    }

    [Fact]
    public void TheInnermostNestedClassThatMatchesWins()
    {
        Evidence link = Link(Linked(
            [],
            [Production("src/Billing/FeeCalculator.cs"), Production("src/Billing/WhenNegative.cs")],
            Exec(TestOutcome.Failed, fqn: "Billing.Tests.FeeCalculatorTests+WhenNegative.Adds")));

        Assert.Equal(["src/Billing/WhenNegative.cs"], link.Data["paths"].Items.Select(i => i.TextValue));
    }

    [Fact]
    public void SeveralMatchingFilesAreCounted()
    {
        Evidence link = Link(Linked(
            [],
            [Production("src/b/FeeCalculator.cs"), Production("src/a/FeeCalculator.cs"), Production("src/c/FeeCalculator.ts")],
            Exec(TestOutcome.Failed, fqn: "Billing.Tests.FeeCalculatorTests.Adds")));

        Assert.Equal(
            ["src/a/FeeCalculator.cs", "src/b/FeeCalculator.cs", "src/c/FeeCalculator.ts"],
            link.Data["paths"].Items.Select(i => i.TextValue));
        Assert.Equal("`src/a/FeeCalculator.cs` and 2 more changed in this diff; it matches the test class's name.", link.Text);
    }

    [Fact]
    public void TheNameMatchNeverOverrulesTheFlag()
    {
        ClassUnderTestChange flag = new("Shop.Checkout", changed: false, []);

        Evidence link = Link(Linked(
            [Change(TestChangeKind.Unchanged, classUnderTest: flag)],
            [Production("src/Shop/Checkout.cs")]));

        Assert.Equal("testFileChanged", link.Data["link"].TextValue);
    }

    [Fact]
    public void AnUnknownFlagIsNoLink()
    {
        ClassUnderTestChange flag = new("Shop.Checkout", changed: null, []);

        Assert.Equal("testFileChanged", Link(Linked([Change(TestChangeKind.Unchanged, classUnderTest: flag)])).Data["link"].TextValue);
    }

    [Fact]
    public void MissingInputsLeaveTheLinkUnknown()
    {
        TestSession session = Initial(Exec(TestOutcome.Failed, fqn: "Billing.Tests.FeeCalculatorTests.Adds"));

        Finding noFiles = One(Inputs([session], changes: [Change(TestChangeKind.Modified)]));
        Finding noChanges = One(Inputs([session], files: [Production("src/Billing/FeeCalculator.cs")]));

        Assert.All([noFiles, noChanges], f =>
        {
            Assert.Empty(Items(f, "changeLink"));
            Assert.Null(IsLinked(f));
        });
    }

    [Fact]
    public void AnotherTestsChangeIsNoMatch()
    {
        Finding finding = Linked([Change(TestChangeKind.Modified, "Shop.Tests.CheckoutTests.Totals_Order")]);

        Assert.Empty(Items(finding, "changeLink"));
        Assert.False(IsLinked(finding));
    }

    [Fact]
    public void TheLinkDoesNotDependOnChangeOrder()
    {
        TestChange inB = Change(TestChangeKind.Modified, path: "tests/b/CheckoutTests.cs");
        TestChange inA = Change(TestChangeKind.Unchanged, path: "tests/a/CheckoutTests.cs");
        TestChange inC = Change(TestChangeKind.Renamed, path: "tests/c/CheckoutTests.cs");

        Evidence first = Link(Linked([inB, inA, inC]));
        Evidence second = Link(Linked([inC, inB, inA]));

        Assert.Equal(first, second);
        Assert.Equal(["tests/b/CheckoutTests.cs"], first.Data["paths"].Items.Select(i => i.TextValue));
    }

    [Fact]
    public void TheLocationFallsBackToTheTestChange()
    {
        TestChange change = Change(TestChangeKind.Unchanged);

        Finding finding = Linked([change]);

        Assert.Equal([FindingLocation.From(change.New!)], finding.Locations);
    }

    [Fact]
    public void TheSessionsSourceIsTheLocationEvenWithAChange()
    {
        Finding finding = Linked([Change(TestChangeKind.Unchanged)], execution: Exec(TestOutcome.Failed, file: "tests/Shop.Tests/Other.cs"));

        Assert.Equal("tests/Shop.Tests/Other.cs", Assert.Single(finding.Locations).Path);
    }

    [Fact]
    public void ClassNamesStripGenericsAndOneSuffix()
    {
        Assert.Equal(["WhenNegative", "FeeCalculator"], ChangeLinks.ClassNames("Ns.FeeCalculatorTests+WhenNegative.Adds", null));
        Assert.Equal(["FeeCalculator"], ChangeLinks.ClassNames("Ns.FeeCalculatorTests<System.Int32>.Adds", null));
        Assert.Equal(["FeeCalculatorTests"], ChangeLinks.ClassNames("Ns.FeeCalculatorTestsTests.Adds", null));
        Assert.Equal(["Cart"], ChangeLinks.ClassNames("Ns.CartTests.Adds<System.Collections.Generic.List<System.Int32>>", null));
        Assert.Empty(ChangeLinks.ClassNames("Adds", null));
        Assert.Empty(ChangeLinks.ClassNames("Ns.Tests.Adds", null));
    }
}
