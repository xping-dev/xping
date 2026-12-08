// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using Xping.Core.Tests.Rules.AssertionRemoved;
using static Xping.Core.Tests.Rules.TimeoutLoosened.Xp002;

namespace Xping.Core.Tests.Rules.TimeoutLoosened;

/// <summary>Spec 029 §4–§5: groups and pairing.</summary>
public sealed class TimeoutPairingTests
{
    [Fact]
    public void AnUnchangedTestIsNotCompared()
    {
        TestFacts old = Test(T(20, 250));
        TestFacts @new = Test(T(20, 2000));
        FileFacts file = RuleSamples.File(Xp001.Path, old: [old], @new: [@new]);

        Assert.Empty(Run([RuleSamples.Paired(TestChangeKind.Unchanged, file, old, @new)]));
    }

    [Fact]
    public void ADisabledVersionSkipsTheGroup() =>
        Assert.Empty(Run(Test(T(20, 250)), Test(T(20, 2000)) with { Disabled = new DisabledFact() }));

    [Fact]
    public void ASkippedTestIsStillCompared()
    {
        TestFacts skipped = Test(T(20, 2000)) with { Skip = new SkipFact { Span = new Span { Line = 9, Column = 5, EndLine = 9, EndColumn = 30 } } };

        Assert.Equal(["raised"], ChangeKinds(One(Test(T(20, 250)), skipped)));
    }

    [Fact]
    public void ASplitThatRepeatsTheLimitInEachPieceIsSilent() =>
        Assert.Empty(Run(Xp001.Split(Test(T(20, 250)), Test("ImportA", 10, T(12, 250)), Test("ImportB", 50, T(52, 250)))));

    [Fact]
    public void ASplitPieceThatRaisesTheLimitFiresWhileAnotherKeepsIt()
    {
        Finding finding = Assert.Single(Run(Xp001.Split(Test(T(20, 250)), Test("ImportA", 10, T(12, 250)), Test("ImportB", 50, T(52, 2000)))));

        Assert.Equal("Timeout raised 8× (250 ms → 2000 ms).", finding.Message);
        Assert.Equal(52, finding.PrimaryLocation!.Span!.Line);
    }

    [Fact]
    public void ALimitKeptInOnePieceIsNotRemoved() =>
        Assert.Empty(Run(Xp001.Split(Test(T(20, 250)), Test("ImportA", 10, T(12, 250)), Test("ImportB", 50))));

    [Fact]
    public void AMergeThatKeepsOneOfTwoEqualLimitsIsSilent() =>
        Assert.Empty(Run(Xp001.Merge(Test("Import", 100, T(102, 250)), Test("ImportA", 10, T(12, 250)), Test("ImportB", 50, T(52, 250)))));

    [Fact]
    public void TheSameRaiseInTwoPiecesIsOneSignal()
    {
        Finding finding = Assert.Single(Run(Xp001.Split(Test(T(20, 250)), Test("ImportA", 10, T(12, 2000)), Test("ImportB", 50, T(52, 2000)))));

        Assert.Equal("Timeout raised 8× (250 ms → 2000 ms).", finding.Message);
        Assert.Equal(["raised"], ChangeKinds(finding));
    }

    [Fact]
    public void ElapsedLimitsPairBySubjectFirst()
    {
        Finding finding = One([Timer(20, "sw", 500), Timer(21, "total", 1000)], [Timer(20, "total", 1000), Timer(21, "sw", 1000)]);

        Evidence change = Change(finding);
        Assert.Equal(("sw", 2.0), (change.Data["subject"].TextValue, change.Data["ratio"].NumberValue));
    }

    [Fact]
    public void AnUnchangedLimitPairsWithItself()
    {
        Finding finding = One([T(20, 250), T(21, 1000, WaitAsync)], [T(20, 1000, WaitAsync)]);

        Assert.Equal(["removed"], ChangeKinds(finding));
        Assert.Equal("Timeout of 250 ms removed.", finding.Message);
    }

    [Fact]
    public void ALimitMovedToAnotherSourceIsCompared()
    {
        Finding finding = One([T(20, 250)], [T(8, 2000, Attr)]);

        Evidence change = Change(finding);
        Assert.Equal(("cancellationToken", "frameworkAttribute"), (change.Data["source"].TextValue, change.Data["newSource"].TextValue));
        Assert.Equal("Timeout raised from 250 ms to 2000 ms (8×) (`new CancellationTokenSource(250)` → `Timeout = 2000`).", change.Text);
    }

    [Fact]
    public void AnUnrelatedUnresolvedLimitDoesNotHideARemoval() =>
        Assert.Equal(["removed"], ChangeKinds(One([T(20, 250)], [Unresolved(20, text: "WaitAsync(cancel)")])));

