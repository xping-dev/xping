// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Changes;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Tests.Changes;

public sealed class RawDiffTests
{
    private const string Zero = "0000000000000000000000000000000000000000";
    private const string BlobA = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string BlobB = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string BlobC = "cccccccccccccccccccccccccccccccccccccccc";

    private static readonly ClassificationOptions Options = FileClassifierTests.Options();

    private static byte[] Raw(params string[] tokens) => Encoding.UTF8.GetBytes(string.Join('\0', tokens) + "\0");

    private static string Header(string oldMode, string newMode, string oldId, string newId, string status) =>
        $":{oldMode} {newMode} {oldId} {newId} {status}";

    private static ChangePlan Plan(byte[] raw, ClassificationOptions? options = null) =>
        ChangePlanner.Plan(RawDiffParser.Parse(raw), options ?? Options);

    private static ChangedFile Loaded(PlannedFile file, string? oldText = "old", string? newText = "new", string? workingTreeId = null) =>
        ChangePlanner.Complete(
            file,
            file.Status == FileChangeStatus.Added ? null : LoadedSide.WithText(oldText!),
            file.Status == FileChangeStatus.Deleted ? null : LoadedSide.WithText(newText!),
            workingTreeId)!;

    [Fact]
    public void EveryRawStatusMaps()
    {
        ChangePlan plan = Plan(Raw(
            Header("000000", "100644", Zero, BlobA, "A"), "src/Added.cs",
            Header("100644", "100644", BlobA, BlobB, "M"), "src/Modified.cs",
            Header("100644", "000000", BlobA, Zero, "D"), "src/Deleted.cs",
            Header("100644", "100644", BlobA, BlobB, "R087"), "src/Old.cs", "src/Renamed.cs",
            Header("100644", "120000", BlobA, BlobB, "T"), "src/ToLink.cs",
            Header("120000", "100644", BlobA, BlobB, "T"), "src/FromLink.cs",
            Header("100644", "000000", BlobA, Zero, "U"), "src/Conflict.cs"));

        Assert.Equal(
            [("src/Added.cs", FileChangeStatus.Added), ("src/Conflict.cs", FileChangeStatus.Modified),
             ("src/Deleted.cs", FileChangeStatus.Deleted), ("src/FromLink.cs", FileChangeStatus.Added),
             ("src/Modified.cs", FileChangeStatus.Modified), ("src/Renamed.cs", FileChangeStatus.Renamed),
             ("src/ToLink.cs", FileChangeStatus.Deleted)],
            plan.Files.Select(f => (f.Path, f.Status)));

        PlannedFile renamed = plan.Files.Single(f => f.Path == "src/Renamed.cs");
        Assert.Equal("src/Old.cs", renamed.OldPath);
        Assert.Equal((BlobA, BlobB), (renamed.OldBlobId, renamed.NewBlobId));
        Assert.True(plan.Files.Single(f => f.Path == "src/Conflict.cs").NewFromWorkingTree);
        Assert.Null(plan.Files.Single(f => f.Path == "src/Deleted.cs").NewBlobId);
        Assert.Null(plan.Files.Single(f => f.Path == "src/Added.cs").OldBlobId);
        Assert.Empty(plan.UnusablePaths);
    }

    [Fact]
    public void ACopyIsAnAddInTheParser()
    {
        PlannedFile copy = Assert.Single(Plan(Raw(Header("100644", "100644", BlobA, BlobA, "C100"), "src/A.cs", "src/B.cs")).Files);

        Assert.Equal(("src/B.cs", null, FileChangeStatus.Added), (copy.Path, copy.OldPath, copy.Status));
    }

    [Fact]
    public void AModeOnlyChangeIsDropped() =>
        Assert.Empty(Plan(Raw(Header("100644", "100755", BlobA, BlobA, "M"), "build.sh")).Files);

