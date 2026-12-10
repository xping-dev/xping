// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using static Xping.Core.Tests.Rules.ExpectationChanged.Xp009;

namespace Xping.Core.Tests.Rules.ExpectationChanged;

/// <summary>Spec 085 §6: changed snapshot files.</summary>
public sealed class SnapshotChangeTests
{
    private const string Verified = "tests/Snapshots/FeeCalculatorTests.Calculate.verified.txt";
    private const string Snap = "tests/__snapshots__/cart.test.js.snap";

    [Fact]
    public void AModifiedSnapshotFires()
    {
        Finding finding = Assert.Single(Run(Snapshot(Verified)));

        Assert.Equal($"Snapshot `{Verified}` changed.", finding.Message);
        Assert.Equal(finding.Message, finding.Evidence[0].Text);
        Assert.Equal(Verified, finding.Evidence[0].Data["path"].TextValue);
        Assert.Equal([new FindingLocation(Verified, LocationSide.Head)], finding.Locations);
        Assert.Equal((DetectionConfidence.High, null), (finding.Confidence, finding.Ceiling));
    }

    [Fact]
    public void AnAddedSnapshotIsSilent() => Assert.Empty(Run(Snapshot(Verified, FileChangeStatus.Added)));

    [Fact]
    public void ADeletedSnapshotIsSilent() => Assert.Empty(Run(Snapshot(Verified, FileChangeStatus.Deleted)));

    [Fact]
    public void AnExactRenameIsSilent() =>
        Assert.Empty(Run(Snapshot(Verified, FileChangeStatus.Renamed, "tests/Snapshots/Old.verified.txt", sameContent: true)));

    [Fact]
    public void ARenameWithChangesFires()
    {
        const string Old = "tests/Snapshots/Old.verified.txt";

        Finding finding = Assert.Single(Run(Snapshot(Verified, FileChangeStatus.Renamed, Old)));

        Assert.Equal($"Snapshot `{Verified}` changed.", finding.Message);
        Assert.Equal($"Snapshot `{Old}` renamed to `{Verified}` and changed.", finding.Evidence[0].Text);
        Assert.Equal(Old, finding.Evidence[0].Data["oldPath"].TextValue);
        Assert.Equal(
            [new FindingLocation(Verified, LocationSide.Head), new FindingLocation(Old, LocationSide.Base, headPath: Verified)],
            finding.Locations);
    }

    [Fact]
    public void ASnapshotIsAFileFinding()
    {
        Finding finding = Assert.Single(Run(Snapshot(Verified)));

        Assert.Equal(Verified, Assert.IsType<FileSubject>(finding.Subject).Path);
        Assert.Equal(FindingIds.ForFile("XP009", Verified, null), finding.Id);
        Assert.Null(finding.Discriminator);
    }

    [Theory]
    [InlineData(Verified, "FeeCalculator")]
    [InlineData("FeeCalculatorTestFixture.Run.verified.txt", "FeeCalculatorTest")]
    [InlineData("FeeCalculatorShould.Charge.snap", "FeeCalculator")]
    [InlineData("a/CartSpecs.verified.json", "Cart")]
    public void TheClassIsGuessedFromAVerifyFileName(string path, string type)
    {
        Finding finding = Assert.Single(Run(Snapshot(path)));

        Evidence item = Assert.Single(finding.Evidence, e => e.Kind == "classUnderTest");
        Assert.Same(finding.Evidence[^1], item);
        Assert.Equal($"Class under test `{type}`, guessed from the file name.", item.Text);
        Assert.Equal(["classUnderTest"], item.Data.Keys);
        Assert.Equal(type, item.Data["classUnderTest"].TextValue);
    }

    [Theory]
    [InlineData(Snap)]
    [InlineData("tests/Tests.verified.txt")]
    [InlineData("tests/Invoices.verified.txt")]
    public void AJestSnapshotHasNoClass(string path) =>
        Assert.Equal(["snapshotChanged"], Assert.Single(Run(Snapshot(path))).Evidence.Select(e => e.Kind));

    [Fact]
    public void ANewJestTestInAnExistingSnapFileIsSilent() =>
        Assert.Empty(Run(Snapshot(Snap, Jest(("a 1", "1")), Jest(("a 1", "1"), ("b 1", "2")))));

