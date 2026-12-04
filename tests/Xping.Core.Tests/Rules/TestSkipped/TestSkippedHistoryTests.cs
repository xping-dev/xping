// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using static Xping.Core.Tests.Rules.TestSkipped.Xp003;

namespace Xping.Core.Tests.Rules.TestSkipped;

/// <summary>Spec 030 §7, §9's history parts, §10 and §12.2: the cited group, the verdict and the words.</summary>
public sealed class TestSkippedHistoryTests
{
    private const string ShortName = "Calculate_CrossBorderOrder_AddsSurcharge";

    [Fact]
    public void TheProblem2ClaimIsNotFlaky()
    {
        IReadOnlyList<TestChange> changes = TestSkippedFixtureTests.Changes("problem2-hollowed");
        TestChange skipped = Assert.Single(changes, c => c.New?.Test.Skip is not null && c.Old?.Test.Skip is null);
        Xp003History history = new Xp003History().Add(skipped.Old!.Test, 380);

        Finding finding = Assert.Single(Run(changes, baselines: history));

        Assert.Equal("Test skipped as flaky, but 0 failures in 380 runs on `main`.", finding.Message);
        Evidence failures = Item(finding, "failureHistory");
        Assert.Equal("0 failures in 380 runs on `main`.", failures.Text);
        Assert.Equal(EvidenceSource.History, failures.Source);
        Assert.Equal((Xp003History.Env, skipped.Old.Test.Name), (Text(failures, "environmentKey"), Text(failures, "test")));
        Assert.False(failures.Data.ContainsKey("target"));
        Evidence verdict = Item(finding, "flakinessVerdict");
        Assert.Equal(EvidenceSource.Verdict, verdict.Source);
        Assert.Equal("notFlaky", Text(verdict, "verdict"));
        Assert.Equal("History doesn't back the claim: 0 failures in 380 runs on `main`.", verdict.Text);
        Assert.Equal(new HistoryConfidence(HistoryConfidenceLevel.High, 380), finding.HistoryConfidence);
        Assert.Equal(["testSkipped", "flakinessClaim", "failureHistory", "flakinessVerdict"], Kinds(finding));
    }

