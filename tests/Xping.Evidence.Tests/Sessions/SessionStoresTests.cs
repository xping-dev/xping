// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Evidence.Sessions;
using Xping.Session.Store.Internals;

namespace Xping.Evidence.Tests.Sessions;

/// <summary>Finding the store and telling a store from other directories (Spec 022 §6, §8, §13 Store discovery).</summary>
public sealed class SessionStoresTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("xping-find-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // Stands in for the user's local application data, so no test touches the real profile.
    private string Profile => Path.Combine(_root, "profile");

    private string? Find(string start, string? explicitStore = null) => SessionStores.Find(start, explicitStore, Profile);

    private string Repository()
    {
        string repo = Path.Combine(_root, "repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        Directory.CreateDirectory(Path.Combine(repo, "src", "Shop"));
        return repo;
    }

    private static string Store(string storeRoot) => Directory.CreateDirectory(Path.Combine(storeRoot, "sessions")).FullName;

    private string Fallback(string key) => Store(LocalStorePathResolver.ProfileFallback(key, Profile)!);

    private static void Session(string sessions, DateTime nameTime) =>
        File.WriteAllBytes(Path.Combine(sessions, SessionFileName.Build(nameTime, Guid.NewGuid(), [])), [0x1f, 0x8b]);

    [Fact]
    public void XpingLocalStoreWins()
    {
        string repo = Repository();
        Store(Path.Combine(repo, ".xping"));
        string named = Store(Path.Combine(_root, "ci-store"));

        Assert.Equal(named, Find(repo, Path.Combine(_root, "ci-store")));
    }

    [Fact]
    public void AMissingNamedStoreIsNotReplaced()
    {
        string repo = Repository();
        Store(Path.Combine(repo, ".xping"));

        Assert.Equal(Path.Combine(_root, "nowhere", "sessions"), Find(repo, Path.Combine(_root, "nowhere")));
    }

    [Fact]
    public void ABlankNamedStoreIsNoName()
    {
        string repo = Repository();
        string sessions = Store(Path.Combine(repo, ".xping"));

        Assert.Equal(sessions, Find(repo, "  "));
    }

    [Fact]
    public void ARelativeNamedStoreIsAnchoredAtTheStartDirectory()
    {
        // No root and no project: the start directory, never where the process started.
        string start = Directory.CreateDirectory(Path.Combine(_root, "plain")).FullName;
        Assert.Equal(Path.Combine(start, "store", "sessions"), Find(start, "store"));

        // Under a repository, its root, wherever in it the command starts.
        string repo = Repository();
        Assert.Equal(Path.Combine(repo, "store", "sessions"), Find(Path.Combine(repo, "src", "Shop"), "store"));
    }

    [Fact]
    public void TheRepositoryStoreIsFound()
    {
        string repo = Repository();
        string sessions = Store(Path.Combine(repo, ".xping"));

        Assert.Equal(sessions, Find(Path.Combine(repo, "src", "Shop")));
    }

    [Fact]
    public void TheProfileFallbackIsFoundWhenTheRepositoryHasNone()
    {
        string repo = Repository();
        string fallback = Fallback(repo);

        Assert.Equal(fallback, Find(Path.Combine(repo, "src")));
    }

    [Fact]
    public void TheNewerOfTheRepositoryAndProfileStoresWins()
    {
        string repo = Repository();
        string repository = Store(Path.Combine(repo, ".xping"));
        string fallback = Fallback(repo);
        var noon = new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc);

        Session(repository, noon);
        Session(fallback, noon);
        Assert.Equal(repository, Find(repo)); // a tie: the repository's

        Session(fallback, noon.AddMinutes(1));
        Assert.Equal(fallback, Find(repo));

        Session(repository, noon.AddMinutes(2));
        Assert.Equal(repository, Find(repo));
    }

    [Fact]
    public void WithoutARootTheProfileFallbackIsKeyedByTheProjectDirectory()
    {
        string project = Directory.CreateDirectory(Path.Combine(_root, "Shop.Tests")).FullName;
        File.WriteAllText(Path.Combine(project, "Shop.Tests.csproj"), "<Project />");
        string output = Directory.CreateDirectory(Path.Combine(project, "bin", "Debug", "net10.0")).FullName;
        string fallback = Fallback(project);

        // The SDK's start (bin/) and the CLI's (the project) find one folder.
        Assert.Equal(fallback, Find(project));
        Assert.Equal(fallback, Find(output));
    }

    [Fact]
    public void NoStoreIsNull()
    {
        Assert.Null(Find(Repository()));
        Assert.Null(Find(Directory.CreateDirectory(Path.Combine(_root, "plain")).FullName));
    }

    [Fact]
    public void FindingAStoreCreatesNothing()
    {
        string repo = Repository();
        string[] before = [.. Directory.EnumerateFileSystemEntries(_root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)];

        Assert.Null(Find(repo));
        Assert.Equal(Path.Combine(repo, "named", "sessions"), Find(repo, "named"));

        Assert.Equal(before, Directory.EnumerateFileSystemEntries(_root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ADirectoryIsAStoreOnlyAsXpingOrSessions()
    {
        string xping = Path.Combine(_root, "a", ".xping");
        string sessions = Store(xping);
        Assert.True(SessionStores.TryGetSessionsDirectory(xping + Path.DirectorySeparatorChar, out string? found));
        Assert.Equal(sessions, found);

        // A sessions folder is a store only with a session file in it.
        Assert.False(SessionStores.TryGetSessionsDirectory(sessions, out _));
        Session(sessions, new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc));
        Assert.True(SessionStores.TryGetSessionsDirectory(sessions, out found));
        Assert.Equal(sessions, found);

        // An .xping without sessions/, another name, or a path that isn't there.
        Assert.False(SessionStores.TryGetSessionsDirectory(Directory.CreateDirectory(Path.Combine(_root, "b", ".xping")).FullName, out _));
        Assert.False(SessionStores.TryGetSessionsDirectory(Path.Combine(_root, "a"), out _));
        Assert.False(SessionStores.TryGetSessionsDirectory(Path.Combine(_root, "missing", ".xping"), out _));
        Assert.False(SessionStores.TryGetSessionsDirectory("", out _));
    }

    [Fact]
    public void AResultsFolderWithASessionsSubfolderIsNotAStore()
    {
        string results = Directory.CreateDirectory(Path.Combine(_root, "results")).FullName;
        File.WriteAllText(Path.Combine(results, "junit.xml"), "<testsuites />");
        Session(Store(results), new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc));

        Assert.False(SessionStores.TryGetSessionsDirectory(results, out _));
    }

    [Fact]
    public void TheCaptureDirectoryIsNotAStore()
    {
        string capture = Directory.CreateDirectory(Path.Combine(_root, ".xping", "capture")).FullName;
        Session(capture, new DateTime(2026, 11, 30, 12, 0, 0, DateTimeKind.Utc));

        Assert.False(SessionStores.TryGetSessionsDirectory(capture, out _));
        Assert.False(SessionStores.TryGetSessionsDirectory(Path.Combine(_root, ".xping"), out _));
    }
}