    [Fact]
    public void AChangedJestEntryFires()
    {
        Finding finding = Assert.Single(Run(Snapshot(
            Snap,
            Jest(("b 1", "1"), ("a 1", "\nObject {\n  \"x\": \\`y\\`,\n}\n"), ("gone 1", "1")),
            Jest(("b 1", "2"), ("a 1", "\nObject {\n  \"x\": \\`z\\`,\n}\n"), ("new 1", "1")))));

        Evidence item = Assert.Single(finding.Evidence);
        Assert.Equal(["a 1", "b 1"], item.Data["entries"].Items.Select(e => e.TextValue));
        Assert.Equal(2, item.Data["entryCount"].WholeNumberValue);
    }

    [Fact]
    public void AtMostTwentyEntriesAreListed()
    {
        string Many(string value) => Jest([.. Enumerable.Range(0, 25).Select(i => ($"test {i}", value))]);

        Evidence item = Assert.Single(Assert.Single(Run(Snapshot(Snap, Many("1"), Many("2")))).Evidence);

        Assert.Equal((20, 25), (item.Data["entries"].Items.Count, item.Data["entryCount"].WholeNumberValue));
    }

    [Fact]
    public void ARemovedJestEntryIsSilent() =>
        Assert.Empty(Run(Snapshot(Snap, Jest(("a 1", "1"), ("b 1", "2")), Jest(("a 1", "1")))));

    [Fact]
    public void AVitestFileIsReadTheSameWay() =>
        Assert.Empty(Run(Snapshot(
            Snap,
            "// Vitest Snapshot v1, https://vitest.dev/guide/snapshot.html\r\n\r\nexports[`a 1`] = `\r\n1\r\n`;\r\n",
            "// Vitest Snapshot v1, https://vitest.dev/guide/snapshot.html\n\nexports[`a 1`] = `\n1\n`;\n\nexports[`b 1`] = `2`;\n")));

    [Theory]
    [InlineData("{ \"total\": 42 }", "{ \"total\": 40 }")]
    [InlineData("// Jest Snapshot v1\n\nexports[`a 1`] = `1`;\n", "// Jest Snapshot v1\n\nexports[`a 1`] = `1\n")]
    [InlineData("// Jest Snapshot v1\n\nnot an entry\n", "// Jest Snapshot v1\n\nexports[`a 1`] = `1`;\n")]
    [InlineData(null, null)]
    public void AnUnreadableSnapFileFollowsTheStatus(string? before, string? after)
    {
        Finding finding = Assert.Single(Run(Snapshot(Snap, before, after)));

        Assert.False(finding.Evidence[0].Data.ContainsKey("entries"));
        Assert.False(finding.Evidence[0].Data.ContainsKey("entryCount"));
    }

    [Fact]
    public void ARenamedJestFileFiresOnlyForAChangedEntry()
    {
        ChangedFile Renamed(string value) =>
            Snapshot(Snap, FileChangeStatus.Renamed, "tests/__snapshots__/old.test.js.snap", Jest(("a 1", "1")), Jest(("a 1", value), ("b 1", "2")));

        Assert.Empty(Run(Renamed("1")));
        Assert.Single(Run(Renamed("3")));
    }

    [Fact]
    public void ASnapshotMessageIsAlwaysNeutral()
    {
        Finding finding = Assert.Single(Run(Snapshot(Verified)));

        Assert.StartsWith("Snapshot ", finding.Message, StringComparison.Ordinal);
        Assert.False(finding.Evidence[^1].Data.ContainsKey("changed"));
    }

    [Fact]
    public void OnlySnapshotRoleFilesAreRead() =>
        Assert.All(
            Enum.GetValues<FileRole>().Where(r => r != FileRole.Snapshot),
            role => Assert.Empty(Run(Snapshot(Verified) with { Role = role })));

    private static string Jest(params (string Key, string Value)[] entries) =>
        "// Jest Snapshot v1, https://goo.gl/fbAQLP\n" + string.Concat(entries.Select(e => $"\nexports[`{e.Key}`] = `{e.Value}`;\n"));
}
