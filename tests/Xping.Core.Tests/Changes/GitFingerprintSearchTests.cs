// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Changes;
using Xping.Core.Facts;
using Xping.Core.Git;
using Xping.Core.Rules.Inputs;
using Xping.Testing;

namespace Xping.Core.Tests.Changes;

// The fingerprint search's mechanics (Spec 033 §4.4), with a line-based reader. The fixtures with
// the real C# reader are in Xping.Analyzers.CSharp.Tests (§10.3).
public sealed class GitFingerprintSearchTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void NoMatchIsAnEmptyList()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string head = repo.Commit("first", ("tests/CartTests.cs", "test AddsItem fp-1\n"));

        GitFingerprintSearch search = Commit(repo, head, new LineReader());

        Assert.Empty(search.Find("fp-unknown", Token));
        Assert.Equal(0, search.FilesParsed);
    }

    [Fact]
    public void AnUpperCaseExtensionIsSearched()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string head = repo.Commit("first", ("tests/CartTests.CS", "test AddsItem fp-1\n"));

        FingerprintUse use = Assert.Single(Commit(repo, head, new LineReader()).Find("fp-1", Token));

        Assert.Equal(new FingerprintUse("tests/CartTests.CS", "AddsItem", LineSpan(1, "test AddsItem fp-1"), Resolved: true), use);
    }

    [Fact]
    public void AFileThatIsNotATestIsNoUse()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string head = repo.Commit(
            "first",
            ("src/Helpers.cs", "test InProduction fp-1\n"),
            ("tests/Foo.verified.cs", "test InSnapshot fp-1\n"));

        GitFingerprintSearch search = Commit(repo, head, new LineReader());

        Assert.Empty(search.Find("fp-1", Token));
        Assert.Equal(0, search.FilesParsed);
    }

    [Fact]
    public void ARawValueThatLosesIsAnUnresolvedUse()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string head = repo.Commit("first", ("tests/CartTests.cs", "test AddsItem fp-native fp-comment\n"));

        FingerprintUse use = Assert.Single(Commit(repo, head, new LineReader()).Find("fp-comment", Token));

        Assert.False(use.Resolved);
    }

    [Fact]
    public void UsesAreInPathThenSpanThenNameOrder()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string head = repo.Commit(
            "first",
            ("tests/BTests.cs", "test Second fp-1\ntest First fp-1\n"),
            ("tests/ATests.cs", "\ntest Later fp-1\n"));

        IReadOnlyList<FingerprintUse> uses = Commit(repo, head, new LineReader()).Find("fp-1", Token);

        Assert.Equal(["tests/ATests.cs:Later", "tests/BTests.cs:Second", "tests/BTests.cs:First"], uses.Select(u => u.Path + ":" + u.TestName));
    }

    [Fact]
    public void ACommonValueFailsOnlyItself()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        for (int i = 0; i < 4; i++)
            repo.Write(string.Create(CultureInfo.InvariantCulture, $"tests/C{i}Tests.cs"), "test Runs slug\n");
        repo.Write("tests/GuidTests.cs", "test HasAGuid 3f2b9c1e\n");
        string head = repo.Commit("first");
        GitFingerprintSearch search = Commit(repo, head, new LineReader());
        search.FileCap = 3;

        search.Prefetch(["slug", "3f2b9c1e"], Token);

        FingerprintTooCommonException tooCommon = Assert.Throws<FingerprintTooCommonException>(() => search.Find("slug", Token));
        Assert.Equal("slug", tooCommon.Fingerprint);
        Assert.Single(search.Find("3f2b9c1e", Token));
        Assert.Equal(1, search.FilesParsed);
    }

    [Fact]
    public void AValueWhoseFilesPassTheReadBudgetIsTooCommon()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string head = repo.Commit(
            "first",
            ("tests/ATests.cs", "test A fp-a\n"),
            ("tests/BTests.cs", "test B fp-b\n"),
            ("tests/CTests.cs", "test C fp-b\n"));
        GitFingerprintSearch search = Commit(repo, head, new LineReader());
        search.ReadBudget = 2;

        search.Prefetch(["fp-a", "fp-b"], Token);

        Assert.Single(search.Find("fp-a", Token));
        Assert.Throws<FingerprintTooCommonException>(() => search.Find("fp-b", Token));
    }

    [Fact]
    public void AReaderOrIoErrorFailsOnlyFind()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string head = repo.Commit(
            "first",
            ("tests/BrokenTests.cs", "THROW fp-1\n"),
            ("tests/GoodTests.cs", "test Works fp-2\n"));
        GitFingerprintSearch search = Commit(repo, head, new LineReader());

        search.Prefetch(["fp-1"], Token);

        Assert.Throws<InvalidOperationException>(() => search.Find("fp-1", Token));
        Assert.Throws<InvalidOperationException>(() => search.Find("fp-1", Token));
        Assert.Single(search.Find("fp-2", Token));
    }

    [Fact]
    public void WithoutLazyFetchAMissingBlobFailsOnlyFindAndFetchesNothing()
    {
        Assert.SkipUnless(GitAtLeast(2, 44), "GIT_NO_LAZY_FETCH needs git 2.44.");
        using TempGitRepo origin = TempGitRepo.Init();
        origin.Run("config", "uploadpack.allowFilter", "true");
        string head = origin.Commit("first", ("tests/CartTests.cs", "test AddsItem fp-1\n"));
        using TempGitRepo clone = TempGitRepo.Init();
        clone.Run("remote", "add", "origin", origin.Url);
        clone.Run("config", "core.repositoryformatversion", "1");
        clone.Run("config", "remote.origin.promisor", "true");
        clone.Run("config", "remote.origin.partialclonefilter", "blob:none");
        clone.Run("config", "extensions.partialClone", "origin");
        clone.Run("fetch", "-q", "--filter=blob:none", "origin");
        string packs = Path.Combine(clone.Root, ".git", "objects", "pack");
        string[] before = [.. Directory.GetFiles(packs).Order(StringComparer.Ordinal)];

        // Spec 038 §3: check without a context never fetches, not even a blob the search needs.
        GitFingerprintSearch search = GitFingerprintSearch.ForCommit(
            new GitRunner(), clone.Root, head, FileClassifierTests.Options(), [new LineReader()], noLazyFetch: true);
        search.Prefetch(["fp-1"], Token);

        Assert.Throws<GitException>(() => search.Find("fp-1", Token));
        Assert.Equal(before, Directory.GetFiles(packs).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AGitWarningAloneDoesNotFailTheSearch()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("An unreadable file needs Unix file modes.");
            return;
        }

        using TempGitRepo repo = TempGitRepo.Init();
        string head = repo.Commit("first", ("tests/CartTests.cs", "test AddsItem fp-1\n"));

        // An attributes file git can't read: it warns on every command and goes on.
        string attributes = Path.Combine(repo.Root, ".git", "unreadable-attributes");
        File.WriteAllText(attributes, "*.cs diff\n");
        File.SetUnixFileMode(attributes, UnixFileMode.None);
        repo.Run("config", "core.attributesFile", attributes);
        GitResult grep = new GitRunner().Run(repo.Root, ["grep", "-F", "-l", "-I", "-e", "fp-1", head, "--", "*.cs"], Token);
        Assert.SkipUnless(grep.Error.Contains("warning:", StringComparison.Ordinal), "git read the file anyway (running as root?).");

        GitFingerprintSearch search = Commit(repo, head, new LineReader());

        Assert.Single(search.Find("fp-1", Token));
    }

    private static bool GitAtLeast(int major, int minor)
    {
        string text = new GitRunner().Run(Path.GetTempPath(), ["version"], CancellationToken.None).FirstLine;
        string[] parts = text.Replace("git version ", string.Empty, StringComparison.Ordinal).Split(' ')[0].Split('.');
        return new Version(int.Parse(parts[0], CultureInfo.InvariantCulture), int.Parse(parts[1], CultureInfo.InvariantCulture))
            >= new Version(major, minor);
    }

    [Fact]
    public void AWorkingTreeFileDeletedAfterGrepIsSkipped()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit(
            "first",
            ("tests/GoneTests.cs", "test Gone fp-1\n"),
            ("tests/Gone/FolderTests.cs", "test InFolder fp-1\n"),
            ("tests/KeptTests.cs", "test Kept fp-1\n"));
        GitFingerprintSearch search = WorkingTree(repo, new LineReader());
        search.BeforeFileRead = full =>
        {
            if (full.EndsWith("GoneTests.cs", StringComparison.Ordinal))
                File.Delete(full);
            else if (full.EndsWith("FolderTests.cs", StringComparison.Ordinal))
                Directory.Delete(Path.GetDirectoryName(full)!, recursive: true);
        };

        Assert.Equal(["Kept"], search.Find("fp-1", Token).Select(u => u.TestName));
        Assert.Equal(1, search.FilesParsed);
    }

    [Fact]
    public void AWorkingTreeFileThatCantBeReadFailsOnlyFind()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit(
            "first",
            ("tests/UnreadableTests.cs", "test Unreadable fp-1\n"),
            ("tests/GoodTests.cs", "test Works fp-2\n"));
        GitFingerprintSearch search = WorkingTree(repo, new LineReader());

        // A folder where the file was: reading it fails, and not because it is missing.
        search.BeforeFileRead = full =>
        {
            File.Delete(full);
            Directory.CreateDirectory(full);
        };
        search.Prefetch(["fp-1"], Token);
        search.BeforeFileRead = null;

        Assert.ThrowsAny<UnauthorizedAccessException>(() => search.Find("fp-1", Token));
        Assert.Single(search.Find("fp-2", Token));
    }

    [Fact]
    public void AFileAFailedReadLeftUnparsedIsReadAgainForAnotherValue()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit("first", ("tests/CartTests.cs", "test AddsItem fp-1\ntest Removes fp-3\n"));
        GitFingerprintSearch search = WorkingTree(repo, new LineReader());

        search.BeforeFileRead = _ => throw new IOException("The read failed.");
        search.Prefetch(["fp-1"], Token);
        search.BeforeFileRead = null;

        Assert.Throws<IOException>(() => search.Find("fp-1", Token));
        Assert.Equal(["Removes"], search.Find("fp-3", Token).Select(u => u.TestName));
        Assert.Equal(1, search.FilesParsed);
    }

    [Fact]
    public void ACommitBlobOverTheLimitIsSkipped()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string big = "test Big fp-1\n" + new string('x', (int)GitChangeSource.MaxBlobSize) + "\n";
        string head = repo.Commit(
            "first",
            ("tests/BigTests.cs", big),
            ("tests/SmallTests.cs", "test Small fp-1\n"),
            ("tests/SameTests.cs", "test Small fp-1\n"));

        IReadOnlyList<FingerprintUse> uses = Commit(repo, head, new LineReader()).Find("fp-1", Token);

        Assert.Equal(["tests/SameTests.cs", "tests/SmallTests.cs"], uses.Select(u => u.Path));
    }

    [Fact]
    public void AGitFailureFailsOnlyFind()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit("first", ("tests/CartTests.cs", "test AddsItem fp-1\n"));
        GitFingerprintSearch search = Commit(repo, new string('0', 40), new LineReader());

        search.Prefetch(["fp-1", "fp-2"], Token);

        Assert.Throws<GitException>(() => search.Find("fp-1", Token));
        Assert.Throws<GitException>(() => search.Find("fp-2", Token));
    }

    [Fact]
    public void AValueStartingWithADashIsAPattern()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string head = repo.Commit("first", ("tests/CartTests.cs", "test AddsItem --version\n"));

        Assert.Single(Commit(repo, head, new LineReader()).Find("--version", Token));
    }

    [Fact]
    public void ManyValuesSplitIntoSeveralCalls()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        List<string> values = [.. Enumerable.Range(0, 60).Select(i => string.Create(CultureInfo.InvariantCulture, $"{i:D8}-8d4a-4f6b-9a0c-2e7d5b1f8a93"))];
        repo.Write("tests/ManyTests.cs", string.Concat(values.Select((v, i) => string.Create(CultureInfo.InvariantCulture, $"test T{i} {v}\n"))));
        string head = repo.Commit("first");
        GitFingerprintSearch search = Commit(repo, head, new LineReader());
        search.ArgumentBudget = 1500;

        search.Prefetch(values, Token);

        Assert.True(search.GrepCalls > 1, $"{search.GrepCalls} call(s).");
        Assert.All(values, v => Assert.Single(search.Find(v, Token)));
        Assert.Equal(1, search.FilesParsed);
    }

    [Fact]
    public void AFileIsParsedOnceForManyValues()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string head = repo.Commit("first", ("tests/CartTests.cs", "test A fp-a\ntest B fp-b\ntest C fp-c\n"));
        LineReader reader = new();
        GitFingerprintSearch search = Commit(repo, head, reader);

        search.Prefetch(["fp-a", "fp-b"], Token);
        Assert.Single(search.Find("fp-c", Token));
        Assert.Single(search.Find("fp-a", Token));

        Assert.Equal(1, reader.Reads);
        Assert.Equal(1, search.FilesParsed);
    }

    [Fact]
    public void TheWorkingTreeIncludesUntrackedFilesButNotIgnoredOnes()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit("first", (".gitignore", "tests/IgnoredTests.cs\n"), ("tests/CartTests.cs", "test AddsItem fp-1\n"));
        repo.Write("tests/NewTests.cs", "test Added fp-1\n");
        repo.Write("tests/IgnoredTests.cs", "test Ignored fp-1\n");

        GitFingerprintSearch search = GitFingerprintSearch.ForWorkingTree(new GitRunner(), repo.Root, FileClassifierTests.Options(), [new LineReader()]);

        Assert.Equal(["AddsItem", "Added"], search.Find("fp-1", Token).Select(u => u.TestName));
    }

    [Fact]
    public void ABlankValueIsABug()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string head = repo.Commit("first");
        GitFingerprintSearch search = Commit(repo, head, new LineReader());

        Assert.Throws<ArgumentException>(() => search.Find(" ", Token));
        Assert.Throws<ArgumentException>(() => search.Prefetch(["fp-1", ""], Token));
    }

    [Fact]
    public void CancellationPropagates()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string head = repo.Commit("first", ("tests/CartTests.cs", "test AddsItem fp-1\n"));
        GitFingerprintSearch search = Commit(repo, head, new LineReader());

        Assert.ThrowsAny<OperationCanceledException>(() => search.Prefetch(["fp-1"], new CancellationToken(canceled: true)));
        Assert.Single(search.Find("fp-1", Token));
    }

    private static GitFingerprintSearch Commit(TempGitRepo repo, string sha, IFingerprintMarkerReader reader) =>
        GitFingerprintSearch.ForCommit(new GitRunner(), repo.Root, sha, FileClassifierTests.Options(), [reader]);

    private static GitFingerprintSearch WorkingTree(TempGitRepo repo, IFingerprintMarkerReader reader) =>
        GitFingerprintSearch.ForWorkingTree(new GitRunner(), repo.Root, FileClassifierTests.Options(), [reader]);

    private static Span LineSpan(int line, string text) => new() { Line = line, Column = 1, EndLine = line, EndColumn = text.Length + 1 };

    // `test <Name> <resolved> [<raw>…]` per line; the first value is the resolved one. A file holding
    // THROW makes the reader fail.
    private sealed class LineReader : IFingerprintMarkerReader
    {
        public int Reads { get; private set; }

        public IReadOnlyList<string> Languages { get; } = ["csharp"];

        public IReadOnlyList<MarkedTest> Read(SourceFile file, CancellationToken cancellationToken)
        {
            Reads++;
            if (file.Text.Contains("THROW", StringComparison.Ordinal))
                throw new InvalidOperationException("The reader failed.");

            List<MarkedTest> tests = [];
            string[] lines = file.Text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string[] parts = lines[i].Split(' ');
                if (parts is ["test", var name, .. var values] && values.Length > 0)
                    tests.Add(new MarkedTest(name, LineSpan(i + 1, lines[i]), values[0], [.. values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]));
            }

            return tests;
        }
    }
}