    [Fact]
    public void AnExactRenameIsKept()
    {
        PlannedFile file = Assert.Single(Plan(Raw(Header("100644", "100644", BlobA, BlobA, "R100"), "tests/A.verified.txt", "tests/B.verified.txt")).Files);
        ChangedFile changed = ChangePlanner.Complete(file, LoadedSide.Without(ContentOmitted.NotNeeded), LoadedSide.Without(ContentOmitted.NotNeeded), null)!;

        Assert.Equal(FileChangeStatus.Renamed, changed.File.Status);
        Assert.True(changed.File.SameContent);
        Assert.Equal(FileRole.Snapshot, changed.Role);
    }

    [Fact]
    public void ARenameWithChangesIsNotSameContent()
    {
        PlannedFile file = Assert.Single(Plan(Raw(Header("100644", "100644", BlobA, BlobB, "R090"), "tests/A.cs", "tests/B.cs")).Files);

        Assert.False(Loaded(file).File.SameContent);
    }

    [Fact]
    public void AStatDirtySnapshotIsDropped()
    {
        PlannedFile file = Assert.Single(Plan(Raw(Header("100644", "100644", BlobA, Zero, "M"), "tests/Cart.verified.txt")).Files);
        LoadedSide notNeeded = LoadedSide.Without(ContentOmitted.NotNeeded);

        Assert.Null(ChangePlanner.Complete(file, notNeeded, notNeeded, BlobA));
        Assert.NotNull(ChangePlanner.Complete(file, notNeeded, notNeeded, BlobB));
    }

    [Fact]
    public void AStatDirtyFileWithTheSameTextIsDropped()
    {
        PlannedFile file = Assert.Single(Plan(Raw(Header("100644", "100644", BlobA, Zero, "M"), "tests/CartTests.cs")).Files);

        Assert.Null(ChangePlanner.Complete(file, LoadedSide.WithText("x\n"), LoadedSide.WithText("x\n"), null));
        Assert.NotNull(ChangePlanner.Complete(file, LoadedSide.WithText("x\n"), LoadedSide.WithText("y\n"), null));
    }

    [Fact]
    public void AnExactRenameInTheWorkingTreeIsSameContent()
    {
        PlannedFile file = Assert.Single(Plan(Raw(Header("100644", "100644", BlobA, Zero, "R100"), "tests/A.cs", "tests/B.cs")).Files);

        Assert.True(file.NewFromWorkingTree);
        Assert.True(Loaded(file, "x", "x", BlobA).File.SameContent);
        Assert.False(Loaded(file, "x", "y", BlobB).File.SameContent);
        Assert.False(Loaded(file, "x", "x", null).File.SameContent);
    }

    [Fact]
    public void ABinaryStatDirtyFileIsDroppedByBlobId()
    {
        PlannedFile file = Assert.Single(Plan(Raw(Header("100644", "100644", BlobA, Zero, "M"), "tests/CartTests.cs")).Files);
        LoadedSide binary = LoadedSide.Without(ContentOmitted.Binary);

        Assert.Null(ChangePlanner.Complete(file, binary, binary, BlobA));

        ChangedFile changed = ChangePlanner.Complete(file, binary, binary, BlobB)!;
        Assert.Equal((ContentOmitted.Binary, OmittedSides.Both), (changed.File.Omitted, changed.File.OmittedSides));
    }

    [Fact]
    public void ACrlfCheckoutOfAnUnloadedFileIsNotAChange()
    {
        // hash-object applies autocrlf like git add, so a CRLF checkout of an LF blob hashes to it.
        LoadedSide notNeeded = LoadedSide.Without(ContentOmitted.NotNeeded);
        PlannedFile modified = Assert.Single(Plan(Raw(Header("100644", "100644", BlobA, Zero, "M"), "docs/readme.md"), FileClassifierTests.Options(production: ["src/**"])).Files);
        Assert.Null(ChangePlanner.Complete(modified, notNeeded, notNeeded, BlobA));

        PlannedFile renamed = Assert.Single(Plan(Raw(Header("100644", "100644", BlobA, Zero, "R100"), "docs/a.md", "docs/b.md")).Files);
        ChangedFile moved = ChangePlanner.Complete(renamed, notNeeded, notNeeded, BlobA)!;
        Assert.True(moved.File.SameContent);
    }

