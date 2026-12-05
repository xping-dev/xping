// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Runtime.Versioning;
using Xping.Cli.Hosting;
using Xping.Core;
using Xping.Testing;

namespace Xping.Cli.IntegrationTests.Fingerprints;

/// <summary><c>fingerprint add</c> against a temp git repo: what it reads, writes and refuses (Spec 042 §4, §10, §11).</summary>
public sealed class FingerprintAddCommandTests
{
    private const string Project = "<Project Sdk=\"Microsoft.NET.Sdk\">\n</Project>\n";

    private static string TestClass(string name) =>
        $"using Xunit;\n\nnamespace Shop.Tests;\n\npublic class {name}\n{{\n    [Fact]\n    public void Works()\n    {{\n    }}\n}}\n";

    private static string Marked(string name, int value) =>
        $"using Xunit;\n\nnamespace Shop.Tests;\n\npublic class {name}\n{{\n    // xping:fp {FingerprintAdd.Value(value)}\n    [Fact]\n    public void Works()\n    {{\n    }}\n}}\n";

    private static TempGitRepo Shop(params string[] classes)
    {
        TempGitRepo repo = TempGitRepo.Init();
        repo.Write("tests/Shop.Tests/Shop.Tests.csproj", Project);
        foreach (string name in classes)
            repo.Write($"tests/Shop.Tests/{name}.cs", TestClass(name));
        repo.Commit("shop");
        return repo;
    }

    private static string Read(TempGitRepo repo, string path) => File.ReadAllText(Path.Combine(repo.Root, path));

