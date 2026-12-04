// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Tests.Rules.AssertionRemoved;
using static Xping.Core.Tests.Rules.TimeoutLoosened.Xp002;

namespace Xping.Core.Tests.Rules.TimeoutLoosened;

/// <summary>Spec 029 §5.1–§5.2: comparing values, and limits that may have moved out of sight.</summary>
public sealed class TimeoutValueTests
{
    [Fact]
    public void ARaiseOfTwiceFires()
    {
        Assert.Equal("Timeout raised 2× (250 ms → 500 ms).", One([T(20, 250)], [T(20, 500)]).Message);
        Assert.Empty(Run([T(20, 250)], [T(20, 475)]));
    }

    [Fact]
    public void ARaiseFromZeroFires()
    {
        Finding finding = One([T(20, 0, "wait")], [T(20, 100, "wait")]);

        Assert.Equal("Timeout raised from 0 ms to 100 ms.", finding.Message);
        Evidence change = Change(finding);
        Assert.Equal("Timeout raised from 0 ms to 100 ms.", change.Text);
        Assert.False(change.Data.ContainsKey("ratio"));
        Assert.Equal((0.0, 100.0), (change.Data["oldMs"].NumberValue, change.Data["newMs"].NumberValue));
    }

    [Fact]
    public void ATighterLimitIsSilent() => Assert.Empty(Run([T(20, 2000)], [T(20, 250)]));

    [Fact]
    public void DeclaredToInfiniteIsUnbounded()
    {
        Finding finding = One([T(8, 250, Attr)], [Infinite(8)]);

        Assert.Equal("Timeout of 250 ms made unbounded.", finding.Message);
        Evidence change = Change(finding);
        Assert.Equal("Timeout of 250 ms made unbounded: `Timeout = Timeout.Infinite`.", change.Text);
        Assert.Equal("unbounded", change.Data["change"].TextValue);
        Assert.False(change.Data.ContainsKey("newMs"));
        Assert.False(change.Data.ContainsKey("ratio"));
        Assert.False(change.Data.ContainsKey("newSource"));
        Assert.Equal("Timeout = Timeout.Infinite", change.Data["newText"].TextValue);
    }

    [Fact]
    public void InfiniteToDeclaredIsSilent() => Assert.Empty(Run([Infinite(8)], [T(8, 250, Attr)]));

    [Fact]
    public void UnresolvedIsNeverCompared()
    {
        Assert.Empty(Run([Unresolved(20)], [T(20, 5000, WaitAsync)]));
        Assert.Empty(Run([T(20, 250, WaitAsync)], [Unresolved(20)]));
        Assert.Empty(Run([Unresolved(20)], [Unresolved(20, text: "WaitAsync(Settings.Other)")]));
    }

    [Fact]
    public void ALiteralMovedToAnotherFilesConstantIsSilent() =>
        Assert.Empty(Run([T(20, 250)], [Unresolved(20, Cts, "new CancellationTokenSource(Settings.Timeout)")]));

    [Fact]
    public void ARemovedDeclaredLimitFires()
    {
        Finding finding = One([T(20, 250)], []);

        Assert.Equal("Timeout of 250 ms removed.", finding.Message);
        Assert.Equal((DetectionConfidence.High, (PolicyLevel?)null), (finding.Confidence, finding.Ceiling));
        Evidence change = Change(finding);
        Assert.Equal("Timeout of 250 ms removed: `new CancellationTokenSource(250)`.", change.Text);
        Assert.Equal(["change", "oldLine", "oldMs", "oldText", "source"], change.Data.Keys);
    }

    [Fact]
    public void ARemovedUnresolvedLimitIsMediumWithoutAValue()
    {
        Finding finding = One([Unresolved(20)], []);

        Assert.Equal("Timeout `WaitAsync(Settings.ImportTimeout)` removed.", finding.Message);
        Assert.Equal((DetectionConfidence.Medium, (PolicyLevel?)PolicyLevel.Info), (finding.Confidence, finding.Ceiling));
        Evidence change = Change(finding);
        Assert.Equal("Timeout removed: `WaitAsync(Settings.ImportTimeout)`.", change.Text);
        Assert.False(change.Data.ContainsKey("oldMs"));
    }

    [Fact]
    public void ARemovedInfiniteLimitIsSilent() => Assert.Empty(Run([Infinite(8)], []));

    [Fact]
    public void AnElapsedBoundRaisedUnderTwiceIsSilent() =>
        Assert.Empty(Run([Timer(20, "sw", 250)], [Timer(20, "sw", 400)]));

    [Fact]
    public void ARemovalNextToANewHelperCallIsMediumWithCeilingInfo()
    {
        Finding finding = One(Test(T(20, 250)), Test().WithHelpers("AssertCompletesWithin", "AssertFast", "AssertQuick"));

        Assert.Equal((DetectionConfidence.Medium, (PolicyLevel?)PolicyLevel.Info), (finding.Confidence, finding.Ceiling));
        Assert.Equal(["timeoutChange", "unseenLimit"], Xp001.Kinds(finding));
        Evidence unseen = Xp001.Item(finding, "unseenLimit");
        Assert.Equal("The test now calls `AssertCompletesWithin` and 2 more, which may set the limit.", unseen.Text);
        Assert.Equal(["AssertCompletesWithin", "AssertFast", "AssertQuick"], unseen.Data["helperNames"].Items.Select(i => i.TextValue));
    }

    [Fact]
    public void ARaiseNextToANewHelperCallIsHigh()
    {
        Finding finding = One(Test(T(20, 250)), Test(T(20, 2000)).WithHelpers("AssertCompletesWithin"));

        Assert.Equal((DetectionConfidence.High, (PolicyLevel?)null), (finding.Confidence, finding.Ceiling));
        Assert.Equal(["timeoutChange"], Xp001.Kinds(finding));
    }

    [Fact]
    public void ARepeatedHelperCallInASplitIsNotNew()
    {
        Finding finding = Assert.Single(Run(Xp001.Split(
            Test(T(20, 250)).WithHelpers("AssertCompletesWithin"),
            Test("ImportA", 10).WithHelpers("AssertCompletesWithin"),
            Test("ImportB", 50).WithHelpers("AssertCompletesWithin"))));

        Assert.Equal(DetectionConfidence.High, finding.Confidence);
        Assert.Equal(["removed"], ChangeKinds(finding));
    }
}