    [Fact]
    public void AStatDirtyTooLargeFileIsDropped()
    {
        PlannedFile file = Assert.Single(Plan(Raw(Header("100644", "100644", BlobA, Zero, "M"), "src/Generated.cs")).Files);
        LoadedSide large = LoadedSide.Without(ContentOmitted.TooLarge);

        Assert.Null(ChangePlanner.Complete(file, large, large, BlobA));
        Assert.Null(ChangePlanner.Complete(file, LoadedSide.WithText("x"), large, BlobA));
    }

    [Fact]
    public void SymlinksAndGitlinksAreDropped() =>
        Assert.Empty(Plan(Raw(
            Header("120000", "120000", BlobA, BlobB, "M"), "tests/link.cs",
            Header("120000", "120000", BlobA, BlobB, "R090"), "tests/l1.cs", "tests/l2.cs",
            Header("160000", "160000", BlobA, BlobB, "M"), "vendor/lib",
            Header("000000", "160000", Zero, BlobB, "A"), "vendor/other")).Files);

    [Fact]
    public void ASymlinkAddOrDeleteIsDropped() =>
        Assert.Empty(Plan(Raw(
            Header("000000", "120000", Zero, BlobA, "A"), "tests/new.cs",
            Header("120000", "000000", BlobA, Zero, "D"), "tests/gone.cs")).Files);

    [Fact]
    public void ARenameAcrossLanguagesIsSplit()
    {
        ChangePlan plan = Plan(Raw(Header("100644", "100644", BlobA, BlobB, "R095"), "tests/CartTests.cs", "tests/CartTests.txt"));

        Assert.Equal(
            [("tests/CartTests.cs", FileChangeStatus.Deleted, "csharp", FileRole.Test, BlobA, (string?)null),
             ("tests/CartTests.txt", FileChangeStatus.Added, "other", FileRole.Production, null, BlobB)],
            plan.Files.Select(f => (f.Path, f.Status, f.Language, f.Role, f.OldBlobId, f.NewBlobId)));
    }

