// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Core.Rules.TestSkipped;
using static Xping.Core.Tests.Rules.TestSkipped.Xp003;

namespace Xping.Core.Tests.Rules.TestSkipped;

/// <summary>Spec 030 §6: keywords, sources, which claim a finding cites, and its excerpt.</summary>
public sealed class FlakinessClaimTests
{
    [Theory]
    [InlineData("flakes on CI", "flake")]
    [InlineData("Flaky", "flaky")]
    [InlineData("FLAKINESS again", "flakiness")]
    [InlineData("fails intermittently", "intermittent")]
    [InlineData("it is (unstable)", "unstable")]
    [InlineData("randomly  failing", "randomly fail")]
    [InlineData("randomly\tfails", "randomly fail")]
    [InlineData("not flaky", "flaky")]
    [InlineData("flakey", "flake")]
    [InlineData("snowflake", null)]
    [InlineData("unflaky", null)]
    [InlineData("randomly\nfail", null)]
    [InlineData("randomly\r\nfail", null)]
    [InlineData("randomlyfail", null)]
    [InlineData("", null)]
    public void KeywordsMatchAtAWordStart(string text, string? keyword) =>
        Assert.Equal(keyword, FlakinessClaims.FirstMatch(text)?.Keyword);

    [Fact]
    public void TheFirstMatchByPositionIsTheKeyword()
    {
        KeywordMatch? match = FlakinessClaims.FirstMatch("unstable and flaky");

        Assert.Equal(new KeywordMatch(0, "unstable"), match);
    }

    [Theory]
    [InlineData("retry_flaky_tests")]
    [InlineData("_flaky")]
    [InlineData("x9flaky")]
    public void AnUnderscoreIsAWordCharacter(string text) => Assert.Null(FlakinessClaims.FirstMatch(text));

    [Theory]
    [InlineData("Skip RefundsOrder, it's flaky", true)]
    [InlineData("RefundsOrder", true)]
    [InlineData("`RefundsOrder`.", true)]
    [InlineData("refundsorder is flaky", false)]
    [InlineData("RefundsOrderTwice is flaky", false)]
    [InlineData("Test_RefundsOrder is flaky", false)]
    [InlineData("RefundsOrder_Partial is flaky", false)]
    [InlineData("RefundsOrderTwice and RefundsOrder", true)]
    public void AShortNameIsMatchedAsAWholeWord(string text, bool names) =>
        Assert.Equal(names, FlakinessClaims.Names(text, "RefundsOrder"));

    [Fact]
    public void ASkipReasonIsItsOwnClaim()
    {
        Finding finding = One(Test(), Test(skip: Skip("flaky on Windows")), Pr(title: "Skip TaxTests, flaky"));

        Assert.Equal("Test skipped as flaky.", finding.Message);
        Evidence claim = Item(finding, "flakinessClaim");
        Assert.Equal(EvidenceSource.Diff, claim.Source);
        Assert.Equal("The skip reason says flaky: `flaky on Windows`.", claim.Text);
        Assert.Equal(("skipReason", "flaky", "flaky on Windows"), (Text(claim, "from"), Text(claim, "keyword"), Text(claim, "excerpt")));
        Assert.False(claim.Data["namesTest"].BooleanValue);
        Assert.Equal(["testSkipped", "flakinessClaim"], Kinds(finding));
    }

    [Fact]
    public void APrClaimNamingATestIsTargeted()
    {
        IReadOnlyList<TestChange> changes = Pairs(
            (Test("RefundsOrder", 10), Test("RefundsOrder", 10, Skip())),
            (Test("LegacyExport", 50), Test("LegacyExport", 50).Disabled()));

        IReadOnlyList<Finding> findings = Run(changes, Pr(description: "Skip RefundsOrder, it's flaky"));

        Finding skipped = Assert.Single(findings, f => Name(f).EndsWith("RefundsOrder", StringComparison.Ordinal));
        Finding disabled = Assert.Single(findings, f => Name(f).EndsWith("LegacyExport", StringComparison.Ordinal));
        Evidence claim = Item(skipped, "flakinessClaim");
        Assert.Equal(EvidenceSource.PullRequest, claim.Source);
        Assert.Equal("description", Text(claim, "from"));
        Assert.True(claim.Data["namesTest"].BooleanValue);
        Assert.True(claim.Data["targeted"].BooleanValue);
        Assert.Equal("Test skipped as flaky.", skipped.Message);
        Assert.DoesNotContain(disabled.Evidence, e => e.Kind == "flakinessClaim");
        Assert.Equal("Test commented out.", disabled.Message);
    }

