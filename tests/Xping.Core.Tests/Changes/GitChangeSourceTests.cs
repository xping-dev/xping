// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics;
using System.Globalization;
using System.Text;
using Xping.Core.Changes;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Git;
using Xping.Core.Rules.Inputs;
using Xping.Testing;

namespace Xping.Core.Tests.Changes;

public sealed class GitChangeSourceTests
{
    private const string OtherSha = "abababababababababababababababababababab";

    private static readonly GitChangeSource Source = new(new GitRunner());

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ChangeRequest Request(
        TempGitRepo repo,
        string? explicitBase = null,
        string? diffBaseSha = null,
        string? diffBaseRef = null,
        string? providerCommit = null,
        string? prHead = null,
        bool diffExpected = true,
        bool mergeCommitPossible = true,
        bool allowFetch = true,
        bool firstParent = false) =>
        new(repo.Root, ChangeMode.Commits, explicitBase, diffBaseSha, diffBaseRef, null, providerCommit, prHead,
            diffExpected, mergeCommitPossible, allowFetch, firstParent);

    private static ChangeRange Resolve(ChangeRequest request) =>
        Source.Resolve(request, Token) ?? throw new InvalidOperationException("No range.");

    private static ChangeSet Load(ChangeRequest request, ClassificationOptions? options = null) =>
        Source.Load(request, Resolve(request), options ?? FileClassifierTests.Options(), Token);

    private static ChangeSetException Fails(ChangeRequest request)
    {
        ChangeSetException error = Assert.Throws<ChangeSetException>(() => Source.Resolve(request, Token));
        Assert.Equal(DiagnosticCodes.DiffBaseNotFound, error.Diagnostic.Code);
        return error;
    }

    private static ChangedFile File(ChangeSet set, string path) => Assert.Single(set.Files, f => f.File.Path == path);

    private static string Lines(string prefix, int count) =>
        string.Concat(Enumerable.Range(1, count).Select(i => string.Create(CultureInfo.InvariantCulture, $"    // {prefix} line {i}\n")));

    private static string TestClass(string name, string extra = "") =>
        $"namespace Acme.Tests;\n\npublic class {name}\n{{\n{Lines(name, 20)}{extra}}}\n";

    // ---- Listing and contents (§5, §7) ----

    [Fact]
    public void RenamesAndDeletesAreListed()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string @base = repo.Commit(
            "base",
            ("tests/Cart/CartTests.cs", TestClass("CartTests")),
            ("tests/Cart/OldTests.cs", TestClass("OldTests")),
            ("src/Cart.cs", "public class Cart {}\n"));
        repo.Run("mv", "tests/Cart/CartTests.cs", "tests/Cart/BasketTests.cs");
        repo.Run("rm", "-q", "tests/Cart/OldTests.cs");
        repo.Write("tests/Cart/BasketTests.cs", TestClass("CartTests", "    // added\n"));
        repo.Write("src/Cart.cs", "public class Cart { }\n");
        string head = repo.Commit("change");

        ChangeSet set = Load(Request(repo, explicitBase: @base, diffExpected: false));

        Assert.Equal(BaseSource.Explicit, set.Range.Source);
        Assert.Equal((@base, @base, head), (set.Range.BaseSha, set.Range.MergeBaseSha, set.Range.HeadSha));
        Assert.Equal(["src/Cart.cs", "tests/Cart/BasketTests.cs", "tests/Cart/OldTests.cs"], set.Files.Select(f => f.File.Path));

        ChangedFile renamed = File(set, "tests/Cart/BasketTests.cs");
        Assert.Equal(FileChangeStatus.Renamed, renamed.File.Status);
        Assert.Equal("tests/Cart/CartTests.cs", renamed.File.OldPath);
        Assert.Equal(FileRole.Test, renamed.Role);
        Assert.Contains("// added", renamed.File.NewText, StringComparison.Ordinal);
        Assert.DoesNotContain("// added", renamed.File.OldText, StringComparison.Ordinal);
        Assert.False(renamed.File.SameContent);

