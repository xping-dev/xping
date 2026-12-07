// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using Xping.Core.Tests.Rules.AssertionRemoved;
using static Xping.Core.Tests.Rules.TimeoutLoosened.Xp002;

namespace Xping.Core.Tests.Rules.TimeoutLoosened;

/// <summary>Spec 029 §6, §8–§9: signals, the finding's shape, locations, evidence and message.</summary>
public sealed class TimeoutFindingTests
{
    [Fact]
    public void OneFindingPerTestWithOneItemPerSignal()
    {
        Finding finding = One([T(20, 250), T(21, 1000, WaitAsync)], [T(21, 5000, WaitAsync)]);

        Assert.Equal(["timeoutChange", "timeoutChange"], Xp001.Kinds(finding));
        Assert.Equal(["removed", "raised"], ChangeKinds(finding));
        Assert.Equal("Timeout of 250 ms removed (and 1 more).", finding.Message);
        Assert.Equal(DetectionConfidence.High, finding.Confidence);
        Assert.Null(finding.Ceiling);
        Assert.Null(finding.Discriminator);
        Assert.All(finding.Evidence, e => Assert.Equal(EvidenceSource.Diff, e.Source));
    }

    [Fact]
    public void SignalsFollowThePriority()
    {
        Finding finding = One(
            [T(20, 100, WaitAsync), T(21, 0, "wait"), T(8, 250, Attr), Unresolved(23, "delayRace", "Task.Delay(Settings.Wait)"), T(24, 250)],
            [T(20, 400, WaitAsync), T(21, 100, "wait"), Infinite(8)]);

        Assert.Equal(["removed", "unbounded", "raised", "raised", "removed"], ChangeKinds(finding));
        Assert.Equal([24L, 8, 21, 20, 23], finding.Evidence.Select(e => e.Data["oldLine"].WholeNumberValue));
        Assert.Equal("Timeout of 250 ms removed (and 4 more).", finding.Message);
    }

    [Fact]
    public void ThePrimaryLocationIsTheNewLimit()
    {
        Finding finding = One([T(20, 250)], [T(22, 2000)]);

        Assert.Equal(
            [
                new FindingLocation(Xp001.Path, LocationSide.Head, T(22, 2000).Span),
                new FindingLocation(Xp001.Path, LocationSide.Head, Test().Span),
                new FindingLocation(Xp001.Path, LocationSide.Base, T(20, 250).Span),
            ],
            finding.Locations);
    }

    [Fact]
    public void ARemovalPointsAtTheTestAndTheOldLimit()
    {
        TestFacts old = Test("Import", 10, T(20, 250));
        TestFacts @new = Test("Import", 12);
        FileFacts file = RuleSamples.File(Xp001.Path, FileChangeStatus.Renamed, old: [old], @new: [@new], oldPath: "tests/Acme.Tests/OldFeeTests.cs");

        Finding finding = Assert.Single(Run([RuleSamples.Paired(TestChangeKind.Moved, file, old, @new)]));

        Assert.Equal(
            [
                new FindingLocation(Xp001.Path, LocationSide.Head, @new.Span),
                new FindingLocation("tests/Acme.Tests/OldFeeTests.cs", LocationSide.Base, T(20, 250).Span, Xp001.Path),
            ],
            finding.Locations);
    }

    [Fact]
    public void TheClassUnderTestIsContextOnly()
    {
        TestFacts old = Test(T(20, 250));
        TestFacts @new = Test(T(20, 2000));
        Finding Of(ClassUnderTestChange? flag) => Assert.Single(Run(Xp001.Modified(old, @new, flag)));

        Finding changed = Of(new ClassUnderTestChange("OrderService", true, ["src/OrderService.cs"]));
        Finding unchanged = Of(new ClassUnderTestChange("OrderService", false, []));
        Finding none = Of(null);

        Assert.Equal("Timeout raised 8× (250 ms → 2000 ms). `OrderService` also changed.", changed.Message);
        Assert.Equal(["timeoutChange", "classUnderTestChanged"], Xp001.Kinds(changed));
        Assert.All([unchanged, none], f =>
        {
            Assert.Equal("Timeout raised 8× (250 ms → 2000 ms).", f.Message);
            Assert.Equal(["timeoutChange"], Xp001.Kinds(f));
            Assert.Equal((changed.Id, changed.Confidence, changed.Ceiling), (f.Id, f.Confidence, f.Ceiling));
        });
    }

    [Fact]
    public void SourceTextIsQuoted()
    {
        const string Text = "WaitAsync(a`b\u0007\nc)";

        Finding finding = One([Unresolved(20, text: Text)], []);

        Assert.Equal("Timeout ``WaitAsync(a`b c)`` removed.", finding.Message);
        Assert.Equal(Text, Change(finding).Data["oldText"].TextValue);
    }

    [Fact]
    public void LongDurationsReadInSeconds()
    {
        Assert.Equal("Timeout raised 2.4× (12.5 s → 30 s).", One([T(20, 12500)], [T(20, 30000)]).Message);
        Assert.Equal("Timeout of 15 s made unbounded.", One([T(8, 15000, Attr)], [Infinite(8)]).Message);

        Evidence change = Change(One([T(20, 12500)], [T(20, 30000)]));
        Assert.Equal("Timeout raised from 12.5 s to 30 s (2.4×).", change.Text);
        Assert.Equal((12500.0, 30000.0, 2.4), (change.Data["oldMs"].NumberValue, change.Data["newMs"].NumberValue, change.Data["ratio"].NumberValue));
    }
}
