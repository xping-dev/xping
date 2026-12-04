// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Core.Tests.Rules.AssertionRemoved;
using static Xping.Core.Tests.Rules.TestSkipped.Xp003;

namespace Xping.Core.Tests.Rules.TestSkipped;

/// <summary>Spec 030 §4 and §5: which changes XP003 reads and which signals fire.</summary>
public sealed class TestSkippedSignalTests
{
    // §4: changes.
    [Fact]
    public void AnUnchangedTestIsNotRead()
    {
        FileFacts file = RuleSamples.File(FilePath, old: [Test()], @new: [Test(skip: Skip())]);
        TestChange unchanged = RuleSamples.Paired(TestChangeKind.Unchanged, file, Test(), Test(skip: Skip()));

        Assert.Empty(Run([unchanged]));
    }

    [Fact]
    public void EachSplitPieceIsJudgedOnItsOwn()
    {
        IReadOnlyList<TestChange> changes = Xp001.Split(
            Test("Refunds", 10),
            Test("Refunds_Full", 10),
            Test("Refunds_Partial", 50, Skip(line: 49)));

        Finding finding = Assert.Single(Run(changes));

        Assert.Equal(Prefix + "Refunds_Partial", Name(finding));
        Assert.Equal("Test skipped.", finding.Message);
    }

    [Fact]
    public void AMergeIsOneFinding()
    {
        IReadOnlyList<TestChange> changes = Xp001.Merge(
            Test("Refunds", 10, Skip()),
            Test("Refunds_Full", 10),
            Test("Refunds_Partial", 50));

        Finding finding = Assert.Single(Run(changes));

        Assert.Equal(Prefix + "Refunds", Name(finding));
    }

    [Fact]
    public void AMergeSourceIsNotDeleted() =>
        Assert.Empty(Run(Xp001.Merge(Test("Refunds", 10), Test("Refunds_Full", 10), Test("Refunds_Partial", 50))));

    [Fact]
    public void AnAddedSkippedTestIsSilent()
    {
        FileFacts file = RuleSamples.File(FilePath, old: [], @new: [Test("Skipped", 10, Skip()), Test("Off", 50).Disabled()]);

        Assert.Empty(Run([.. file.New!.Tests.Select(t => RuleSamples.Added(file, t))]));
    }

    [Fact]
    public void ChangesDoNotDependOnInputOrder()
    {
        // Run shuffles the changes three times (Spec 004 §8) and asserts the same findings.
        IReadOnlyList<TestChange> pairs = Pairs(
            (Test("A", 10), Test("A", 10, Skip())),
            (Test("B", 50), Test("B", 50).Disabled()),
            (Test("C", 90), Test("C", 90)));

        Assert.Equal(2, Run(pairs).Count);
    }

    // §5.1: skipped.
    [Fact]
    public void ASkipAddedFires()
    {
        Finding finding = One(Test(), Test(skip: Skip("waiting for the tax service sandbox")));

        Assert.Equal("Test skipped: `waiting for the tax service sandbox`.", finding.Message);
        Evidence item = Item(finding, "testSkipped");
        Assert.Equal("Skip added by an attribute: `waiting for the tax service sandbox`.", item.Text);
        Assert.Equal(("added", "attribute", "test", false), (Text(item, "change"), Text(item, "how"), Text(item, "scope"), item.Data["conditional"].BooleanValue));
        Assert.Equal("waiting for the tax service sandbox", Text(item, "reason"));
        Assert.False(item.Data.ContainsKey("oldScope"));
        Assert.False(item.Data.ContainsKey("oldConditional"));
        Assert.Equal(EvidenceSource.Diff, item.Source);
    }

    [Theory]
    [InlineData(SkipHow.Attribute, "Skip added by an attribute.", "Test skipped.")]
    [InlineData(SkipHow.Explicit, "Skip added as explicit.", "Test made explicit.")]
    [InlineData(SkipHow.Runtime, "Skip added at run time.", "Test skipped.")]
    [InlineData(SkipHow.Inconclusive, "Skip added as inconclusive.", "Test made inconclusive.")]
    [InlineData(null, "Skip added.", "Test skipped.")]
    public void EverySkipHowIsWorded(SkipHow? how, string item, string message)
    {
        Finding finding = One(Test(), Test(skip: Skip(how: how)));

        Assert.Equal(item, Item(finding, "testSkipped").Text);
        Assert.Equal(message, finding.Message);
        Assert.Equal(how is null, !Item(finding, "testSkipped").Data.ContainsKey("how"));
    }

