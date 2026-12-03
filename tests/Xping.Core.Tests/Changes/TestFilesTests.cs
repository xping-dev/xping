// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Changes;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Git;
using Xping.Testing;

namespace Xping.Core.Tests.Changes;

// The identity scan's file list (Spec 012 §9.2).
public sealed class TestFilesTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static TestFileListing List(TempGitRepo repo, ClassificationOptions? options = null) =>
        TestFiles.List(new GitRunner(), repo.Root, options ?? FileClassifierTests.Options(), ["csharp"], Token);

    [Fact]
    public void TrackedAndUntrackedTestFilesAreListed()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit("first", ("tests/CartTests.cs", "class CartTests { }\r\n"));
        repo.Write("tests/NewTests.cs", "class NewTests { }\n");
        repo.Write("tests/StagedTests.cs", "class StagedTests { }\n");
        repo.Run("add", "tests/StagedTests.cs");

        TestFileListing listing = List(repo);

        Assert.Equal(
            [
                new SourceFile("tests/CartTests.cs", "class CartTests { }\n"),
                new SourceFile("tests/NewTests.cs", "class NewTests { }\n"),
                new SourceFile("tests/StagedTests.cs", "class StagedTests { }\n"),
            ],
            listing.Files);
        Assert.Empty(listing.Skipped);
    }

    [Fact]
    public void TheWorkingTreeIsRead()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit("first", ("tests/CartTests.cs", "class Committed { }\n"));
        repo.Write("tests/CartTests.cs", "class Edited { }\n");

        Assert.Equal("class Edited { }\n", Assert.Single(List(repo).Files).Text);
    }

    [Fact]
    public void IgnoredFilesAreNot()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit("first", (".gitignore", "obj/\n"), ("tests/CartTests.cs", "class CartTests { }\n"));
        repo.Write("tests/obj/GeneratedTests.cs", "class GeneratedTests { }\n");

        Assert.Equal(["tests/CartTests.cs"], List(repo).Files.Select(f => f.Path));
    }

    [Fact]
    public void ProductionFilesAreNot()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit(
            "first",
            ("src/Cart.cs", "class Cart { }\n"),
            ("tests/CartTests.cs", "class CartTests { }\n"),
            ("tests/conftest.py", "x = 1\n"),
            ("tests/xunit.runner.json", "{}\n"));

        Assert.Equal(["tests/CartTests.cs"], List(repo).Files.Select(f => f.Path));
    }

    [Fact]
    public void ATestGlobCountsAsAnyTestDoes()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit("first", ("qa/Checks.cs", "class Checks { }\n"), ("src/Cart.cs", "class Cart { }\n"));

        Assert.Equal(["qa/Checks.cs"], List(repo, FileClassifierTests.Options(tests: ["qa/**"])).Files.Select(f => f.Path));
    }

    [Fact]
    public void SymlinksLargeAndBinaryFilesAreSkipped()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Write("tests/RealTests.cs", "class RealTests { }\n");
        repo.WriteBytes("tests/BinaryTests.cs", [0x63, 0x00, 0x61]);
        repo.Write("tests/LargeTests.cs", "// " + new string('x', (int)GitChangeSource.MaxBlobSize) + "\n");
        File.CreateSymbolicLink(Path.Combine(repo.Root, "tests", "LinkTests.cs"), "RealTests.cs");
        repo.Commit("first");

        TestFileListing listing = List(repo);

        Assert.Equal(["tests/RealTests.cs"], listing.Files.Select(f => f.Path));
        Assert.Equal(["tests/BinaryTests.cs"], listing.Skipped[TestFileSkip.Binary]);
        Assert.Equal(["tests/LargeTests.cs"], listing.Skipped[TestFileSkip.TooLarge]);
        Assert.Equal(["tests/LinkTests.cs"], listing.Skipped[TestFileSkip.Symlink]);
    }

    [Fact]
    public void AFileMissingOnDiskIsSkipped()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit("first", ("tests/GoneTests.cs", "class GoneTests { }\n"), ("tests/KeptTests.cs", "class KeptTests { }\n"));
        File.Delete(Path.Combine(repo.Root, "tests", "GoneTests.cs"));

        TestFileListing listing = List(repo);

        Assert.Equal(["tests/KeptTests.cs"], listing.Files.Select(f => f.Path));
        Assert.Equal(["tests/GoneTests.cs"], listing.Skipped[TestFileSkip.Missing]);
    }

    [Fact]
    public void ASubmoduleIsSkippedAsADirectory()
    {
        using TempGitRepo inner = TempGitRepo.Init();
        string sha = inner.Commit("inner", ("Readme.md", "x\n"));

        using TempGitRepo repo = TempGitRepo.Init();
        repo.Write("tests/KeptTests.cs", "class KeptTests { }\n");

        // A gitlink named like a test file, with its folder on disk, as a checked-out submodule has.
        repo.Run("update-index", "--add", "--cacheinfo", "160000," + sha + ",tests/ModuleTests.cs");
        Directory.CreateDirectory(Path.Combine(repo.Root, "tests", "ModuleTests.cs"));
        repo.Commit("first");

        TestFileListing listing = List(repo);

        Assert.Equal(["tests/KeptTests.cs"], listing.Files.Select(f => f.Path));
        Assert.Equal(["tests/ModuleTests.cs"], listing.Skipped[TestFileSkip.Directory]);
    }

    [Fact]
    public void AConflictedPathIsListedOnce()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit("base", ("tests/CartTests.cs", "class CartTests { }\n"));
        repo.Run("checkout", "-q", "-b", "other");
        repo.Commit("other", ("tests/CartTests.cs", "class CartTests { int other; }\n"));
        repo.Run("checkout", "-q", "main");
        repo.Commit("main", ("tests/CartTests.cs", "class CartTests { int main; }\n"));
        Assert.False(repo.TryRun(null, "merge", "-q", "other").Succeeded);

        Assert.Equal(["tests/CartTests.cs"], List(repo).Files.Select(f => f.Path));
    }

    [Fact]
    public void ACompleteScanHasNoDiagnostic() =>
        Assert.Null(TestFiles.IncompleteDiagnostic(new Dictionary<TestFileSkip, IReadOnlyList<string>>(), []));

    [Fact]
    public void AnIncompleteScanIsOneXPD027WithCountsAndFivePathsPerReason()
    {
        Dictionary<TestFileSkip, IReadOnlyList<string>> skipped = new()
        {
            [TestFileSkip.Missing] = ["a/1Tests.cs", "a/2Tests.cs", "a/3Tests.cs", "a/4Tests.cs", "a/5Tests.cs", "a/6Tests.cs"],
            [TestFileSkip.TooLarge] = ["b/BigTests.cs"],
        };

        Diagnostic diagnostic = TestFiles.IncompleteDiagnostic(skipped, ["c/Broken‮Tests.cs"])!;

        Assert.Equal(DiagnosticCodes.IdentityScanIncomplete, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Info, diagnostic.Severity);
        Assert.Equal(
            "The identity scan left out 1 test file over 1 MiB: b/BigTests.cs; "
                + "6 test files missing or unreadable on disk: a/1Tests.cs, a/2Tests.cs, a/3Tests.cs, a/4Tests.cs, a/5Tests.cs, …; "
                + "1 test file with syntax errors: c/Broken\\u202ETests.cs. "
                + "Their tests stay keyed by name, not fingerprint, in TRX and JUnit results.",
            diagnostic.Message);
    }
}
