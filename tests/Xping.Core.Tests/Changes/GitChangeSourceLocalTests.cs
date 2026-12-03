// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Changes;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Git;
using Xping.Core.Rules.Inputs;
using Xping.Testing;

namespace Xping.Core.Tests.Changes;

// WorkingTree mode (Spec 011 §4.1 rule 5, §5's WorkingTree extras).
public sealed class GitChangeSourceLocalTests
{
    private static readonly GitChangeSource Source = new(new GitRunner());

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ChangeRequest Local(TempGitRepo repo, string? explicitBase = null, bool allowFetch = false) =>
        new(repo.Root, ChangeMode.WorkingTree, explicitBase, null, null, null, null, null, false, false, allowFetch);

    private static ChangeSet Load(ChangeRequest request, ClassificationOptions? options = null)
    {
        ChangeRange range = Source.Resolve(request, Token) ?? throw new InvalidOperationException("No range.");
        return Source.Load(request, range, options ?? FileClassifierTests.Options(), Token);
    }

    private static ChangedFile File(ChangeSet set, string path) => Assert.Single(set.Files, f => f.File.Path == path);

    private static string TestClass(string name, string extra = "") =>
        $"namespace Acme.Tests;\n\npublic class {name}\n{{\n    // {name}\n{extra}}}\n";

    // A clone of origin's main on branch feature, with origin/HEAD set as `git clone` sets it.
    private static TempGitRepo LocalClone(TempGitRepo origin)
    {
        TempGitRepo clone = TempGitRepo.EmptyCloneOf(origin);
        clone.Run("fetch", "-q", "origin", "+refs/heads/*:refs/remotes/origin/*");
        clone.Run("remote", "set-head", "origin", "main");
        clone.Run("checkout", "-q", "-b", "feature", "origin/main");
        return clone;
    }

    private static byte[] Index(TempGitRepo repo) => System.IO.File.ReadAllBytes(Path.Combine(repo.Root, ".git", "index"));