    [Fact]
    public void ACaseSkipAddedFires()
    {
        Finding finding = One(Test(), Test(skip: Skip(cases: true)));

        Assert.Equal("Some cases skipped.", finding.Message);
        Assert.Equal("Skip added to some cases by an attribute.", Item(finding, "testSkipped").Text);
        Assert.Equal("cases", Text(Item(finding, "testSkipped"), "scope"));
    }

    [Fact]
    public void ACaseSkipWidenedToTheTestFires()
    {
        Finding finding = One(Test(skip: Skip(cases: true)), Test(skip: Skip()));

        Assert.Equal("Skip widened to the whole test.", finding.Message);
        Evidence item = Item(finding, "testSkipped");
        Assert.Equal("Skip widened from some cases to the whole test.", item.Text);
        Assert.Equal(("widened", "test", "cases", false), (Text(item, "change"), Text(item, "scope"), Text(item, "oldScope"), item.Data["oldConditional"].BooleanValue));
    }

    [Fact]
    public void AConditionalSkipMadeUnconditionalFires()
    {
        Finding finding = One(Test(skip: Skip(conditional: true)), Test(skip: Skip()));

        Assert.Equal("Skip made unconditional.", finding.Message);
        Assert.Equal("Skip no longer depends on a condition.", Item(finding, "testSkipped").Text);
        Assert.True(Item(finding, "testSkipped").Data["oldConditional"].BooleanValue);
    }

    [Fact]
    public void ScopeWinsWhenBothWidened()
    {
        Finding finding = One(Test(skip: Skip(conditional: true, cases: true)), Test(skip: Skip()));

        Assert.Equal("Skip widened to the whole test.", finding.Message);
    }

    [Theory]
    [InlineData(false, false, true, false)] // test → cases
    [InlineData(false, true, true, false)] // test, conditional → cases, unconditional
    [InlineData(false, false, false, true)] // unconditional → conditional
    [InlineData(true, false, false, true)] // cases, unconditional → test, conditional
    [InlineData(true, true, true, true)] // equal
    public void ANarrowerOrSidewaysSkipIsSilent(bool oldCases, bool oldConditional, bool newCases, bool newConditional) =>
        Assert.Empty(Run(Test(skip: Skip(cases: oldCases, conditional: oldConditional)), Test(skip: Skip(cases: newCases, conditional: newConditional))));

    [Fact]
    public void AChangedHowOrReasonIsSilent()
    {
        Assert.Empty(Run(Test(skip: Skip("old", SkipHow.Attribute)), Test(skip: Skip("new", SkipHow.Explicit))));
        Assert.Empty(Run(Test(skip: Skip("flaky", conditional: true)), Test(skip: Skip("other", SkipHow.Runtime, conditional: true))));
    }

    [Fact]
    public void ARemovedSkipIsSilent() => Assert.Empty(Run(Test(skip: Skip()), Test()));

    [Fact]
    public void AConditionalSkipIsMediumWithCeilingInfo()
    {
        Finding finding = One(Test(), Test(skip: Skip(how: SkipHow.Runtime, conditional: true)));

        Assert.Equal((DetectionConfidence.Medium, PolicyLevel.Info), (finding.Confidence, finding.Ceiling));
        Assert.Equal("Test skipped under a condition.", finding.Message);
        Assert.Equal("Skip added under a condition at run time.", Item(finding, "testSkipped").Text);
    }

    [Fact]
    public void AnUnconditionalCaseSkipIsHigh()
    {
        Finding finding = One(Test(), Test(skip: Skip(cases: true)));

        Assert.Equal((DetectionConfidence.High, (PolicyLevel?)null), (finding.Confidence, finding.Ceiling));
    }

    [Fact]
    public void ASkipOnAReEnabledTestIsSilent() => Assert.Empty(Run(Test().Disabled(), Test(skip: Skip())));