    [Fact]
    public void UntrackedTestFilesAreMarkedAndIgnoredOnesAreNot()
    {
        using TempGitRepo repo = Shop("CartTests");
        repo.Write(".gitignore", "Ignored*.cs\n");
        repo.Commit("ignore");
        repo.Write("tests/Shop.Tests/OrderTests.cs", TestClass("OrderTests"));
        repo.Write("tests/Shop.Tests/IgnoredTests.cs", TestClass("IgnoredTests"));

        var (exitCode, output, _) = FingerprintAdd.Run(repo, []);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal(Marked("CartTests", 1), Read(repo, "tests/Shop.Tests/CartTests.cs"));
        Assert.Equal(Marked("OrderTests", 2), Read(repo, "tests/Shop.Tests/OrderTests.cs"));
        Assert.Equal(TestClass("IgnoredTests"), Read(repo, "tests/Shop.Tests/IgnoredTests.cs"));
        Assert.StartsWith("Added 2 fingerprints in 2 files.\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public void ADryRunWritesNothingAndSaysWould()
    {
        using TempGitRepo repo = Shop("CartTests");

        var (exitCode, output, _) = FingerprintAdd.Run(repo, ["--dry-run", "--attribute"]);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal(TestClass("CartTests"), Read(repo, "tests/Shop.Tests/CartTests.cs"));
        Assert.False(File.Exists(Path.Combine(repo.Root, "tests/Shop.Tests/TestFingerprintAttribute.cs")));
        Assert.Equal(
            "Would add 1 fingerprint in 1 file.\n  tests/Shop.Tests/CartTests.cs: 1 (attribute)\n"
                + "Would add the attribute class: tests/Shop.Tests/TestFingerprintAttribute.cs\n",
            output);
    }

    [Fact]
    public void PathsAreRelativeToTheCurrentDirectory()
    {
        using TempGitRepo repo = Shop("CartTests", "OrderTests");

        var (exitCode, output, _) = FingerprintAdd.Run(repo, ["CartTests.cs"], Path.Combine(repo.Root, "tests", "Shop.Tests"));

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal(Marked("CartTests", 1), Read(repo, "tests/Shop.Tests/CartTests.cs"));
        Assert.Equal(TestClass("OrderTests"), Read(repo, "tests/Shop.Tests/OrderTests.cs"));
        Assert.StartsWith("Added 1 fingerprint in 1 file.\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public void AFileChangedBeforeTheMoveIsLeftAlone()
    {
        using TempGitRepo repo = Shop("CartTests");
        string edited = TestClass("CartTests") + "// edited\n";

        var (exitCode, output, error) = FingerprintAdd.Run(
            repo, [], services: s => s with { BeforeWrite = () => repo.Write("tests/Shop.Tests/CartTests.cs", edited) });

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal(edited, Read(repo, "tests/Shop.Tests/CartTests.cs"));
        Assert.Contains("tests/Shop.Tests/CartTests.cs: left unchanged: it changed on disk after it was read (changed)", error, StringComparison.Ordinal);
        Assert.Contains("tests/Shop.Tests/CartTests.cs:7 Shop.Tests.CartTests.Works: the file changed on disk", output, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(repo.Root, "tests", "Shop.Tests"), "*.xping-tmp"));
    }

    [Fact]
    public void AFileDeletedBeforeTheMoveIsLeftAloneAndTheRestAreWritten()
    {
        using TempGitRepo repo = Shop("CartTests", "OrderTests");

        var (exitCode, output, error) = FingerprintAdd.Run(
            repo, [], services: s => s with { BeforeWrite = () => File.Delete(Path.Combine(repo.Root, "tests", "Shop.Tests", "CartTests.cs")) });

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.False(File.Exists(Path.Combine(repo.Root, "tests", "Shop.Tests", "CartTests.cs")));
        Assert.Equal(Marked("OrderTests", 2), Read(repo, "tests/Shop.Tests/OrderTests.cs"));
        Assert.Contains("tests/Shop.Tests/CartTests.cs: left unchanged: it changed on disk after it was read (changed)", error, StringComparison.Ordinal);
        Assert.Contains("tests/Shop.Tests/CartTests.cs:7 Shop.Tests.CartTests.Works: the file changed on disk", output, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(repo.Root, "tests", "Shop.Tests"), "*.xping-tmp"));
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AWriteFailureIsXPD046AndExit2()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A read-only directory still takes new files on Windows.");
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Write("tests/A.Tests/A.Tests.csproj", Project);
        repo.Write("tests/A.Tests/ATests.cs", TestClass("ATests"));
        repo.Write("tests/B.Tests/B.Tests.csproj", Project);
        repo.Write("tests/B.Tests/BTests.cs", TestClass("BTests"));
        repo.Commit("two");
        string locked = Path.Combine(repo.Root, "tests", "B.Tests");
        File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            var (exitCode, output, error) = FingerprintAdd.Run(repo, ["--verbose"]);

            Assert.Equal(ExitCodes.InputError, exitCode);
            Assert.Equal(Marked("ATests", 1), Read(repo, "tests/A.Tests/ATests.cs"));
            Assert.Equal(TestClass("BTests"), Read(repo, "tests/B.Tests/BTests.cs"));
            Assert.Contains("tests/B.Tests/BTests.cs: can't be written:", error, StringComparison.Ordinal);
            Assert.Contains("Marked tests/A.Tests/ATests.cs:", error, StringComparison.Ordinal);
            Assert.DoesNotContain("Marked tests/B.Tests/", error, StringComparison.Ordinal);
            Assert.Equal(
                "Added 1 fingerprint in 1 file.\n  tests/A.Tests/ATests.cs: 1 (comment)\n"
                + "Not added (1):\n  tests/B.Tests/BTests.cs:7 Shop.Tests.BTests.Works: a write error stopped xping before this file was written.\n",
                output);
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void CheckExitsThreeOnProblemsAndZeroWhenClean()
    {
        using TempGitRepo repo = Shop("CartTests");

        var (failed, failedOutput, _) = FingerprintAdd.Run(repo, ["--check"]);
        _ = FingerprintAdd.Run(repo, []);
        var (clean, cleanOutput, _) = FingerprintAdd.Run(repo, ["--check"]);

        Assert.Equal(ExitCodes.FingerprintCheckFailed, failed);
        Assert.StartsWith("Tests without a fingerprint (1):\n  tests/Shop.Tests/CartTests.cs:7 Shop.Tests.CartTests.Works\n", failedOutput, StringComparison.Ordinal);
        Assert.Equal(ExitCodes.Success, clean);
        Assert.Equal("All 1 test has a unique fingerprint.\n", cleanOutput);
    }

    [Fact]
    public void CheckWritesNothing()
    {
        using TempGitRepo repo = Shop("CartTests");
        string path = Path.Combine(repo.Root, "tests", "Shop.Tests", "CartTests.cs");
        DateTime old = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, old);

        var (exitCode, _, _) = FingerprintAdd.Run(repo, ["--check"]);

        Assert.Equal(ExitCodes.FingerprintCheckFailed, exitCode);
        Assert.Equal(TestClass("CartTests"), File.ReadAllText(path));
        Assert.Equal(old, File.GetLastWriteTimeUtc(path));
        Assert.Equal(["tests/Shop.Tests/CartTests.cs", "tests/Shop.Tests/Shop.Tests.csproj"], FingerprintAdd.Files(repo.Root));
    }

    [Fact]
    public void CheckListsTestsInAReadOnlyFileWithoutXPD062()
    {
        using TempGitRepo repo = Shop("CartTests");
        string path = Path.Combine(repo.Root, "tests", "Shop.Tests", "CartTests.cs");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            var (exitCode, output, error) = FingerprintAdd.Run(repo, ["--check"]);

            Assert.Equal(ExitCodes.FingerprintCheckFailed, exitCode);
            Assert.Contains("  tests/Shop.Tests/CartTests.cs:7 Shop.Tests.CartTests.Works\n", output, StringComparison.Ordinal);
            Assert.DoesNotContain("XPD062", error, StringComparison.Ordinal);
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    [Fact]
    public void CheckListsTestsInAFileThatIsNotUtf8WithoutXPD062()
    {
        using TempGitRepo repo = Shop();
        // Latin-1 "ö" (0xF6) is not valid UTF-8, so add won't write this file (encoding).
        repo.WriteBytes("tests/Shop.Tests/CartTests.cs", [.. System.Text.Encoding.UTF8.GetBytes("// Gr"), 0xF6, .. System.Text.Encoding.UTF8.GetBytes("\n" + TestClass("CartTests"))]);
        repo.Commit("latin-1");

        var (exitCode, output, error) = FingerprintAdd.Run(repo, ["--check"]);

        Assert.Equal(ExitCodes.FingerprintCheckFailed, exitCode);
        Assert.StartsWith("Tests without a fingerprint (1):\n  tests/Shop.Tests/CartTests.cs:8 Shop.Tests.CartTests.Works\n", output, StringComparison.Ordinal);
        Assert.DoesNotContain("XPD062", error, StringComparison.Ordinal);
    }

    [Fact]
    public void CheckWithPathsListsOnlyDuplicatesThatTouchThem()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Write("tests/A/ATests.cs", Marked("ATests", 1));
        repo.Write("tests/B/BTests.cs", Marked("BTests", 2));
        repo.Write("tests/B/CTests.cs", Marked("CTests", 2));
        repo.Commit("three");

        var (exitCode, output, _) = FingerprintAdd.Run(repo, ["--check", "tests/A"]);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal("All 1 test has a unique fingerprint.\n", output);
    }

    [Fact]
    public void AReadOnlyFileIsXPD062AndUnchanged()
    {
        using TempGitRepo repo = Shop("CartTests");
        string path = Path.Combine(repo.Root, "tests", "Shop.Tests", "CartTests.cs");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            var (exitCode, output, error) = FingerprintAdd.Run(repo, []);

            Assert.Equal(ExitCodes.Success, exitCode);
            Assert.Equal(TestClass("CartTests"), File.ReadAllText(path));
            Assert.Contains("tests/Shop.Tests/CartTests.cs: left unchanged: the file is read-only (readOnly); 1 test to mark not added.", error, StringComparison.Ordinal);
            Assert.Equal(
                "Added no fingerprints.\nNot added (1):\n  tests/Shop.Tests/CartTests.cs:7 Shop.Tests.CartTests.Works: the file is read-only.\n",
                output);
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void AClassFileWriteFailureWritesNoSourceFile()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A read-only directory still takes new files on Windows.");
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Write("tests/Shop.Tests/Shop.Tests.csproj", Project);
        repo.Write("tests/Shop.Tests/Cart/CartTests.cs", TestClass("CartTests"));
        repo.Commit("nested");
        string locked = Path.Combine(repo.Root, "tests", "Shop.Tests");
        File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        try
        {
            var (exitCode, output, error) = FingerprintAdd.Run(repo, ["--attribute", "--verbose"]);

            Assert.Equal(ExitCodes.InputError, exitCode);
            Assert.Equal(TestClass("CartTests"), Read(repo, "tests/Shop.Tests/Cart/CartTests.cs"));
            Assert.False(File.Exists(Path.Combine(locked, "TestFingerprintAttribute.cs")));
            Assert.Contains("tests/Shop.Tests/TestFingerprintAttribute.cs: can't write the attribute class:", error, StringComparison.Ordinal);
            Assert.DoesNotContain("Marked ", error, StringComparison.Ordinal);
            Assert.Equal(
                "Added no fingerprints.\nNot added (1):\n"
                + "  tests/Shop.Tests/Cart/CartTests.cs:7 Shop.Tests.CartTests.Works: a write error stopped xping before this file was written.\n",
                output);
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public void AFailedVerificationWritesNothing()
    {
        using TempGitRepo repo = Shop("CartTests");
        string twoTests = TestClass("OrderTests").Replace(
            "    public void Works()\n    {\n    }\n",
            "    public void Works()\n    {\n    }\n\n    [Fact]\n    public void Ships()\n    {\n    }\n",
            StringComparison.Ordinal);
        repo.Write("tests/Shop.Tests/OrderTests.cs", twoTests);
        repo.Commit("two tests");

        var (exitCode, output, error) = FingerprintAdd.Run(
            repo, [], services: s => s with { Writers = [new DroppingWriter(s.Writers[0])] });

        Assert.Equal(ExitCodes.InternalError, exitCode);
        Assert.Equal(TestClass("CartTests"), Read(repo, "tests/Shop.Tests/CartTests.cs"));
        Assert.Equal(twoTests, Read(repo, "tests/Shop.Tests/OrderTests.cs"));
        Assert.Contains("tests/Shop.Tests/OrderTests.cs: internal error: the new text failed verification", error, StringComparison.Ordinal);
        Assert.Empty(output);
    }

    [Fact]
    public void AnUnchangedTextForTestsToMarkFailsVerification()
    {
        using TempGitRepo repo = Shop("CartTests");

        var (exitCode, output, error) = FingerprintAdd.Run(
            repo, [], services: s => s with { Writers = [new UnchangedWriter(s.Writers[0])] });

        Assert.Equal(ExitCodes.InternalError, exitCode);
        Assert.Equal(TestClass("CartTests"), Read(repo, "tests/Shop.Tests/CartTests.cs"));
        Assert.Contains("tests/Shop.Tests/CartTests.cs: internal error: the new text failed verification", error, StringComparison.Ordinal);
        Assert.Empty(output);
    }

    [Fact]
    public void CancellationLeavesEveryFileWhole()
    {
        using TempGitRepo repo = Shop("ATests", "BTests", "CTests");
        using CancellationTokenSource cancellation = new();
        CancelKeyHandler keys = new(cancellation);

        var (exitCode, _, error) = FingerprintAdd.Run(
            repo, [], services: s => s with { AfterWrite = _ => cancellation.Cancel() }, cancelKeys: keys);

        Assert.Equal(ExitCodes.Cancelled, exitCode);
        Assert.Contains("Cancelled.", error, StringComparison.Ordinal);
        Assert.Equal(Marked("ATests", 1), Read(repo, "tests/Shop.Tests/ATests.cs"));
        Assert.Equal(TestClass("BTests"), Read(repo, "tests/Shop.Tests/BTests.cs"));
        Assert.Equal(TestClass("CTests"), Read(repo, "tests/Shop.Tests/CTests.cs"));
        Assert.Empty(Directory.EnumerateFiles(Path.Combine(repo.Root, "tests", "Shop.Tests"), "*.xping-tmp"));
    }

    [Fact]
    public void NotARepositoryIsXPD017()
    {
        using TempDirectory directory = new();
        directory.Write("tests/CartTests.cs", TestClass("CartTests"));
        using TempGitRepo unused = TempGitRepo.Init();

        var (exitCode, output, error) = FingerprintAdd.Run(unused, [], directory.Path);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains("not a git repository", error, StringComparison.Ordinal);
        Assert.Empty(output);
        Assert.Equal(TestClass("CartTests"), File.ReadAllText(Path.Combine(directory.Path, "tests", "CartTests.cs")));
    }

    [Fact]
    public void AnInvalidConfigIsXPD009()
    {
        using TempGitRepo repo = Shop("CartTests");
        repo.Write(".xping.yml", "schemaVersion: \"1.0\"\npolcy:\n  default: warn\n");

        var (exitCode, output, error) = FingerprintAdd.Run(repo, []);

        Assert.Equal(ExitCodes.InputError, exitCode);
        Assert.Contains(".xping.yml:2:1: unknown key 'polcy'", error, StringComparison.Ordinal);
        Assert.Empty(output);
        Assert.Equal(TestClass("CartTests"), Read(repo, "tests/Shop.Tests/CartTests.cs"));
    }

    [Fact]
    public void TestGlobsFromTheWorkingTreeConfigApply()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Write("checks/Probe.cs", TestClass("Probe"));
        repo.Commit("probe");

        // Uncommitted: the working tree's config is read, not a commit's.
        repo.Write(".xping.yml", "schemaVersion: \"1.0\"\nanalysis:\n  tests: [\"checks/**\"]\n");

        var (exitCode, output, _) = FingerprintAdd.Run(repo, []);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal(Marked("Probe", 1), Read(repo, "checks/Probe.cs"));
        Assert.StartsWith("Added 1 fingerprint in 1 file.\n", output, StringComparison.Ordinal);
    }

    [Fact]
    public void ASymlinkIntoTheRepositoryIsInside()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating a symlink needs a privilege on Windows.");
        using TempGitRepo repo = Shop("CartTests");
        using TempDirectory outside = new();
        string link = Path.Combine(outside.Path, "shop");
        Directory.CreateSymbolicLink(link, Path.Combine(repo.Root, "tests", "Shop.Tests"));

        var (exitCode, _, _) = FingerprintAdd.Run(repo, [link]);

        Assert.Equal(ExitCodes.Success, exitCode);
        Assert.Equal(Marked("CartTests", 1), Read(repo, "tests/Shop.Tests/CartTests.cs"));
    }

    [Fact]
    public void AttributeRefusalsAreXPD063Each()
    {
        using TempGitRepo repo = FingerprintAdd.Repo("attribute-refused");

        var (_, _, error) = FingerprintAdd.Run(repo, ["--attribute"]);

        Assert.Contains("tests/OldStyle.Tests/OldStyle.Tests.csproj: no fingerprint attribute (notSdkStyle)", error, StringComparison.Ordinal);
        Assert.Contains("tests/NoCompile.Tests/NoCompile.Tests.csproj: no fingerprint attribute (noDefaultCompileItems)", error, StringComparison.Ordinal);
        Assert.Contains("tests/NoItems.Tests/NoItems.Tests.csproj: no fingerprint attribute (noDefaultCompileItems)", error, StringComparison.Ordinal);
        Assert.Contains("tests/Unrelated.Tests/Unrelated.Tests.csproj: no fingerprint attribute (typeExists)", error, StringComparison.Ordinal);
        Assert.Contains("tests/Rejected.Tests/Rejected.Tests.csproj: no fingerprint attribute (typeExists)", error, StringComparison.Ordinal);
        Assert.Contains("tests/Several.Tests/Several.Tests.csproj: no fingerprint attribute (several)", error, StringComparison.Ordinal);
        Assert.Contains(
            "no fingerprint attribute (noProject): 2 test files belong to no single C# project: tests/Shared.Tests/SharedTests.cs, tests/Two/TwoTests.cs",
            error,
            StringComparison.Ordinal);
    }

    [Fact]
    public void SeveralAttributeClassesAreReportedWithoutTheOption()
    {
        using TempGitRepo repo = FingerprintAdd.Repo("attribute-refused");

        var (_, _, error) = FingerprintAdd.Run(repo, ["--dry-run"]);

        Assert.Contains("tests/Several.Tests/Several.Tests.csproj: no fingerprint attribute (several)", error, StringComparison.Ordinal);
        Assert.DoesNotContain("(notSdkStyle)", error, StringComparison.Ordinal);
        Assert.DoesNotContain("(noProject)", error, StringComparison.Ordinal);
    }
}