        ChangedFile deleted = File(set, "tests/Cart/OldTests.cs");
        Assert.Equal(FileChangeStatus.Deleted, deleted.File.Status);
        Assert.Equal(TestClass("OldTests"), deleted.File.OldText);
        Assert.Null(deleted.File.NewText);

        ChangedFile production = File(set, "src/Cart.cs");
        Assert.Equal((FileChangeStatus.Modified, FileRole.Production), (production.File.Status, production.Role));
        Assert.Equal("public class Cart { }\n", production.File.NewText);
        Assert.False(set.HasUncommitted);
    }

    [Fact]
    public void AnExactRenameIsSameContent()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string @base = repo.Commit("base", ("tests/ATests.cs", TestClass("ATests")));
        repo.Run("mv", "tests/ATests.cs", "tests/BTests.cs");
        repo.Commit("move");

        ChangedFile moved = Assert.Single(Load(Request(repo, explicitBase: @base, diffExpected: false)).Files);

        Assert.Equal(FileChangeStatus.Renamed, moved.File.Status);
        Assert.True(moved.File.SameContent);
        Assert.Equal(moved.File.OldText, moved.File.NewText);
    }

    [Fact]
    public void ABinaryFileHasNoText()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.WriteBytes("tests/DataTests.cs", [.. "class DataTests {}\n"u8, 0x00, 0x01]);
        string @base = repo.Commit("base");
        repo.WriteBytes("tests/DataTests.cs", [.. "class DataTests { }\n"u8, 0x00, 0x02]);
        repo.Commit("change");

        ChangedFile file = Assert.Single(Load(Request(repo, explicitBase: @base, diffExpected: false)).Files);

        Assert.Equal((ContentOmitted?)ContentOmitted.Binary, file.File.Omitted);
        Assert.Equal((OmittedSides?)OmittedSides.Both, file.File.OmittedSides);
        Assert.Null(file.File.OldText);
        Assert.Null(file.File.NewText);
    }

    [Fact]
    public void ALargeFileIsTooLargeOnItsSideOnly()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string small = TestClass("BigTests");
        string @base = repo.Commit("base", ("tests/BigTests.cs", small));
        string padding = new StringBuilder().Insert(0, "// padding padding padding padding padding padding padding\n", 20_000).ToString();
        repo.Commit("pad", ("tests/BigTests.cs", small + padding));

        ChangedFile file = Assert.Single(Load(Request(repo, explicitBase: @base, diffExpected: false)).Files);

        Assert.Equal((ContentOmitted?)ContentOmitted.TooLarge, file.File.Omitted);
        Assert.Equal((OmittedSides?)OmittedSides.New, file.File.OmittedSides);
        Assert.Equal(small, file.File.OldText);
        Assert.Null(file.File.NewText);
    }

    [Fact]
    public void TheFileCapKeepsChangedTestsFirst()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string @base = repo.Commit(
            "base",
            ("tests/zz/ZTests.cs", TestClass("ZTests")),
            ("src/Prices.cs", "public class Prices {}\n"));
        for (int i = 0; i < GitChangeSource.FileCap; i++)
        {
            string name = string.Create(CultureInfo.InvariantCulture, $"G{i:000}Tests");
            repo.Write($"tests/gen/{name}.cs", TestClass(name));
        }

        repo.Write("tests/zz/ZTests.cs", TestClass("ZTests", "    // weakened\n"));
        repo.Write("src/Prices.cs", "public class Prices { }\n");
        repo.Commit("generate");

        ChangeSet set = Load(Request(repo, explicitBase: @base, diffExpected: false));

        Assert.Contains("// weakened", File(set, "tests/zz/ZTests.cs").File.NewText, StringComparison.Ordinal);
        Assert.NotNull(File(set, "tests/gen/G498Tests.cs").File.NewText);
        ChangedFile capped = File(set, "tests/gen/G499Tests.cs");
        Assert.Equal((ContentOmitted?)ContentOmitted.FileCap, capped.File.Omitted);
        Assert.Equal((OmittedSides?)OmittedSides.Both, capped.File.OmittedSides);
        Assert.Null(capped.File.NewText);
        Assert.Equal((ContentOmitted?)ContentOmitted.FileCap, File(set, "src/Prices.cs").File.Omitted);

        Diagnostic skipped = Assert.Single(set.Diagnostics);
        Assert.Equal(DiagnosticCodes.ChangedFilesSkipped, skipped.Code);
        Assert.Contains("src/Prices.cs", skipped.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ACrlfCheckoutMatchesItsLfBlob()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string @base = repo.Commit("base", ("tests/LineTests.cs", "class LineTests\n{\n}\n"));
        repo.Commit("crlf", ("tests/LineTests.cs", "class LineTests\r\n{\r\n    // more\r\n}\r\n"));

        ChangedFile file = Assert.Single(Load(Request(repo, explicitBase: @base, diffExpected: false)).Files);

        Assert.Equal("class LineTests\n{\n}\n", file.File.OldText);
        Assert.Equal("class LineTests\n{\n    // more\n}\n", file.File.NewText);
    }

    [Fact]
    public void ProductionInOtherLanguagesHasNoText()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string @base = repo.Commit("base", ("src/app.py", "x = 1\n"), ("src/App.cs", "class App {}\n"), (".github/workflows/ci.yml", "on: push\n"));
        repo.Commit("change", ("src/app.py", "x = 2\n"), ("src/App.cs", "class App { }\n"), (".github/workflows/ci.yml", "on: pull_request\n"));

        ChangeSet set = Load(Request(repo, explicitBase: @base, diffExpected: false));

        ChangedFile python = File(set, "src/app.py");
        Assert.Equal(FileRole.Production, python.Role);
        Assert.Equal((ContentOmitted?)ContentOmitted.NotNeeded, python.File.Omitted);
        Assert.Equal((OmittedSides?)OmittedSides.Both, python.File.OmittedSides);
        Assert.Null(python.File.OldText);
        Assert.Equal("class App { }\n", File(set, "src/App.cs").File.NewText);
        Assert.Equal("on: pull_request\n", File(set, ".github/workflows/ci.yml").File.NewText);
    }

    [Fact]
    public void GlobTestsInOtherLanguagesHaveNoText()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string @base = repo.Commit("base", ("qa/check.py", "assert True\n"));
        repo.Commit("change", ("qa/check.py", "pass\n"));

        ChangedFile file = Assert.Single(Load(Request(repo, explicitBase: @base, diffExpected: false), FileClassifierTests.Options(tests: ["qa/**"])).Files);

        Assert.Equal(FileRole.Test, file.Role);
        Assert.Equal((ContentOmitted?)ContentOmitted.NotNeeded, file.File.Omitted);
        Assert.Null(file.File.NewText);
    }

    [Fact]
    public void ACopyIsAnAdd()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string @base = repo.Commit("base", ("tests/ATests.cs", TestClass("ATests")));
        repo.Commit("copy", ("tests/BTests.cs", TestClass("ATests")));

        ChangedFile copy = Assert.Single(Load(Request(repo, explicitBase: @base, diffExpected: false)).Files);

        Assert.Equal("tests/BTests.cs", copy.File.Path);
        Assert.Equal(FileChangeStatus.Added, copy.File.Status);
        Assert.Null(copy.File.OldPath);
        Assert.Null(copy.File.OldText);
    }

    [Fact]
    public void ExternalDiffAndTextconvNeverRun()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string marker = Path.Combine(repo.Root, "ran.txt").Replace('\\', '/');
        repo.Run("config", "diff.external", $"echo ran >> \"{marker}\"; true");
        repo.Run("config", "diff.cstext.textconv", $"echo ran >> \"{marker}\"; cat");
        string @base = repo.Commit("base", (".gitattributes", "*.cs diff=cstext\n"), ("tests/ATests.cs", TestClass("ATests")));
        string head = repo.Commit("change", ("tests/ATests.cs", TestClass("ATests", "    // x\n")));

        // The repo's config does run them for a porcelain diff.
        repo.Run("diff", @base, head);
        Assert.True(System.IO.File.Exists(marker));
        System.IO.File.Delete(marker);

        Load(Request(repo, explicitBase: @base, diffExpected: false));

        Assert.False(System.IO.File.Exists(marker));
    }

    // ---- The base (§3, §4) ----

    [Fact]
    public void APushRunWithoutABaseHasNoChangeSet()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit("one", ("a.txt", "a\n"));

        Assert.Null(Source.Resolve(Request(repo, diffExpected: false, mergeCommitPossible: false), Token));
    }

    [Fact]
    public void APrRunWithoutABaseIsXPD024()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit("one", ("a.txt", "a\n"));

        ChangeSetException error = Fails(Request(repo));

        Assert.Contains("--base", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ABadBaseIsXPD024()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit("one", ("a.txt", "a\n"));

        Fails(Request(repo, explicitBase: "no-such-branch"));
        Fails(Request(repo, explicitBase: "HEAD:a.txt"));
    }

    [Fact]
    public void ABaseStartingWithADashIsNotAnOption()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit("one", ("a.txt", "a\n"));
        string marker = Path.Combine(repo.Root, "written.txt");

        Fails(Request(repo, explicitBase: "--output=" + marker));

        Assert.False(System.IO.File.Exists(marker));
    }

    [Fact]
    public void AnExplicitShaBaseIsFetchedInCi()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        string first = origin.Commit("one", ("a.txt", "1\n"));
        origin.Commit("two", ("a.txt", "2\n"));
        string head = origin.Commit("three", ("a.txt", "3\n"));
        using TempGitRepo clone = TempGitRepo.ShallowCloneOf(origin, head);

        Fails(Request(clone, explicitBase: first, diffExpected: false, allowFetch: false));
        ChangeRange range = Resolve(Request(clone, explicitBase: first, diffExpected: false));

        Assert.Equal(first, range.BaseSha);
        Assert.Equal(first, range.MergeBaseSha);
        Assert.True(clone.Has(first));
    }

    [Fact]
    public void AnExplicitRefBaseIsNeverFetched()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        string root = origin.Commit("one", ("a.txt", "1\n"));
        origin.Run("branch", "other", root);
        string head = origin.Commit("two", ("a.txt", "2\n"));
        using TempGitRepo clone = TempGitRepo.ShallowCloneOf(origin, head);

        Fails(Request(clone, explicitBase: "origin/other", diffExpected: false));

        Assert.False(clone.TryRun(null, "rev-parse", "--verify", "--quiet", "refs/remotes/origin/other").Succeeded);
    }

    [Fact]
    public void AMissingBaseIsFetchedOnce()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        string root = origin.Commit("one", ("a.txt", "1\n"));
        string head = origin.Commit("two", ("tests/ATests.cs", TestClass("ATests")));
        using TempGitRepo clone = TempGitRepo.ShallowCloneOf(origin, head);
        Assert.False(clone.Has(root));

        ChangeRange range = Resolve(Request(clone, diffBaseSha: root, mergeCommitPossible: false));

        Assert.Equal(BaseSource.DiffBaseSha, range.Source);
        Assert.Equal(root, range.MergeBaseSha);
        Assert.Equal(1, range.DeepenRounds);
    }

    [Fact]
    public void ARefOnlyDiffBaseIsFetchedByBranchName()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        string root = origin.Commit("one", ("a.txt", "1\n"));
        origin.Run("checkout", "-q", "-b", "feature");
        string head = origin.Commit("two", ("a.txt", "2\n"));
        using TempGitRepo clone = TempGitRepo.ShallowCloneOf(origin, head);

        ChangeRange range = Resolve(Request(clone, diffBaseRef: "main", mergeCommitPossible: false));

        Assert.Equal(BaseSource.DiffBaseRef, range.Source);
        Assert.Equal("origin/main", range.BaseRef);
        Assert.Equal((root, root), (range.BaseSha, range.MergeBaseSha));
    }

    [Fact]
    public void AShallowCloneIsDeepenedUntilTheMergeBase()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        string fork = origin.Commit("fork", ("tests/ATests.cs", TestClass("ATests")));
        origin.Run("checkout", "-q", "-b", "feature");
        origin.Commit("f1", ("tests/ATests.cs", TestClass("ATests", "    // 1\n")));
        string feature = origin.Commit("f2", ("tests/ATests.cs", TestClass("ATests", "    // 2\n")));
        string main = origin.Chain("main", fork, 150);
        using TempGitRepo clone = TempGitRepo.ShallowCloneOf(origin, feature);

        ChangeSet set = Load(Request(clone, diffBaseSha: main, mergeCommitPossible: false));

        Assert.Equal(fork, set.Range.MergeBaseSha);
        Assert.Equal(2, set.Range.DeepenRounds);
        Assert.Equal("tests/ATests.cs", Assert.Single(set.Files).File.Path);
        Assert.Equal(["f1", "f2"], set.Commits.Select(c => c.Message));
        Assert.True(set.CommitsComplete);
    }

    [Fact]
    public void DeepeningStopsAfterThreeRounds()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        string fork = origin.Commit("fork", ("a.txt", "a\n"));
        origin.Run("checkout", "-q", "-b", "feature");
        string feature = origin.Commit("f1", ("b.txt", "b\n"));
        string main = origin.Chain("main", fork, 2_300);
        using TempGitRepo clone = TempGitRepo.ShallowCloneOf(origin, feature);

        ChangeSetException error = Fails(Request(clone, diffBaseSha: main, mergeCommitPossible: false));

        Assert.Contains("3 times", error.Message, StringComparison.Ordinal);
        Assert.Contains("fetch-depth: 0", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void UnrelatedHistoriesAreXPD024WithoutFetching()
    {
        // No origin at all: a fetch would fail with another message.
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit("main", ("a.txt", "a\n"));
        repo.Run("checkout", "-q", "--orphan", "other");
        string other = repo.Commit("other", ("b.txt", "b\n"));
        repo.Run("checkout", "-q", "main");

        ChangeSetException error = Fails(Request(repo, diffBaseSha: other, mergeCommitPossible: false));

        Assert.Contains("share no history", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AShallowCloneOutsideCiIsXPD024WithoutFetching()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        string root = origin.Commit("one", ("a.txt", "1\n"));
        origin.Commit("two", ("a.txt", "2\n"));
        string head = origin.Commit("three", ("a.txt", "3\n"));
        using TempGitRepo clone = TempGitRepo.ShallowCloneOf(origin, head, depth: 2);
        clone.Run("fetch", "-q", "--depth=1", "origin", root);

        ChangeSetException error = Fails(Request(clone, diffBaseSha: root, mergeCommitPossible: false, allowFetch: false));

        Assert.Contains("never fetches", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AFullCloneNeverTurnsShallow()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        string root = origin.Commit("one", ("a.txt", "1\n"));
        string head = origin.Commit("two", ("a.txt", "2\n"));
        origin.Run("checkout", "-q", "--detach", root);
        string hidden = origin.Commit("hidden", ("c.txt", "c\n"));
        origin.Run("update-ref", "refs/pull/9/head", hidden);
        origin.Run("checkout", "-q", "main");
        using TempGitRepo clone = TempGitRepo.EmptyCloneOf(origin);
        clone.Run("fetch", "-q", "origin", "+refs/heads/*:refs/remotes/origin/*");
        clone.Run("checkout", "-q", "--detach", head);
        Assert.False(clone.Has(hidden));

        ChangeRange range = Resolve(Request(clone, diffBaseSha: hidden, mergeCommitPossible: false));

        Assert.Equal(root, range.MergeBaseSha);
        Assert.False(clone.IsShallow());
    }

    [Fact]
    public void FetchesNeverRecurseIntoSubmodules()
    {
        IReadOnlyList<string> full = GitChangeSource.FetchArguments(shallow: false, depth: null, [OtherSha]);
        IReadOnlyList<string> shallow = GitChangeSource.FetchArguments(shallow: true, depth: null, [OtherSha]);
        IReadOnlyList<string> deepen = GitChangeSource.FetchArguments(shallow: true, depth: 500, [OtherSha]);

        Assert.Equal(["fetch", "--no-tags", "--no-recurse-submodules", "--no-write-fetch-head", "origin", OtherSha], full);
        Assert.Contains("--depth=1", shallow);
        // Azure Repos refuses --deepen (Spec 048 §16).
        Assert.Contains("--depth=500", deepen);
        Assert.DoesNotContain(deepen, arg => arg.StartsWith("--deepen", StringComparison.Ordinal));
        Assert.All([full, shallow, deepen], args => Assert.Contains("--no-recurse-submodules", args));
    }

    [Fact]
    public void AnAuthFailureHintsAtCredentials()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        string root = origin.Commit("one", ("a.txt", "1\n"));
        string head = origin.Commit("two", ("a.txt", "2\n"));
        using TempGitRepo clone = TempGitRepo.ShallowCloneOf(origin, head);

        // An ssh remote whose "ssh" refuses the key, as a checkout without credentials does.
        clone.Run("remote", "set-url", "origin", "ssh://git@example.invalid/acme/shop.git");
        clone.Run("config", "ssh.variant", "ssh");
        clone.Run("config", "core.sshCommand", "sh -c 'echo \"git@example.invalid: Permission denied (publickey).\" >&2; exit 255'");

        ChangeSetException error = Fails(Request(clone, diffBaseSha: root, mergeCommitPossible: false));

        Assert.Contains("persist-credentials: true", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ADepthOneMergeCheckoutUsesItsFirstParent()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        string root = origin.Commit("root", ("tests/CartTests.cs", TestClass("CartTests")));
        origin.Run("checkout", "-q", "-b", "feature");
        string prHead = origin.Commit("weaken", ("tests/CartTests.cs", TestClass("CartTests", "    // weakened\n")));
        string target = origin.Chain("main", root, 5);
        string merge = origin.ProviderMerge(target, prHead);
        using TempGitRepo clone = TempGitRepo.ShallowCloneOf(origin, merge);

        // DiffBase is older than the target tip: diffing from it would list the target's own commits.
        ChangeSet set = Load(Request(clone, diffBaseSha: root, providerCommit: merge, prHead: prHead));

        Assert.Equal(BaseSource.ProviderMergeCommit, set.Range.Source);
        Assert.Equal((target, target, merge), (set.Range.BaseSha, set.Range.MergeBaseSha, set.Range.HeadSha));
        Assert.Equal("tests/CartTests.cs", Assert.Single(set.Files).File.Path);
        Assert.Empty(set.Diagnostics);
    }

    [Fact]
    public void ADepthOneMergeCheckoutListsOnlyThePrCommits()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        string root = origin.Commit("root", ("tests/CartTests.cs", TestClass("CartTests")));
        origin.Run("checkout", "-q", "-b", "feature");
        origin.Commit("pr one", ("tests/CartTests.cs", TestClass("CartTests", "    // 1\n")));
        string prHead = origin.Commit("pr two", ("tests/CartTests.cs", TestClass("CartTests", "    // 2\n")));
        string target = origin.Chain("main", root, 300);
        string merge = origin.ProviderMerge(target, prHead);
        using TempGitRepo clone = TempGitRepo.ShallowCloneOf(origin, merge);

        ChangeSet set = Load(Request(clone, providerCommit: merge, prHead: prHead));

        Assert.Equal(["pr one", "pr two"], set.Commits.Select(c => c.Message));
        Assert.True(set.CommitsComplete);
        Assert.InRange(set.Range.DeepenRounds, 1, GitChangeSource.MaxDeepenRounds);
    }

    [Fact]
    public void AFirstParentRequestNeedsNoMergeBase()
    {
        using TempGitRepo origin = TempGitRepo.Init();
        origin.Commit("one", ("a.txt", "1\n"));
        string parent = origin.Commit("two", ("a.txt", "2\n"));
        string head = origin.Commit("three", ("tests/ATests.cs", TestClass("ATests")));
        using TempGitRepo clone = TempGitRepo.ShallowCloneOf(origin, head);

        ChangeSet set = Load(Request(clone, diffExpected: false, firstParent: true));

        Assert.Equal(BaseSource.FirstParent, set.Range.Source);
        Assert.Equal((parent, parent, 0), (set.Range.BaseSha, set.Range.MergeBaseSha, set.Range.DeepenRounds));
        Assert.Equal("tests/ATests.cs", Assert.Single(set.Files).File.Path);
    }

    [Fact]
    public void ARootCommitHasNoFirstParent()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit("root", ("a.txt", "1\n"));

        Fails(Request(repo, diffExpected: false, firstParent: true));
    }

    // ---- HEAD check (§4.4) ----

    [Fact]
    public void AHeadMismatchIsXPD023AndHeadWins()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string @base = repo.Commit("base", ("a.txt", "1\n"));
        string head = repo.Commit("head", ("a.txt", "2\n"));

        ChangeSet set = Load(Request(repo, diffBaseSha: @base, providerCommit: OtherSha, mergeCommitPossible: false));

        Assert.Equal(head, set.Range.HeadSha);
        Diagnostic mismatch = Assert.Single(set.Diagnostics);
        Assert.Equal(DiagnosticCodes.HeadMismatch, mismatch.Code);
        Assert.Contains(head, mismatch.Message, StringComparison.Ordinal);
        Assert.Contains(OtherSha, mismatch.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void APrHeadCheckoutGivesNoXPD023()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string @base = repo.Commit("base", ("a.txt", "1\n"));
        string head = repo.Commit("head", ("a.txt", "2\n"));

        ChangeRange range = Resolve(Request(repo, diffBaseSha: @base, providerCommit: OtherSha, prHead: head));

        Assert.Empty(range.Diagnostics);
    }

    [Fact]
    public void APullRequestTargetBaseCheckoutIsXPD023()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string @base = repo.Commit("base", ("a.txt", "1\n"));
        repo.Run("checkout", "-q", "-b", "feature");
        string prHead = repo.Commit("pr", ("a.txt", "2\n"));
        repo.Run("checkout", "-q", "main");

        ChangeRange range = Resolve(Request(repo, diffBaseSha: @base, prHead: prHead));

        Assert.Equal(DiagnosticCodes.HeadMismatch, Assert.Single(range.Diagnostics).Code);
        Assert.Equal(@base, range.HeadSha);
    }

    // ---- Commits (§8) ----

    [Fact]
    public void CommitMessagesComeOldestFirstWithoutMerges()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        repo.Commit("root", ("a.txt", "1\n"));
        repo.Run("checkout", "-q", "-b", "feature");
        repo.Commit("first\n\nCo-authored-by: Bo <Bo@Example.com>\n", ("b.txt", "1\n"));
        repo.Run("checkout", "-q", "main");
        repo.Commit("target work", ("c.txt", "1\n"));
        repo.Run("checkout", "-q", "feature");
        repo.Run("merge", "-q", "--no-ff", "--no-edit", "-m", "Merge main into feature", "main");
        repo.Commit("second", ("b.txt", "2\n"));

        ChangeSet set = Load(Request(repo, explicitBase: "main", diffExpected: false));

        Assert.Equal(["first\n\nCo-authored-by: Bo <Bo@Example.com>", "second"], set.Commits.Select(c => c.Message));
        Assert.Equal("ada@example.com", set.Commits[0].AuthorEmail);
        Assert.Equal("cy@example.com", set.Commits[0].CommitterEmail);
        Assert.Equal(["bo@example.com"], set.Commits[0].CoAuthorEmails);
        Assert.True(set.CommitsComplete);
    }

    [Fact]
    public void AnEmptyRangeIsNeverComplete()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string head = repo.Commit("root", ("a.txt", "1\n"));

        ChangeSet set = Load(Request(repo, explicitBase: head, diffExpected: false));

        Assert.Empty(set.Commits);
        Assert.Empty(set.Files);
        Assert.False(set.CommitsComplete);
    }

    [Fact]
    public void SignaturesNeverEnterMessages()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string @base = repo.Commit("base", ("a.txt", "1\n"));
        repo.Write("a.txt", "2\n");
        repo.Run("add", "-A");
        string tree = repo.Run("write-tree");
        string raw =
            $"tree {tree}\nparent {@base}\n"
            + "author Ada Author <ada@example.com> 1767225600 +0000\n"
            + "committer Cy Committer <cy@example.com> 1767225600 +0000\n"
            + "gpgsig -----BEGIN PGP SIGNATURE-----\n \n iQEzBAABCAAdFiEEnotarealsignature\n -----END PGP SIGNATURE-----\n"
            + "\nsigned change\n";
        string signed = repo.Run(Encoding.UTF8.GetBytes(raw), "hash-object", "-t", "commit", "-w", "--stdin");
        repo.Run("update-ref", "refs/heads/main", signed);
        repo.Run("reset", "-q", "--hard", signed);
        repo.Run("config", "log.showSignature", "true");

        ChangeSet set = Load(Request(repo, explicitBase: @base, diffExpected: false));

        Assert.Equal(["signed change"], set.Commits.Select(c => c.Message));
    }

    // ---- ReadFile ----

    [Fact]
    public void ReadFileTellsAMissingFileFromAMissingCommit()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        string head = repo.Commit("config", (".xping.yml", "version: 1\r\n"), ("nested/[x].yml", "nested\n"));

        Assert.Equal("version: 1\n", Source.ReadFile(repo.Root, head, ".xping.yml", allowFetch: false, Token));
        Assert.Equal("version: 1\n", Source.ReadFile(repo.Root, head, ".xping.yml", allowFetch: true, Token));
        Assert.Equal("nested\n", Source.ReadFile(repo.Root, head, "nested/[x].yml", allowFetch: false, Token));
        Assert.Null(Source.ReadFile(repo.Root, head, "missing.yml", allowFetch: false, Token));
        Assert.Null(Source.ReadFile(repo.Root, head, "nested", allowFetch: false, Token));
        ChangeSetException error = Assert.Throws<ChangeSetException>(() => Source.ReadFile(repo.Root, OtherSha, ".xping.yml", allowFetch: false, Token));
        Assert.Equal(DiagnosticCodes.DiffBaseNotFound, error.Diagnostic.Code);
    }

    [Fact]
    public void NotAGitRepoIsXPD024()
    {
        string folder = Path.Combine(Path.GetTempPath(), "xping-nogit-" + Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(folder);
        try
        {
            ChangeRequest request = new(folder, ChangeMode.Commits, "HEAD", null, null, null, null, null, false, false, false);

            ChangeSetException error = Assert.Throws<ChangeSetException>(() => Source.Resolve(request, Token));

            Assert.Equal(DiagnosticCodes.DiffBaseNotFound, error.Diagnostic.Code);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact(Explicit = true)]
    public void AFortyFileDiffLoadsWithinASecond()
    {
        using TempGitRepo repo = TempGitRepo.Init();
        for (int i = 0; i < 40; i++)
            repo.Write(string.Create(CultureInfo.InvariantCulture, $"tests/F{i}Tests.cs"), TestClass("F" + i.ToString(CultureInfo.InvariantCulture)));
        string @base = repo.Commit("base");
        for (int i = 0; i < 40; i++)
            repo.Write(string.Create(CultureInfo.InvariantCulture, $"tests/F{i}Tests.cs"), TestClass("F" + i.ToString(CultureInfo.InvariantCulture), "    // x\n"));
        repo.Commit("change");

        Stopwatch timer = Stopwatch.StartNew();
        ChangeSet set = Load(Request(repo, explicitBase: @base, diffExpected: false));
        timer.Stop();

        Assert.Equal(40, set.Files.Count);
        Assert.True(timer.Elapsed < TimeSpan.FromSeconds(1), $"Took {timer.Elapsed}.");
    }
}