    [Fact]
    public void AnUntargetedPrClaimAppliesToEveryFinding()
    {
        IReadOnlyList<TestChange> changes = Pairs(
            (Test("RefundsOrder", 10), Test("RefundsOrder", 10, Skip())),
            (Test("TaxTotals", 50), Test("TaxTotals", 50, Skip(line: 49))));

        IReadOnlyList<Finding> findings = Run(changes, Pr(title: "Skipping flaky tests"));

        Assert.Equal(2, findings.Count);
        Assert.All(findings, f =>
        {
            Evidence claim = Item(f, "flakinessClaim");
            Assert.Equal("title", Text(claim, "from"));
            Assert.False(claim.Data["namesTest"].BooleanValue);
            Assert.False(claim.Data["targeted"].BooleanValue);
            Assert.Equal("The PR title says flaky: `Skipping flaky tests`.", claim.Text);
            Assert.Equal("Test skipped as flaky.", f.Message);
        });
    }

    [Fact]
    public void AGeneralClaimReachesTestsNoSourceNames()
    {
        IReadOnlyList<TestChange> changes = Pairs(
            (Test("RefundsOrder", 10), Test("RefundsOrder", 10, Skip())),
            (Test("TaxTotals", 50), Test("TaxTotals", 50, Skip(line: 49))));

        IReadOnlyList<Finding> findings = Run(changes, Pr("Skip flaky tests on CI", null, "RefundsOrder is flaky"));

        Evidence refunds = Item(Assert.Single(findings, f => Name(f).EndsWith("RefundsOrder", StringComparison.Ordinal)), "flakinessClaim");
        Evidence tax = Item(Assert.Single(findings, f => Name(f).EndsWith("TaxTotals", StringComparison.Ordinal)), "flakinessClaim");
        Assert.Equal(("commitMessage", true), (Text(refunds, "from"), refunds.Data["namesTest"].BooleanValue));
        Assert.Equal(("title", false), (Text(tax, "from"), tax.Data["namesTest"].BooleanValue));
        Assert.True(tax.Data["targeted"].BooleanValue);
    }

    [Fact]
    public void NamingAModifiedTestIsNaming()
    {
        // "fix flaky OrderSync" is about OrderSync even though only its body changed.
        IReadOnlyList<TestChange> changes = Pairs(
            (Test("RefundsOrder", 10), Test("RefundsOrder", 10, Skip())),
            (Test("OrderSync", 50), Test("OrderSync", 51)));

        Finding finding = Assert.Single(Run(changes, Pr(title: "fix flaky OrderSync")));

        Assert.DoesNotContain(finding.Evidence, e => e.Kind == "flakinessClaim");
        Assert.Equal("Test skipped.", finding.Message);
    }

    [Fact]
    public void TheCitedClaimFollowsSourceOrder()
    {
        Finding finding = One(Test(), Test(skip: Skip()), Pr("flaky title", "flaky description", "flaky commit"));

        Assert.Equal("title", Text(Item(finding, "flakinessClaim"), "from"));

        finding = One(Test(), Test(skip: Skip()), Pr("plain", "unstable description", "flaky commit"));
        Assert.Equal("description", Text(Item(finding, "flakinessClaim"), "from"));
        Assert.Equal("unstable", Text(Item(finding, "flakinessClaim"), "keyword"));

        finding = One(Test(), Test(skip: Skip()), Pr(null, null, "first commit", "second: flaky", "third: flaky"));
        Evidence claim = Item(finding, "flakinessClaim");
        Assert.Equal(("commitMessage", "second: flaky"), (Text(claim, "from"), Text(claim, "excerpt")));
    }

    [Fact]
    public void ACommitMessageClaimWorksWithoutTitleOrDescription()
    {
        Finding finding = Assert.Single(Run(Deleted(Test()), Pr(null, null, "Remove intermittent RefundsOrder")));

        Assert.Equal("Test deleted as flaky.", finding.Message);
        Evidence claim = Item(finding, "flakinessClaim");
        Assert.Equal("A commit message says flaky: `Remove intermittent RefundsOrder`.", claim.Text);
        Assert.True(claim.Data["namesTest"].BooleanValue);
    }