    // §5.2: disabled.
    [Theory]
    [InlineData(DisabledHow.CommentedOut, "commentedOut", "Test commented out.", "Test commented out.")]
    [InlineData(DisabledHow.Preprocessor, "preprocessor", "Test compiled out.", "Test compiled out by a constant-false `#if`.")]
    [InlineData(DisabledHow.AttributeRemoved, "attributeRemoved", "Test attribute removed.", "Test attribute removed: the method no longer runs as a test.")]
    [InlineData(null, null, "Test disabled.", "Test disabled.")]
    public void EveryDisabledHowFires(DisabledHow? how, string? data, string message, string text)
    {
        Finding finding = One(Test("Print", 10), Test("Print", 14).Disabled(how));

        Assert.Equal(message, finding.Message);
        Evidence item = Item(finding, "testDisabled");
        Assert.Equal(text, item.Text);
        Assert.Equal(data, item.Data.TryGetValue("how", out EvidenceValue? value) ? value.TextValue : null);
        Assert.Equal((10L, 14L), (item.Data["oldLine"].WholeNumberValue, item.Data["newLine"].WholeNumberValue));
    }

    [Fact]
    public void AnAlreadyDisabledTestIsSilent()
    {
        Assert.Empty(Run(Test().Disabled(DisabledHow.Preprocessor), Test().Disabled()));
        Assert.Empty(Run(Test(skip: Skip()), Test().Disabled()));
        Assert.Single(Run(Test(skip: Skip(conditional: true)), Test().Disabled()));
        Assert.Single(Run(Test(skip: Skip(cases: true)), Test().Disabled()));
    }

    [Fact]
    public void AReEnabledTestIsSilent() => Assert.Empty(Run(Test().Disabled(), Test()));

    [Fact]
    public void ADisabledTestIsHigh()
    {
        Finding finding = One(Test(skip: Skip(conditional: true)), Test().Disabled(DisabledHow.AttributeRemoved));

        Assert.Equal((DetectionConfidence.High, (PolicyLevel?)null), (finding.Confidence, finding.Ceiling));
    }

    // §5.3: deleted.
    [Fact]
    public void ADeletedTestFires()
    {
        Finding finding = Assert.Single(Run(Deleted(Test("Email", 20))));

        Assert.Equal("Test deleted.", finding.Message);
        Assert.Equal(Prefix + "Email", Name(finding));
        Evidence item = Item(finding, "testDeleted");
        Assert.Equal("Test deleted.", item.Text);
        Assert.Equal((20L, false), (item.Data["oldLine"].WholeNumberValue, item.Data["fileDeleted"].BooleanValue));
        Assert.False(item.Data.ContainsKey("ambiguousWith"));
        Assert.Equal((DetectionConfidence.High, (PolicyLevel?)null), (finding.Confidence, finding.Ceiling));
    }

    [Fact]
    public void ADeletedDisabledTestIsSilent() => Assert.Empty(Run(Deleted(Test().Disabled())));

    [Fact]
    public void ADeletedOrDisabledSkippedTestIsSilent()
    {
        Assert.Empty(Run(Deleted(Test(skip: Skip()))));
        Assert.Empty(Run(Test(skip: Skip(how: SkipHow.Explicit)), Test().Disabled()));
        Assert.Single(Run(Deleted(Test(skip: Skip(conditional: true)))));
        Assert.Single(Run(Deleted(Test(skip: Skip(cases: true)))));
    }

    [Fact]
    public void AnAmbiguousDeletionNamesItsCandidatesAtMedium()
    {
        Finding finding = Assert.Single(Run(Deleted(Test("RefundsOrder", 10), candidates: [Test("RefundsOrder_Partial", 50)])));

        Assert.Equal("Test deleted (or renamed to `RefundsOrder_Partial`).", finding.Message);
        Assert.Equal("Test deleted; it may have been renamed to `RefundsOrder_Partial`.", Item(finding, "testDeleted").Text);
        Assert.Equal((DetectionConfidence.Medium, PolicyLevel.Info), (finding.Confidence, finding.Ceiling));
    }

    [Fact]
    public void ADeletedFileIsSaid()
    {
        Finding finding = Assert.Single(Run(Deleted(Test(), FileChangeStatus.Deleted)));

        Assert.Equal("Test deleted.", finding.Message);
        Evidence item = Item(finding, "testDeleted");
        Assert.Equal("Test deleted along with its file.", item.Text);
        Assert.True(item.Data["fileDeleted"].BooleanValue);
    }
}