    [Fact]
    public void AnUnusablePathIsXPD022()
    {
        byte[] raw =
        [
            .. Raw(Header("000000", "100644", Zero, BlobA, "A"), "src\\Win.cs",
                Header("100644", "100644", BlobA, BlobB, "M"), "src/../Up.cs",
                Header("000000", "100644", Zero, BlobA, "A")),
            .. "src/bad"u8, 0xFF, .. ".cs"u8, 0x00,
            .. Raw(Header("000000", "100644", Zero, BlobA, "A"), "src/Good.cs"),
        ];

        ChangePlan plan = Plan(raw);

        Assert.Equal("src/Good.cs", Assert.Single(plan.Files).Path);
        Assert.Equal(["src\\\\Win.cs", "src/../Up.cs", "src/bad\\xFF.cs"], plan.UnusablePaths);

        Diagnostic diagnostic = ChangePlanner.SkippedDiagnostic(plan.UnusablePaths, [])!;
        Assert.Equal(DiagnosticCodes.ChangedFilesSkipped, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal("3 changed files can't be a repo path and were dropped: src\\\\Win.cs, src/../Up.cs, src/bad\\xFF.cs.", diagnostic.Message);
        Assert.Null(ChangePlanner.SkippedDiagnostic([], []));
    }

    [Fact]
    public void AnUnusablePathCantReorderOrBreakTheMessage()
    {
        // Built from code points so the source file itself holds no invisible characters.
        const char rightToLeftOverride = (char)0x202E;
        const char leftToRightIsolate = (char)0x2066;
        const char popDirectionalIsolate = (char)0x2069;
        const char lineSeparator = (char)0x2028;
        const char paragraphSeparator = (char)0x2029;
        string languageTag = char.ConvertFromUtf32(0xE0001);

        ChangePlan plan = Plan(Raw(
            Header("000000", "100644", Zero, BlobA, "A"), $"src\\a{rightToLeftOverride}b.cs",
            Header("000000", "100644", Zero, BlobA, "A"), $"src\\c{leftToRightIsolate}d{popDirectionalIsolate}.cs",
            Header("000000", "100644", Zero, BlobA, "A"), $"src\\e{lineSeparator}f{paragraphSeparator}.cs",
            Header("000000", "100644", Zero, BlobA, "A"), $"src\\g{languageTag}.cs"));

        Assert.Equal(
            ["src\\\\a\\u202Eb.cs", "src\\\\c\\u2066d\\u2069.cs", "src\\\\e\\u2028f\\u2029.cs", "src\\\\g\\U000E0001.cs"],
            plan.UnusablePaths);
    }

    [Fact]
    public void XPD022NamesAtMostFivePathsPerReason()
    {
        string[] unusable = [.. Enumerable.Range(1, 7).Select(i => $"bad{i}")];
        Diagnostic diagnostic = ChangePlanner.SkippedDiagnostic(unusable, ["src/A.cs"])!;

        Assert.Equal(
            "7 changed files can't be a repo path and were dropped: bad1, bad2, bad3, bad4, bad5, …; "
            + "1 changed file of production code was past the file cap, so their classes under test are unknown: src/A.cs.",
            diagnostic.Message);
    }

    [Fact]
    public void ARenameToAnUnusablePathKeepsTheDeletion()
    {
        ChangePlan plan = Plan(Raw(Header("100644", "100644", BlobA, BlobB, "R100"), "tests/CartTests.cs", "tests/../CartTests.cs"));

        PlannedFile file = Assert.Single(plan.Files);
        Assert.Equal(("tests/CartTests.cs", FileChangeStatus.Deleted, FileRole.Test), (file.Path, file.Status, file.Role));
        Assert.Equal(["tests/../CartTests.cs"], plan.UnusablePaths);

        PlannedFile added = Assert.Single(Plan(Raw(Header("100644", "100644", BlobA, BlobB, "R100"), "a//b.cs", "src/B.cs")).Files);
        Assert.Equal(("src/B.cs", FileChangeStatus.Added), (added.Path, added.Status));
    }

    [Fact]
    public void TheRoleOfAMovedFileIsTheStricterSide()
    {
        ChangePlan plan = Plan(Raw(
            Header("100644", "100644", BlobA, BlobB, "R090"), "tests/CartTests.cs", "src/Cart.cs",
            Header("100644", "100644", BlobA, BlobB, "R090"), ".github/workflows/ci.yml", "ci/build.yml"));

        Assert.Equal(
            [("ci/build.yml", FileRole.Pipeline, "other"), ("src/Cart.cs", FileRole.Test, "csharp")],
            plan.Files.Select(f => (f.Path, f.Role, f.Language)));
    }

    [Fact]
    public void ATestGlobFileRenamedIntoASnapshotPathStaysATest()
    {
        ClassificationOptions options = FileClassifierTests.Options(tests: ["qa/**"]);

        PlannedFile file = Assert.Single(Plan(Raw(Header("100644", "100644", BlobA, BlobB, "R090"), "qa/CartChecks.cs", "qa/CartChecks.verified.cs"), options).Files);

        Assert.Equal(FileRole.Test, file.Role);
    }

    [Fact]
    public void AVerifiedCsFileIsASnapshot()
    {
        PlannedFile file = Assert.Single(Plan(Raw(Header("100644", "100644", BlobA, BlobB, "M"), "tests/Snapshots/Foo.verified.cs")).Files);

        Assert.Equal((FileRole.Snapshot, "csharp"), (file.Role, file.Language));
    }

    [Fact]
    public void OneReasonPerFileWithBinaryWinning()
    {
        PlannedFile file = Assert.Single(Plan(Raw(Header("100644", "100644", BlobA, BlobB, "M"), "tests/CartTests.cs")).Files);

        SourceFilePair binaryAndLarge = ChangePlanner.Complete(file, LoadedSide.Without(ContentOmitted.TooLarge), LoadedSide.Without(ContentOmitted.Binary), null)!.File;
        Assert.Equal((ContentOmitted.Binary, OmittedSides.Both), (binaryAndLarge.Omitted, binaryAndLarge.OmittedSides));

        SourceFilePair headLarge = ChangePlanner.Complete(file, LoadedSide.WithText("old"), LoadedSide.Without(ContentOmitted.TooLarge), null)!.File;
        Assert.Equal((ContentOmitted.TooLarge, OmittedSides.New), (headLarge.Omitted, headLarge.OmittedSides));
        Assert.Equal(("old", (string?)null), (headLarge.OldText, headLarge.NewText));

        SourceFilePair texts = ChangePlanner.Complete(file, LoadedSide.WithText("old"), LoadedSide.WithText("new"), null)!.File;
        Assert.Equal(("old", "new", (ContentOmitted?)null, false), (texts.OldText, texts.NewText, texts.Omitted, texts.SameContent));
    }

    [Fact]
    public void RawOutputThatIsNotADiffIsRefused()
    {
        Assert.Throws<FormatException>(() => RawDiffParser.Parse("not a diff\0"u8));
        Assert.Throws<FormatException>(() => RawDiffParser.Parse(Raw(Header("100644", "100644", BlobA, BlobC, "R100"), "only-one")));
        Assert.Empty(RawDiffParser.Parse([]));
    }

    [Fact]
    public void OnlyUntrackedTestsAreAddedAndNeverAsRenames()
    {
        ChangePlan tracked = Plan(Raw(Header("100644", "000000", BlobA, Zero, "D"), "tests/OldTests.cs"));
        RawPath[] untracked =
        [
            RawPath.FromText("tests/NewTests.cs"),
            RawPath.FromText("src/Scratch.cs"),
            RawPath.FromText("notes.txt"),
            RawPath.FromBytes([.. "tests/Bad"u8, 0xFF, .. "Tests.cs"u8]),
            RawPath.FromText("tests/../EscapeTests.cs"),
        ];

        ChangePlan plan = ChangePlanner.AddUntracked(tracked, untracked, Options, Zero.Length);

        Assert.Equal(
            [("tests/NewTests.cs", FileChangeStatus.Added), ("tests/OldTests.cs", FileChangeStatus.Deleted)],
            plan.Files.Select(f => (f.Path, f.Status)));
        PlannedFile added = plan.Files[0];
        Assert.Equal((FileRole.Test, (string?)null, Zero), (added.Role, added.OldBlobId, added.NewBlobId));
        Assert.True(added.NewFromWorkingTree);
        Assert.Empty(plan.UnusablePaths);
    }

    [Fact]
    public void AnUntrackedTestAtADeletedPathIsModified()
    {
        ChangePlan tracked = Plan(Raw(Header("100644", "000000", BlobA, Zero, "D"), "tests/ATests.cs"));

        PlannedFile file = Assert.Single(ChangePlanner.AddUntracked(tracked, [RawPath.FromText("tests/ATests.cs")], Options, Zero.Length).Files);

        Assert.Equal((FileChangeStatus.Modified, BlobA, Zero), (file.Status, file.OldBlobId, file.NewBlobId));
    }

    [Fact]
    public void AHeadReadAsAbsentLeavesTheBaseSide()
    {
        ChangePlan plan = Plan(Raw(
            Header("100644", "100644", BlobA, Zero, "M"), "tests/ATests.cs",
            Header("100644", "100644", BlobA, Zero, "R090"), "tests/OldTests.cs", "tests/NewTests.cs",
            Header("000000", "100644", Zero, Zero, "A"), "tests/AddedTests.cs"));

        PlannedFile modified = ChangePlanner.WithoutHead(plan.Files.Single(f => f.Path == "tests/ATests.cs"))!;
        PlannedFile renamed = ChangePlanner.WithoutHead(plan.Files.Single(f => f.Path == "tests/NewTests.cs"))!;

        Assert.Equal((FileChangeStatus.Deleted, (string?)null), (modified.Status, modified.NewBlobId));
        Assert.Equal(("tests/OldTests.cs", (string?)null, FileChangeStatus.Deleted), (renamed.Path, renamed.OldPath, renamed.Status));
        Assert.Null(ChangePlanner.WithoutHead(plan.Files.Single(f => f.Path == "tests/AddedTests.cs")));
    }
}