    [Fact]
    public void NoPullRequestTextLeavesSkipReasonsOnly()
    {
        Assert.Equal("Test skipped as flaky.", One(Test(), Test(skip: Skip("flaky"))).Message);
        Assert.DoesNotContain(One(Test(), Test(skip: Skip("sandbox down"))).Evidence, e => e.Kind == "flakinessClaim");
        Assert.DoesNotContain(One(Test(), Test().Disabled()).Evidence, e => e.Kind == "flakinessClaim");
    }

    [Fact]
    public void APrClaimReplacesTheReasonInTheMessage()
    {
        Finding finding = One(Test(), Test(skip: Skip("waiting on #123")), Pr(description: "Skip RefundsOrder, it's flaky"));

        Assert.Equal("Test skipped as flaky.", finding.Message);
        Assert.Equal("Skip added by an attribute: `waiting on #123`.", Item(finding, "testSkipped").Text);
    }

    [Fact]
    public void TheExcerptStartsNearTheMatch()
    {
        string prefix = new('a', 50);
        Assert.Equal("…" + new string('a', 29) + " flaky here", FlakinessClaims.Excerpt(prefix + " flaky here", 51));
        Assert.Equal("short flaky", FlakinessClaims.Excerpt("first line\r\nshort flaky\r\nlast", 18));
        Assert.Equal(new string('b', 40) + "flaky", FlakinessClaims.Excerpt(new string('b', 40) + "flaky", 40));

        // A cut that would split a surrogate pair moves one back.
        string emoji = new string('c', 19) + "\U0001F600" + new string('d', 28) + " flaky";
        int index = emoji.IndexOf("flaky", StringComparison.Ordinal);
        Assert.Equal("…\U0001F600" + new string('d', 28) + " flaky", FlakinessClaims.Excerpt(emoji, index));
    }

    [Fact]
    public void TheExcerptInDataIsCollapsed()
    {
        string description = "Context line\r\n" + new string('x', 45) + "   is\tflaky  on   CI";
        Finding finding = One(Test(), Test(skip: Skip()), Pr(description: description));

        Evidence claim = Item(finding, "flakinessClaim");
        Assert.Equal("…" + new string('x', 24) + " is flaky on CI", Text(claim, "excerpt"));
        Assert.Equal("The PR description says flaky: `…" + new string('x', 24) + " is flaky on CI`.", claim.Text);
    }

    [Fact]
    public void AHostileClaimIsQuoted()
    {
        const string description = "flaky\u0007 `x` <script>alert(1)</script> [x](http://e.example) @team **bold** end\nnext line";
        Finding finding = One(Test(), Test(skip: Skip()), Pr(description: description));

        Evidence claim = Item(finding, "flakinessClaim");
        Assert.Equal(
            "The PR description says flaky: ``flaky `x` <script>alert(1)</script> [x](http://e.example) @team **bold** end``.",
            claim.Text);
        Assert.Equal("flaky `x` <script>alert(1)</script> [x](http://e.example) @team **bold** end", Text(claim, "excerpt"));
        Assert.Equal("Test skipped as flaky.", finding.Message);
    }

    [Fact]
    public void TheClaimNeverChangesALevel()
    {
        // Run asserts §10 for every case with PR text; this one mixes every signal and source.
        IReadOnlyList<TestChange> changes =
        [
            .. Pairs(
                (Test("RefundsOrder", 10), Test("RefundsOrder", 10, Skip("flaky", conditional: true))),
                (Test("TaxTotals", 50), Test("TaxTotals", 50, Skip(line: 49))),
                (Test("Print", 90), Test("Print", 90).Disabled())),
        ];
        PullRequestText pr = Pr("Skip flaky tests", "Print is unstable", "TaxTotals randomly fails");

        IReadOnlyList<Finding> findings = Run(changes, pr);

        Assert.Equal(3, findings.Count);
        Assert.All(findings, f => Assert.Contains(f.Evidence, e => e.Kind == "flakinessClaim"));
    }

    [Fact]
    public void TheGuideListsEveryKeyword()
    {
        string guide = RuleGuides.Section(RuleIds.TestSkipped, RuleGuideSection.WhatItFinds);

        Assert.All(FlakinessClaims.Keywords, k => Assert.Contains($"- `{k}`", guide, StringComparison.Ordinal));
    }
}
