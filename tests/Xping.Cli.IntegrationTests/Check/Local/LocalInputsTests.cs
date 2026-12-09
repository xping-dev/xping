// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Microsoft.Extensions.Logging.Abstractions;
using Xping.Cli.Check;
using Xping.Core.Changes;
using Xping.Core.Facts;
using Xping.Core.Git;
using Xping.Core.Rules.Inputs;
using Xping.Testing;

namespace Xping.Cli.IntegrationTests.Check.Local;

/// <summary>
/// The inputs <c>check --local</c> reads from disk and git beside the diff: the edit times for
/// XPD054 (Spec 039 §6 step 1) and the base's fetch time (§7.1).
/// </summary>
public sealed class LocalInputsTests
{
    private const string Url = "https://example.test/acme/shop.git";
    private const string Written = "https://example.test/acme/shop";

    private static readonly DateTimeOffset T1 = new(2026, 11, 20, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset T2 = new(2026, 11, 25, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset T3 = new(2026, 11, 29, 8, 14, 3, TimeSpan.Zero);

    private static readonly string CSharp = FileClassifier.LanguageOf("a.cs");

    // ---- Edit times ----

    private static ChangedFile Changed(string path, FileRole role, FileChangeStatus status = FileChangeStatus.Modified) =>
        new(new SourceFilePair(path, null, status, FileClassifier.LanguageOf(path), "old", "new"), role);

    [Fact]
    public void OnlyTestAndProductionFilesInAnalyzedLanguagesAreTimed()
    {
        using TempDirectory root = new();
        string[] paths = ["tests/CartTests.cs", "src/Cart.cs", "src/cart.rb", "docs/README.md", ".xping.yml", "tests/Snapshot.verified.txt"];
        foreach (string path in paths)
            root.Write(path, "text");
        DateTime modified = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Path.Combine(root.Path, "tests/CartTests.cs"), modified);

        IReadOnlyList<ChangedFileTime> edits = ChangedFileTimes.Read(
            root.Path,
            [
                Changed("tests/CartTests.cs", FileRole.Test),
                Changed("src/Cart.cs", FileRole.Production),
                Changed("src/cart.rb", FileRole.Production),
                Changed("docs/README.md", FileRole.Other),
                Changed(".xping.yml", FileRole.Other),
                Changed("tests/Snapshot.verified.txt", FileRole.Snapshot),
                Changed("src/Gone.cs", FileRole.Production, FileChangeStatus.Deleted),
            ],
            new HashSet<string>([CSharp], StringComparer.Ordinal),
            NullLogger.Instance);

        Assert.Equal(["tests/CartTests.cs", "src/Cart.cs"], edits.Select(edit => edit.Path));
        Assert.Equal(new ChangedFileTime("tests/CartTests.cs", true, new DateTimeOffset(modified)), edits[0]);
        Assert.False(edits[1].IsTest);
    }

    [Fact]
    public void AFileMissingOnDiskIsSkipped()
    {
        using TempDirectory root = new();
        root.Write("src/Cart.cs", "text");

        // Deleted but not staged, or outside a sparse checkout: the change set still has its head side.
        IReadOnlyList<ChangedFileTime> edits = ChangedFileTimes.Read(
            root.Path,
            [Changed("tests/CartTests.cs", FileRole.Test), Changed("src/Cart.cs", FileRole.Production)],
            new HashSet<string>([CSharp], StringComparer.Ordinal),
            NullLogger.Instance);

        Assert.Equal("src/Cart.cs", Assert.Single(edits).Path);
    }

    // ---- fetchedAt ----

    /// <summary>A repo whose <c>origin</c> is <paramref name="url"/>, with <c>origin/main</c> and no reflog for it.</summary>
    private static TempGitRepo Repo(string url = Url, string? refspec = null)
    {
        TempGitRepo repo = TempGitRepo.Init();
        string sha = repo.Commit("a", ("a.txt", "a\n"));
        repo.Run("remote", "add", "origin", url);
        if (refspec is not null)
            repo.Run("config", "remote.origin.fetch", refspec);
        repo.Run("-c", "core.logAllRefUpdates=false", "update-ref", "refs/remotes/origin/main", sha);
        repo.Run("-c", "core.logAllRefUpdates=false", "symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/main");
        return repo;
    }

    // A reflog in git's form, oldest entry first.
    private static void Log(TempGitRepo repo, string reference, params (DateTimeOffset At, string Message)[] entries)
    {
        string sha = repo.Run("rev-parse", "HEAD");
        string zero = new('0', sha.Length);
        string path = Path.Combine(repo.Root, ".git", "logs", reference);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(
            path,
            string.Concat(entries.Select((entry, i) => string.Create(
                CultureInfo.InvariantCulture,
                $"{(i == 0 ? zero : sha)} {sha} Cy Committer <cy@example.com> {entry.At.ToUnixTimeSeconds()} +0000\t{entry.Message}\n"))));
    }

    // FETCH_HEAD as git writes it: one line per fetched branch.
    private static void FetchHead(TempGitRepo repo, DateTimeOffset at, params string[] sources)
    {
        string sha = repo.Run("rev-parse", "HEAD");
        string path = Path.Combine(repo.Root, ".git", "FETCH_HEAD");
        File.WriteAllText(path, string.Concat(sources.Select((source, i) => $"{sha}\t{(i == 0 ? string.Empty : "not-for-merge")}\t{source}\n")));
        File.SetLastWriteTimeUtc(path, at.UtcDateTime);
    }

    private static DateTimeOffset? Read(TempGitRepo repo, string input = "origin/main") =>
        BaseFreshness.Read(new GitRunner(), repo.Root, input, TestContext.Current.CancellationToken);

    [Fact]
    public void FetchedAtComesFromTheReflogOrFetchHead()
    {
        // No reflog, no FETCH_HEAD.
        using (TempGitRepo repo = Repo())
            Assert.Null(Read(repo));

        // The ref's newest reflog entry.
        using (TempGitRepo repo = Repo())
        {
            Log(repo, "refs/remotes/origin/main", (T1, "fetch: fast-forward"), (T2, "fetch: fast-forward"));
            Assert.Equal(T2, Read(repo));

            // Only a remote-tracking ref has an age.
            Assert.Null(Read(repo, "main"));
            Assert.Null(Read(repo, repo.Run("rev-parse", "HEAD")));
        }

        // A fresh clone logs only origin/HEAD; git remote set-head after it moves nothing.
        using (TempGitRepo repo = Repo())
        {
            Log(repo, "refs/remotes/origin/HEAD", (T1, "clone: from " + Url));
            Assert.Equal(T1, Read(repo));

            Log(repo, "refs/remotes/origin/HEAD", (T1, "clone: from " + Url), (T2, "remote set-head"));
            Assert.Equal(T1, Read(repo));
        }

        // A newer FETCH_HEAD that lists main from origin; not another branch, nor another remote's URL.
        using (TempGitRepo repo = Repo())
        {
            Log(repo, "refs/remotes/origin/main", (T1, "fetch: fast-forward"));
            FetchHead(repo, T3, $"branch 'develop' of {Written}", "branch 'main' of https://example.test/fork/shop");
            Assert.Equal(T1, Read(repo));

            FetchHead(repo, T3, $"branch 'develop' of {Written}", $"branch 'main' of {Written}");
            Assert.Equal(T3, Read(repo));
        }

        // The remote's URL as git writes it: no user part, no trailing .git or slash, insteadOf applied.
        (string Url, string Written)[] urls =
        [
            ("git@example.test:acme/shop.git", "example.test:acme/shop"),
            ("https://bot:secret@example.test/acme/shop.git/", Written),
            ("ex:acme/shop", Written),
        ];
        foreach ((string url, string written) in urls)
        {
            using TempGitRepo repo = Repo(url);
            repo.Run("config", "url.https://example.test/.insteadOf", "ex:");
            Log(repo, "refs/remotes/origin/main", (T1, "fetch: fast-forward"));
            FetchHead(repo, T3, $"branch 'main' of {written}");
            Assert.Equal(T3, Read(repo));
        }

        // FETCH_HEAD counts only under the default mapping.
        using (TempGitRepo repo = Repo(refspec: "+refs/heads/main:refs/remotes/origin/main"))
        {
            Log(repo, "refs/remotes/origin/main", (T1, "fetch: fast-forward"));
            FetchHead(repo, T3, $"branch 'main' of {Written}");
            Assert.Equal(T1, Read(repo));
        }
    }
}