    [Fact]
    public void AnUnresolvedLimitOfTheSameSourceDoesNotHideARaise() =>
        Assert.Equal(
            "Timeout raised 8× (250 ms → 2000 ms).",
            One([T(20, 250)], [Unresolved(20, Cts, "new CancellationTokenSource(Settings.Timeout)"), T(21, 2000)]).Message);

    [Fact]
    public void ElapsedBoundsOnDifferentTimersNeverPair()
    {
        Finding finding = One([Timer(20, "sw", 500), Timer(21, "total", 1000)], [Timer(20, "total", 1000), Timer(21, "lap", 5000)]);

        Assert.Equal(["removed"], ChangeKinds(finding));
        Assert.Equal("sw", Change(finding).Data["subject"].TextValue);
    }

    [Fact]
    public void ARenamedStopwatchIsCompared() =>
        Assert.Equal(["raised"], ChangeKinds(One([Timer(20, "sw", 500)], [Timer(20, "stopwatch", 2000)])));

    [Fact]
    public void HelperCallSitesPairByValue()
    {
        const string Helper = "RunWithin(limit)";

        Finding finding = One([T(30, 100, text: Helper), T(30, 200, text: Helper)], [T(30, 200, text: Helper), T(30, 300, text: Helper)]);

        Assert.Equal(3.0, Change(finding).Data["ratio"].NumberValue);
        Assert.Empty(Run([T(30, 100, text: Helper), T(30, 200, text: Helper)], [T(30, 200, text: Helper), T(30, 100, text: Helper)]));
    }

    [Fact]
    public void ALimitKeptByOnePieceIsNotPairedInAnother() =>
        Assert.Empty(Run(Xp001.Split(Test(T(20, 250)), Test("ImportA", 10, T(12, 250)), Test("ImportB", 50, T(52, 5000, WaitAsync)))));

    [Fact]
    public void AMergedSignalReportsItsHighestPriorityPart()
    {
        Finding finding = Assert.Single(Run(Xp001.Split(Test(T(20, 250)), Test("ImportA", 10, T(12, 1000)), Test("ImportB", 50, T(52, 2500)))));

        Assert.Equal("Timeout raised 10× (250 ms → 2500 ms).", finding.Message);
        Assert.Equal(52, finding.PrimaryLocation!.Span!.Line);
        Assert.Equal(20, Change(finding).Data["oldLine"].WholeNumberValue);
    }

    [Fact]
    public void LongAndShortDurationsShareOneUnit()
    {
        Assert.Equal("Timeout raised 2× (5 s → 10 s).", One([T(20, 5000)], [T(20, 10000)]).Message);
        Assert.Equal("Timeout raised 60× (500 ms → 30000 ms).", One([T(20, 500)], [T(20, 30000)]).Message);
    }

    [Fact]
    public void TwoEqualLimitsInOneTestAreTwoSignals()
    {
        Finding finding = One([T(20, 1000, WaitAsync), T(21, 1000, WaitAsync)], [T(20, 5000, WaitAsync), T(21, 5000, WaitAsync)]);

        Assert.Equal(["raised", "raised"], ChangeKinds(finding));
        Assert.Equal("Timeout raised 5× (1000 ms → 5000 ms) (and 1 more).", finding.Message);
    }

    [Fact]
    public void AMergeRemovingTwoEqualLimitsIsOneSignal()
    {
        Finding finding = Assert.Single(Run(Xp001.Merge(Test("Import", 100), Test("ImportA", 10, T(12, 250)), Test("ImportB", 50, T(52, 250)))));

        Assert.Equal(["removed"], ChangeKinds(finding));
        Assert.Equal("Timeout of 250 ms removed.", finding.Message);
    }

    [Fact]
    public void AnOldInfiniteLimitDoesNotTakeANewLimit()
    {
        Finding finding = One([Infinite(8), T(20, 250)], [T(20, 2000, WaitAsync)]);

        Assert.Equal(["raised"], ChangeKinds(finding));
        Assert.Equal(20, Change(finding).Data["oldLine"].WholeNumberValue);
    }

    [Fact]
    public void AnAddedLimitIsSilent() => Assert.Empty(Run([], [T(20, 250)]));

    [Fact]
    public void PairingDoesNotDependOnInputOrder()
    {
        TimeoutFact[] old = [T(20, 250), T(21, 1000, WaitAsync), Timer(22, "sw", 100)];
        TimeoutFact[] @new = [T(20, 2000), Timer(22, "sw", 500)];

        Finding forward = One(old, @new);
        Finding backward = One([.. old.Reverse()], [.. @new.Reverse()]);

        Assert.Equal(forward.Message, backward.Message);
        Assert.Equal(forward.Locations, backward.Locations);
        Assert.Equal(forward.Evidence.Select(e => e.Text), backward.Evidence.Select(e => e.Text));
    }
}