    // Changes the file's stat data, not its content: git can't tell it from an edit without a refresh.
    private static void Touch(TempGitRepo repo, string path) =>
        System.IO.File.SetLastWriteTimeUtc(Path.Combine(repo.Root, path), new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));

    [Fact]
    public void LocalModeSeesStagedUnstagedAndCommittedChanges()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        string @base = origin.Commit(
            "base",
            ("tests/CommittedTests.cs", TestClass("CommittedTests")),
            ("tests/StagedTests.cs", TestClass("StagedTests")),
            ("tests/UnstagedTests.cs", TestClass("UnstagedTests")),
            ("src/Cart.cs", "class Cart {}\n"));
        using TempGitRepo clone = LocalClone(origin);
        string head = clone.Commit("committed", ("tests/CommittedTests.cs", TestClass("CommittedTests", "    // committed\n")));
        clone.Write("tests/StagedTests.cs", TestClass("StagedTests", "    // staged\n"));
        clone.Run("add", "tests/StagedTests.cs");
        clone.Write("tests/UnstagedTests.cs", TestClass("UnstagedTests", "    // unstaged\n"));
        clone.Write("src/Cart.cs", "class Cart { }\n");

        ChangeSet set = Load(Local(clone));

        Assert.Equal(ChangeMode.WorkingTree, set.Range.Mode);
        Assert.Equal(BaseSource.OriginDefault, set.Range.Source);
        Assert.Equal("origin/main", set.Range.BaseRef);
        Assert.Equal((@base, @base, head), (set.Range.BaseSha, set.Range.MergeBaseSha, set.Range.HeadSha));
        Assert.Equal(
            ["src/Cart.cs", "tests/CommittedTests.cs", "tests/StagedTests.cs", "tests/UnstagedTests.cs"],
            set.Files.Select(f => f.File.Path));
        Assert.All(set.Files, f => Assert.Equal(FileChangeStatus.Modified, f.File.Status));
        Assert.Contains("// committed", File(set, "tests/CommittedTests.cs").File.NewText, StringComparison.Ordinal);
        Assert.Contains("// staged", File(set, "tests/StagedTests.cs").File.NewText, StringComparison.Ordinal);
        Assert.Contains("// unstaged", File(set, "tests/UnstagedTests.cs").File.NewText, StringComparison.Ordinal);
        Assert.Equal(TestClass("UnstagedTests"), File(set, "tests/UnstagedTests.cs").File.OldText);
        Assert.Equal("class Cart { }\n", File(set, "src/Cart.cs").File.NewText);
        Assert.True(set.HasUncommitted);
    }

    [Fact]
    public void OnlyCommittedChangesAreNotUncommitted()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        origin.Commit("base", ("tests/ATests.cs", TestClass("ATests")));
        using TempGitRepo clone = LocalClone(origin);
        clone.Commit("change", ("tests/ATests.cs", TestClass("ATests", "    // x\n")));

        ChangeSet set = Load(Local(clone));

        Assert.Single(set.Files);
        Assert.False(set.HasUncommitted);
    }

    [Fact]
    public void LocalModeHasOnlyCommittedMessages()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        origin.Commit("base", ("tests/ATests.cs", TestClass("ATests")));
        using TempGitRepo clone = LocalClone(origin);
        clone.Commit("first", ("tests/ATests.cs", TestClass("ATests", "    // 1\n")));
        clone.Commit("second", ("tests/ATests.cs", TestClass("ATests", "    // 2\n")));
        clone.Write("tests/ATests.cs", TestClass("ATests", "    // 3\n"));

        ChangeSet set = Load(Local(clone));

        Assert.Equal(["first", "second"], set.Commits.Select(c => c.Message));
        Assert.True(set.CommitsComplete);
        Assert.Contains("// 3", Assert.Single(set.Files).File.NewText, StringComparison.Ordinal);
    }

    [Fact]
    public void UntrackedTestFilesCountAndOthersDont()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        origin.Commit("base", ("src/Cart.cs", "class Cart {}\n"));
        using TempGitRepo clone = LocalClone(origin);
        clone.Write("tests/NewTests.cs", TestClass("NewTests"));
        clone.Write("qa/Checks.py", "def test_x(): pass\n");
        clone.Write("src/Scratch.cs", "class Scratch {}\n");
        clone.Write("notes.txt", "todo\n");

        ChangeSet set = Load(Local(clone), FileClassifierTests.Options(tests: ["qa/**"]));

        Assert.Equal(["qa/Checks.py", "tests/NewTests.cs"], set.Files.Select(f => f.File.Path));
        ChangedFile added = File(set, "tests/NewTests.cs");
        Assert.Equal((FileChangeStatus.Added, FileRole.Test), (added.File.Status, added.Role));
        Assert.Null(added.File.OldText);
        Assert.Equal(TestClass("NewTests"), added.File.NewText);
        Assert.False(added.File.SameContent);

        // A glob test in a language no analyzer reads is a test with no text (§7.1).
        Assert.Equal((ContentOmitted?)ContentOmitted.NotNeeded, File(set, "qa/Checks.py").File.Omitted);
        Assert.True(set.HasUncommitted);
    }

    [Fact]
    public void AnUntrackedTestIsNeverARename()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        origin.Commit("base", ("tests/OldTests.cs", TestClass("OldTests")));
        using TempGitRepo clone = LocalClone(origin);
        System.IO.File.Move(Path.Combine(clone.Root, "tests/OldTests.cs"), Path.Combine(clone.Root, "tests/NewTests.cs"));

        ChangeSet set = Load(Local(clone));

        Assert.Equal(
            [("tests/NewTests.cs", FileChangeStatus.Added), ("tests/OldTests.cs", FileChangeStatus.Deleted)],
            set.Files.Select(f => (f.File.Path, f.File.Status)));
    }

    [Fact]
    public void AnUntrackedTestAtAnUnstagedPathIsModified()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        origin.Commit("base", ("tests/ATests.cs", TestClass("ATests")));
        using TempGitRepo clone = LocalClone(origin);
        clone.Run("rm", "-q", "--cached", "tests/ATests.cs");
        clone.Write("tests/ATests.cs", TestClass("ATests", "    // x\n"));

        ChangedFile file = Assert.Single(Load(Local(clone)).Files);

        Assert.Equal(FileChangeStatus.Modified, file.File.Status);
        Assert.Equal(TestClass("ATests"), file.File.OldText);
        Assert.Contains("// x", file.File.NewText, StringComparison.Ordinal);
    }

    [Fact]
    public void IgnoredFilesNeverCount()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        origin.Commit("base", (".gitignore", "tests/Generated/\n"));
        using TempGitRepo clone = LocalClone(origin);
        clone.Write("tests/Generated/GenTests.cs", TestClass("GenTests"));

        ChangeSet set = Load(Local(clone));

        Assert.Empty(set.Files);
        Assert.False(set.HasUncommitted);
    }

    [Fact]
    public void NoOriginHeadIsXPD024WithAHint()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        origin.Commit("base", ("a.txt", "1\n"));
        using TempGitRepo clone = LocalClone(origin);
        clone.Run("remote", "set-head", "origin", "--delete");

        ChangeSetException error = Assert.Throws<ChangeSetException>(() => Source.Resolve(Local(clone), Token));

        Assert.Equal(DiagnosticCodes.DiffBaseNotFound, error.Diagnostic.Code);
        Assert.Contains("git remote set-head origin --auto", error.Message, StringComparison.Ordinal);
        Assert.Contains("--base", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnExplicitBaseWinsOverOriginHead()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        origin.Commit("base", ("tests/ATests.cs", TestClass("ATests")));
        using TempGitRepo clone = LocalClone(origin);
        string first = clone.Commit("first", ("tests/ATests.cs", TestClass("ATests", "    // 1\n")));
        clone.Write("tests/ATests.cs", TestClass("ATests", "    // 2\n"));

        ChangeSet set = Load(Local(clone, explicitBase: first));

        Assert.Equal(BaseSource.Explicit, set.Range.Source);
        Assert.Equal(first, set.Range.MergeBaseSha);
        Assert.Equal(TestClass("ATests", "    // 1\n"), Assert.Single(set.Files).File.OldText);
    }

    [Fact]
    public void LocalModeNeverFetches()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        string root = origin.Commit("root", ("a.txt", "1\n"));
        origin.Commit("main", ("a.txt", "2\n"));
        origin.Run("checkout", "-q", "-b", "feature", root);
        string feature = origin.Commit("feature", ("b.txt", "b\n"));
        using TempGitRepo clone = TempGitRepo.ShallowCloneOf(origin, feature, depth: 1);
        clone.Run("fetch", "-q", "--depth=1", "origin", "+refs/heads/main:refs/remotes/origin/main");
        clone.Run("symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/main");

        // Even when the caller allows fetching, WorkingTree mode never does (Q21).
        ChangeSetException error = Assert.Throws<ChangeSetException>(() => Source.Resolve(Local(clone, allowFetch: true), Token));

        Assert.Equal(DiagnosticCodes.DiffBaseNotFound, error.Diagnostic.Code);
        Assert.Contains("never fetches", error.Message, StringComparison.Ordinal);
        Assert.True(clone.IsShallow());
    }

    [Fact]
    public void AStatDirtyFileIsDroppedAndTheIndexIsNotWritten()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        origin.Commit(
            "base",
            ("tests/ATests.cs", TestClass("ATests")),
            ("docs/readme.md", "read me\n"),
            ("tests/Snapshots/A.verified.txt", "snapshot\n"));
        using TempGitRepo clone = LocalClone(origin);
        clone.WriteBytes("tests/BinTests.cs", [.. "class BinTests {}\n"u8, 0x00]);
        clone.Commit("binary");
        foreach (string path in new[] { "tests/ATests.cs", "docs/readme.md", "tests/Snapshots/A.verified.txt", "tests/BinTests.cs" })
            Touch(clone, path);
        byte[] index = Index(clone);

        ChangeSet set = Load(Local(clone));

        // The binary file is the committed change only: its disk copy is the committed blob.
        ChangedFile binary = Assert.Single(set.Files);
        Assert.Equal("tests/BinTests.cs", binary.File.Path);
        Assert.Equal(FileChangeStatus.Added, binary.File.Status);
        Assert.False(set.HasUncommitted);
        Assert.Equal(index, Index(clone));
    }

    [Fact]
    public void AStatDirtyBinaryFileIsDroppedByBlobId()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        origin.WriteBytes("tests/BinTests.cs", [.. "class BinTests {}\n"u8, 0x00]);
        origin.Commit("base");
        using TempGitRepo clone = LocalClone(origin);
        Touch(clone, "tests/BinTests.cs");

        Assert.Empty(Load(Local(clone)).Files);
    }

    [Fact]
    public void ACrlfCheckoutOfAnUnloadedFileIsNotAChange()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        origin.Commit("base", ("docs/readme.md", "one\ntwo\n"), ("tests/Snapshots/A.verified.txt", "snap\n"));
        using TempGitRepo clone = LocalClone(origin);
        clone.Run("config", "core.autocrlf", "true");
        clone.Write("docs/readme.md", "one\r\ntwo\r\n");
        clone.Write("tests/Snapshots/A.verified.txt", "snap\r\n");

        // Neither file's text is loaded (§7.1), so only hash-object's filtered id can tell.
        Assert.Empty(Load(Local(clone)).Files);
    }

    [Fact]
    public void AnExactRenameInTheWorkingTreeIsSameContent()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        origin.Commit("base", ("tests/Snapshots/A.verified.txt", "snap\n"), ("tests/ATests.cs", TestClass("ATests")));
        using TempGitRepo clone = LocalClone(origin);
        clone.Run("mv", "tests/Snapshots/A.verified.txt", "tests/Snapshots/B.verified.txt");
        clone.Run("mv", "tests/ATests.cs", "tests/BTests.cs");

        // Unstaged edits after the move give the new side an all-zero id: hash-object decides.
        clone.Write("tests/BTests.cs", TestClass("ATests", "    // edited\n"));
        Touch(clone, "tests/Snapshots/B.verified.txt");

        ChangeSet set = Load(Local(clone));

        ChangedFile snapshot = File(set, "tests/Snapshots/B.verified.txt");
        Assert.Equal(FileChangeStatus.Renamed, snapshot.File.Status);
        Assert.True(snapshot.File.SameContent);
        ChangedFile test = File(set, "tests/BTests.cs");
        Assert.Equal(FileChangeStatus.Renamed, test.File.Status);
        Assert.False(test.File.SameContent);
        Assert.True(set.HasUncommitted);
    }

    [Fact]
    public void AConflictIsModifiedWithItsMarkers()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        origin.Commit("base", ("tests/ATests.cs", TestClass("ATests")));
        using TempGitRepo clone = LocalClone(origin);
        clone.Run("checkout", "-q", "-b", "other");
        clone.Commit("other", ("tests/ATests.cs", TestClass("ATests", "    // other\n")));
        clone.Run("checkout", "-q", "feature");
        clone.Commit("mine", ("tests/ATests.cs", TestClass("ATests", "    // mine\n")));
        Assert.False(clone.TryRun(null, "merge", "-q", "other").Succeeded);

        ChangeSet set = Load(Local(clone));

        ChangedFile file = Assert.Single(set.Files);
        Assert.Equal(FileChangeStatus.Modified, file.File.Status);
        Assert.Equal(TestClass("ATests"), file.File.OldText);
        Assert.Contains("<<<<<<<", file.File.NewText, StringComparison.Ordinal);
        Assert.True(set.HasUncommitted);
    }

    [Fact]
    public void ASymlinkInTheWorkingTreeIsNotRead()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Symbolic links need extra rights on Windows.");

        string outside = Path.Combine(Path.GetTempPath(), "xping-outside-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(outside);
        try
        {
            System.IO.File.WriteAllText(Path.Combine(outside, "SecretTests.cs"), "secret\n");
            using TempGitRepo origin = TempGitRepo.Init();
            origin.Commit("base", ("tests/ATests.cs", TestClass("ATests")));
            using TempGitRepo clone = LocalClone(origin);

            // A tracked test replaced by a link, an untracked link named as a test, and an
            // untracked test under a linked folder.
            System.IO.File.Delete(Path.Combine(clone.Root, "tests/ATests.cs"));
            System.IO.File.CreateSymbolicLink(Path.Combine(clone.Root, "tests/ATests.cs"), Path.Combine(outside, "SecretTests.cs"));
            System.IO.File.CreateSymbolicLink(Path.Combine(clone.Root, "tests/LinkTests.cs"), Path.Combine(outside, "SecretTests.cs"));
            Directory.CreateSymbolicLink(Path.Combine(clone.Root, "tests/Linked"), outside);

            ChangeSet set = Load(Local(clone));

            ChangedFile file = Assert.Single(set.Files);
            Assert.Equal(("tests/ATests.cs", FileChangeStatus.Deleted), (file.File.Path, file.File.Status));
            Assert.DoesNotContain(set.Files, f => f.File.NewText?.Contains("secret", StringComparison.Ordinal) == true);
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void StatusPathsReadEveryRecordKind()
    {
        string zeros = new('0', 40);
        string output =
            $"1 .M N... 100644 100644 100644 {zeros} {zeros} src/a b.cs\0"
            + $"2 R. N... 100644 100644 100644 {zeros} {zeros} R100 tests/New Tests.cs\0tests/OldTests.cs\0"
            + $"u UU N... 100644 100644 100644 100644 {zeros} {zeros} {zeros} tests/Conflict.cs\0"
            + "# branch.oid abc\0";

        HashSet<string> paths = GitChangeSource.StatusPaths(Encoding.UTF8.GetBytes(output));

        Assert.Equal(
            ["src/a b.cs", "tests/Conflict.cs", "tests/New Tests.cs", "tests/OldTests.cs"],
            paths.Order(StringComparer.Ordinal));
    }
}