    [Fact]
    public void SixFlakyIn380IsFlaky()
    {
        Finding finding = Skipped("flaky", new Xp003History().Add(Old, 380, flaky: 6));

        Assert.Equal("Test skipped as flaky; 6 of 380 runs on `main` failed first time (1.6 %): link an issue.", finding.Message);
        Evidence verdict = Item(finding, "flakinessVerdict");
        Assert.Equal("flaky", Text(verdict, "verdict"));
        Assert.Equal((6, 380), (verdict.Data["firstAttemptFailures"].WholeNumberValue, verdict.Data["runs"].WholeNumberValue));
        Assert.Equal(
            "History backs the claim: 6 of 380 runs on `main` failed first time (1.6 %), so link an issue to track it.",
            verdict.Text);
        Assert.DoesNotContain("0 failures", finding.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyFinalFailuresAreNotFlaky()
    {
        Finding finding = Skipped("flaky", new Xp003History().Add(Old, 2000, final: 1));

        Assert.Equal(
            "Test skipped as flaky; 1 of 2000 runs on `main` failed first time (0.1 %), none passed on retry.",
            finding.Message);
        Evidence verdict = Item(finding, "flakinessVerdict");
        Assert.Equal("failedNotFlaky", Text(verdict, "verdict"));
        Assert.Equal("History shows failures but no retry passes: 1 of 2000 runs on `main` failed first time (0.1 %).", verdict.Text);
        Assert.DoesNotContain("issue", verdict.Text, StringComparison.Ordinal);
        Assert.Equal(
            "Test skipped as flaky; 1 of 2500 runs on `main` failed first time (<0.1 %), none passed on retry.",
            Skipped("flaky", new Xp003History().Add(Old, 2500, final: 1)).Message);
    }

    [Fact]
    public void AFailingEnvironmentIsNeverHiddenByACleanOne()
    {
        Xp003History history = new Xp003History()
            .Add(Old, 380)
            .Add(Old, 10, flaky: 3, environment: Xp003History.Windows, target: "net8.0");

        Finding finding = Skipped("flaky", history);

        Evidence verdict = Item(finding, "flakinessVerdict");
        Assert.Equal(("flaky", Xp003History.Windows, "net8.0"), (Text(verdict, "verdict"), Text(verdict, "environmentKey"), Text(verdict, "target")));
        Evidence failures = Item(finding, "failureHistory");
        Assert.Equal((Xp003History.Windows, "net8.0"), (Text(failures, "environmentKey"), Text(failures, "target")));
        Assert.Equal("Test skipped as flaky; 3 of 10 runs on `main` failed first time (30 %): link an issue (low confidence).", finding.Message);
    }

    [Fact]
    public void ACleanHistoryCitesTheMostRuns()
    {
        Xp003History history = new Xp003History()
            .Add(Old, 100)
            .Add(Old, 380, environment: Xp003History.Windows)
            .Add(Old, 380, environment: "os:macos/arch:arm64/job:test");

        Finding finding = Skipped("flaky", history);

        // A tie goes to the first group in Group order: macOS sorts before Windows.
        Assert.Equal("os:macos/arch:arm64/job:test", Text(Item(finding, "failureHistory"), "environmentKey"));
        Assert.Equal("Test skipped as flaky, but 0 failures in 380 runs on `main`.", finding.Message);
    }

    [Fact]
    public void AFlakyMergeSourceIsNotHiddenByACleanOne()
    {
        TestFacts full = Test("Refunds_Full", 10);
        TestFacts partial = Test("Refunds_Partial", 50);
        IReadOnlyList<TestChange> changes = Xping.Core.Tests.Rules.AssertionRemoved.Xp001.Merge(Test("Refunds", 10, Skip("flaky")), full, partial);
        Xp003History history = new Xp003History().Add(full, 380).Add(partial, 100, flaky: 5);

        Finding finding = Assert.Single(Run(changes, baselines: history));

        Assert.Equal(partial.Name, Text(Item(finding, "failureHistory"), "test"));
        Assert.Equal("flaky", Text(Item(finding, "flakinessVerdict"), "verdict"));
    }

    [Fact]
    public void FailuresBelowTheFloorGiveNoHistory()
    {
        Xp003History history = new Xp003History()
            .Add(Old, 380)
            .Add(Old, 4, final: 3, environment: Xp003History.Windows);

        Finding finding = Skipped("flaky", history);

        Assert.Equal("Test skipped as flaky.", finding.Message);
        Assert.Equal(["testSkipped", "flakinessClaim"], Kinds(finding));
        Assert.Null(finding.HistoryConfidence);
    }

    [Fact]
    public void NoClaimMeansNoVerdictButHistoryIsCited()
    {
        Finding clean = Skipped(null, new Xp003History().Add(Old, 380));
        Finding failing = Skipped(null, new Xp003History().Add(Old, 380, flaky: 23));

        Assert.Equal("Test skipped; 0 failures in 380 runs on `main`.", clean.Message);
        Assert.Equal(["testSkipped", "failureHistory"], Kinds(clean));
        Assert.Equal("Test skipped; 23 of 380 runs on `main` failed first time (6.1 %).", failing.Message);
        Assert.Equal(["testSkipped", "failureHistory"], Kinds(failing));
        Assert.Equal(
            "Test skipped: `waiting for the tax service sandbox`; 0 failures in 380 runs on `main`.",
            Skipped("waiting for the tax service sandbox", new Xp003History().Add(Old, 380)).Message);
    }

    [Fact]
    public void BelowTheFloorTheMessageIsDiffOnly()
    {
        Finding finding = Skipped("flaky", new Xp003History().Add(Old, 4));

        Assert.Equal("Test skipped as flaky.", finding.Message);
        Assert.Equal(["testSkipped", "flakinessClaim"], Kinds(finding));
    }

    [Fact]
    public void LowConfidenceIsWorded()
    {
        Finding finding = Skipped("flaky", new Xp003History().Add(Old, 20));

        Assert.Equal("Test skipped as flaky, but 0 failures in 20 runs on `main` (low confidence).", finding.Message);
        Assert.Equal(new HistoryConfidence(HistoryConfidenceLevel.Low, 20), finding.HistoryConfidence);
    }

    [Fact]
    public void ARenamedTestFindsItsOldHistory()
    {
        TestFacts old = Test("RefundsOrder", 10);
        TestFacts @new = Test("RefundsOrder_Renamed", 10, Skip("flaky"));
        FileFacts file = RuleSamples.File(FilePath, old: [old], @new: [@new]);
        IReadOnlyList<TestChange> changes = [RuleSamples.Paired(TestChangeKind.Renamed, file, old, @new)];

        Finding finding = Assert.Single(Run(changes, baselines: new Xp003History().Add(old, 380)));

        Assert.Equal(old.Name, Text(Item(finding, "failureHistory"), "test"));
        Assert.Equal("Test skipped as flaky, but 0 failures in 380 runs on `main`.", finding.Message);
    }

    [Fact]
    public void ADeletedTestFindsItsHistory()
    {
        Finding deleted = Assert.Single(Run(Deleted(Old), baselines: new Xp003History().Add(Old, 380)));
        Finding disabled = Assert.Single(Run(Modified(Old, Old.Disabled()), baselines: new Xp003History().Add(Old, 380)));

        Assert.Equal("Test deleted; 0 failures in 380 runs on `main`.", deleted.Message);
        Assert.Equal("Test commented out; 0 failures in 380 runs on `main`.", disabled.Message);
    }

    [Fact]
    public void CasesCombineWithTheirTrials()
    {
        Xp003History history = new();
        for (int i = 1; i <= 5; i++)
            history.Add($"{Xp003History.Key(Old)}#{i}", 380);

        Finding finding = Skipped("flaky", history);

        Assert.Equal("Test skipped as flaky, but 0 failures in 1900 runs of 5 variants on `main`.", finding.Message);
        Evidence verdict = Item(finding, "flakinessVerdict");
        Assert.Equal((380, 1900), (verdict.Data["runs"].WholeNumberValue, verdict.Data["caseRuns"].WholeNumberValue));
        Assert.Equal(new HistoryConfidence(HistoryConfidenceLevel.High, 380), finding.HistoryConfidence);
    }

    [Fact]
    public void AClaimNamingTheTestFromThePrIsCheckedAgainstHistory()
    {
        // §12.2's last variant: the reason no longer says flaky; the PR text does, by short name.
        TestFacts old = Test(ShortName, 10);
        IReadOnlyList<TestChange> changes = Modified(old, Test(ShortName, 10, Skip("waiting on #123")));
        Xp003History history = new Xp003History().Add(old, 380);
        string text = $"Skip {ShortName}, it's flaky";

        Finding description = Assert.Single(Run(changes, Pr(description: text), baselines: history));
        Finding commit = Assert.Single(Run(changes, Pr(null, null, text), baselines: history));
        Finding none = Assert.Single(Run(changes, baselines: history));

        Evidence claim = Item(description, "flakinessClaim");
        Assert.Equal("description", Text(claim, "from"));
        Assert.True(claim.Data["namesTest"].BooleanValue);
        Assert.Equal("commitMessage", Text(Item(commit, "flakinessClaim"), "from"));
        Assert.Equal("Test skipped as flaky, but 0 failures in 380 runs on `main`.", description.Message);
        Assert.Equal(description.Message, commit.Message);
        Assert.Equal("Test skipped: `waiting on #123`; 0 failures in 380 runs on `main`.", none.Message);
        Assert.DoesNotContain(none.Evidence, e => e.Kind is "flakinessClaim" or "flakinessVerdict");
        Assert.All(
            new[] { description, commit },
            f => Assert.Equal((none.Confidence, none.Ceiling, none.HistoryConfidence), (f.Confidence, f.Ceiling, f.HistoryConfidence)));
    }

    [Fact]
    public void TheVerdictNeverChangesALevel()
    {
        Finding diffOnly = Skipped("flaky", null);

        foreach (Xp003History history in new[]
        {
            new Xp003History().Add(Old, 380),
            new Xp003History().Add(Old, 380, flaky: 6),
            new Xp003History().Add(Old, 2000, final: 1),
        })
        {
            Finding finding = Skipped("flaky", history);
            Assert.Equal((diffOnly.Confidence, diffOnly.Ceiling), (finding.Confidence, finding.Ceiling));
        }
    }

    private static TestFacts Old { get; } = Test();

    private static Finding Skipped(string? reason, Xp003History? history) =>
        Assert.Single(Run(Modified(Old, Test(skip: Skip(reason))), baselines: history));
}
