// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging.Abstractions;
using Xping.Session.Models;
using Xping.Session.Models.Builders;
using Xping.Session.Store;
using Xping.Session.Store.Internals;

namespace Xping.Session.Tests.Store;

/// <summary>
/// The public store the SDK writes through (Spec 061 §3, §7): it never throws for a storage problem.
/// </summary>
public sealed class LocalSessionStoreTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("xping-local-store-").FullName;

    public void Dispose()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            File.SetUnixFileMode(_root, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        Directory.Delete(_root, recursive: true);
    }

    public static TheoryData<string> UnusableLocations() =>
    [
        "invalid character",
        "too long",
        "read-only folder",
    ];

    [Theory]
    [MemberData(nameof(UnusableLocations))]
    public void OpeningAStoreNeverThrowsAndAnUnusableOneIsUnavailable(string location)
    {
        string? storePath = StorePathFor(location);
        if (storePath is null)
            return; // A read-only folder is a Unix permission here; Windows ACLs differ.

        LocalSessionStore store = LocalSessionStore.Open(NullLogger.Instance, _root, storePath);

        Assert.False(store.IsAvailable);
        Assert.Null(store.StorePath);
        Assert.Null(store.SessionsPath);
    }

    [Theory]
    [MemberData(nameof(UnusableLocations))]
    public void WriteReturnsFalseWhenTheStoreIsUnavailable(string location)
    {
        string? storePath = StorePathFor(location);
        if (storePath is null)
            return; // See above.

        LocalSessionStore store = LocalSessionStore.Open(NullLogger.Instance, _root, storePath);

        Assert.False(store.Write(Session()));
    }

    [Fact]
    public void AStorePathIsTrimmedAndBlankIsNone()
    {
        string repo = Path.Combine(_root, "repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        string bin = Directory.CreateDirectory(Path.Combine(repo, "tests", "bin")).FullName;
        string named = Path.Combine(_root, "named");

        // Both sides read the variable the same way, so " /x " and "/x" name one folder.
        Assert.Equal(named, LocalSessionStore.Open(startDirectory: bin, storePath: "  " + named + "\t").StorePath);
        Assert.Equal(Path.Combine(repo, ".xping-ci"), LocalSessionStore.Open(startDirectory: bin, storePath: " .xping-ci ").StorePath);

        // Blank is no store named: the repository's own.
        Assert.Equal(
            Path.Combine(repo, LocalStorePathResolver.StoreDirectoryName),
            LocalSessionStore.Open(startDirectory: bin, storePath: " \t ").StorePath);
    }

    [Fact]
    public void ASessionWrittenThroughTheStoreReadsBack()
    {
        LocalSessionStore store = LocalSessionStore.Open(NullLogger.Instance, storePath: _root);
        TestSession written = Session();

        Assert.True(store.Write(written));

        TestSession read = Assert.Single(StoredSessions.Read(store));
        Assert.Equal(written.SessionId, read.SessionId);
    }

    private string? StorePathFor(string location)
    {
        switch (location)
        {
            case "invalid character":
                return Path.Combine(_root, "bad\0name");
            case "too long":
                return Path.Combine(_root, new string('x', 5000));
            case "read-only folder":
                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
                    return null;

                File.SetUnixFileMode(_root, UnixFileMode.UserRead | UnixFileMode.UserExecute);
                return Path.Combine(_root, "store");
            default:
                throw new ArgumentOutOfRangeException(nameof(location), location, null);
        }
    }

    private static TestSession Session() =>
        new TestSessionBuilder()
            .WithStartedAt(new DateTime(2026, 8, 1, 9, 0, 0, DateTimeKind.Utc))
            .WithEndedAt(new DateTime(2026, 8, 1, 9, 1, 0, DateTimeKind.Utc))
            .Build();
}
