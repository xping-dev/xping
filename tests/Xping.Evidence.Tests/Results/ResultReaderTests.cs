// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Evidence.JUnit;
using Xping.Evidence.Results;
using Xping.Evidence.Sessions;
using Xping.Evidence.Tests.JUnit;
using Xping.Evidence.Tests.Sessions;
using Xping.Evidence.Trx;
using Xping.Testing;

namespace Xping.Evidence.Tests.Results;

/// <summary>Reading <c>--results</c> into files and sessions (Spec 023 §4, §10 <c>Xping.Evidence.Tests/Results</c>).</summary>
public sealed class ResultReaderTests : IDisposable
{
    private const string Lines = "Shop.Tests.CartTests.AddsItem passed\n";

    private readonly string _root = Directory.CreateTempSubdirectory("xping-results-").FullName;

    // Files a test made unreadable, made readable again so the tree can be deleted.
    private readonly List<string> _locked = [];

    public void Dispose()
    {
        foreach (string file in _locked)
        {
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }

        Directory.Delete(_root, recursive: true);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Minimal => File.ReadAllText(SessionSamples.PathOf("v1", "minimal.json"));

    private string Write(string relative, string content)
    {
        // Native separators throughout, as the reader gives a full path (`out/a.lines` on Windows
        // is `out\a.lines`).
        string path = Path.GetFullPath(Path.Combine(_root, relative));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private ImportContext Context() => SessionSamples.Context() with { RepositoryRoot = _root };

    private static ResultReader Reader(params IEvidenceImporter[] importers) =>
        new(importers.Length == 0 ? [new FakeSessionImporter(), new FakeLineImporter()] : importers, new SessionStoreReader(SessionSamples.Importer));

    private Task<ResultListing> ListAsync(params string[] patterns) => ListAsync(Reader(), patterns);

    private Task<ResultListing> ListAsync(ResultReader reader, params string[] patterns) =>
        reader.ListAsync(new ResultPatterns(patterns, _root, FromCommandLine: true), _root, Path.Combine(_root, "no-store"), null, Ct);

    private async Task<ResultRead> ReadAsync(params string[] patterns)
    {
        ResultReader reader = Reader();
        return await reader.ImportAsync(await ListAsync(reader, patterns), Context(), Ct);
    }

    private static string[] Codes(IEnumerable<Diagnostic> diagnostics) => [.. diagnostics.Select(d => d.Code)];

    [Fact]
    public async Task AnEmptyGlobbedFileIsXPD002()
    {
        Write("out/a.lines", string.Empty);

        ResultRead read = await ReadAsync("out/*.lines");

        Diagnostic diagnostic = Assert.Single(read.Diagnostics);
        Assert.Equal(DiagnosticCodes.InputUnreadable, diagnostic.Code);
        Assert.True(read.HasErrors);
    }

    [Fact]
    public async Task ALiteralFileIsRead()
    {
        Write("out/a.lines", Lines);

        ResultRead read = await ReadAsync("out/a.lines");

        Assert.DoesNotContain(read.Diagnostics, d => d.Severity != DiagnosticSeverity.Info);
        ResultFile file = Assert.Single(read.Files);
        Assert.Equal(new ResultFile("out/a.lines", EvidenceFormat.JUnit, ResultFileState.Imported, 1, 1), file);
        Assert.Equal(Path.Combine(_root, "out", "a.lines"), Assert.Single(read.Inputs).File);
    }

    [Fact]
    public async Task AMissingLiteralFileIsXPD002()
    {
        ResultListing listing = await ListAsync("out/missing.lines");

        Diagnostic diagnostic = Assert.Single(listing.Diagnostics);
        Assert.Equal(DiagnosticCodes.InputUnreadable, diagnostic.Code);
        Assert.Equal(Path.Combine(_root, "out", "missing.lines"), diagnostic.File);
    }

    [Fact]
    public async Task ALiteralFileNoImporterReadsIsXPD001()
    {
        Write("out/a.txt", "hello");

        ResultListing listing = await ListAsync("out/a.txt");

        Assert.Empty(listing.Files);
        Assert.Equal([DiagnosticCodes.InputFormatUnknown], Codes(listing.Diagnostics));
    }

    [Fact]
    public async Task ALiteralDirectoryIsWalked()
    {
        Write("out/a.lines", Lines);
        Write("out/deep/er/b.lines", Lines);
        Write("out/session.json", Minimal);

        ResultListing listing = await ListAsync("out");

        Assert.Equal(
            [Path.Combine(_root, "out", "a.lines"), Path.Combine(_root, "out", "deep", "er", "b.lines"), Path.Combine(_root, "out", "session.json")],
            listing.Files.Select(f => f.Path));
        Assert.All(listing.Files, f => Assert.True(f.FromWalk));
        Assert.Empty(listing.Diagnostics);
    }

    [Fact]
    public async Task AStoreDirectoryGoesThroughSelection()
    {
        string sessions = Path.Combine(_root, ".xping", "sessions");
        StoreCases.Write("sequential-projects", sessions);
        ImportContext context = StoreCases.Context("sequential-projects") with { RepositoryRoot = _root };
        ResultReader reader = Reader();

        ResultListing listing = await ListAsync(reader, ".xping");
        ResultRead read = await reader.ImportAsync(listing, context, Ct);

        Assert.Empty(listing.Files);
        Assert.Equal([sessions], listing.Stores);
        StoreSelection expected = await new SessionStoreReader(SessionSamples.Importer).SelectAsync(sessions, context, Ct);
        Assert.NotEmpty(expected.Sessions);
        Assert.Equal(expected.Sessions.Select(s => s.SessionId), read.Inputs.Select(i => i.Session.SessionId));
        Assert.Equal(expected.Files, read.Inputs.Select(i => i.File));
        Assert.All(read.Files, f => Assert.StartsWith(".xping/sessions/", f.Path, StringComparison.Ordinal));
    }

    [Fact]
    public async Task AResultsFolderWithASessionsSubfolderIsWalked()
    {
        Write("results/junit.lines", Lines);
        Write("results/sessions/session.json", Minimal);

        ResultListing listing = await ListAsync("results");

        Assert.Empty(listing.Stores);
        Assert.Equal(2, listing.Files.Count);
    }

    [Fact]
    public async Task AWalkSkipsGit()
    {
        Write("out/a.lines", Lines);
        Write("out/.git/b.lines", Lines);

        ResultListing listing = await ListAsync("out");

        Assert.Equal([Path.Combine(_root, "out", "a.lines")], listing.Files.Select(f => f.Path));
    }

    [Fact]
    public async Task AWalkSelectsANestedXpingStore()
    {
        Write("repo/a.lines", Lines);
        Write("repo/.xping/sessions/stray.lines", Lines);
        Write("repo/.xping/other.lines", Lines);

        ResultListing listing = await ListAsync("repo");

        Assert.Equal([Path.Combine(_root, "repo", "a.lines")], listing.Files.Select(f => f.Path));
        Assert.Equal([Path.Combine(_root, "repo", ".xping", "sessions")], listing.Stores);
    }

    [Fact]
    public async Task AWalkReadsRegularFilesOnly()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Named pipes in the file system are Unix only.");
        Write("out/a.lines", Lines);
        string fifo = Path.Combine(_root, "out", "pipe.lines");
        using (var mkfifo = Process.Start(new ProcessStartInfo("mkfifo", [fifo]) { UseShellExecute = false })!)
        {
            await mkfifo.WaitForExitAsync(Ct);
            Assert.SkipWhen(mkfifo.ExitCode != 0, "mkfifo is not available.");
        }

        // Opening the pipe would block until something writes to it: the listing finishing at all is the test.
        ResultListing listing = await ListAsync("out");

        Assert.Equal([Path.Combine(_root, "out", "a.lines")], listing.Files.Select(f => f.Path));
        Assert.DoesNotContain(listing.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public async Task AnUnreadableWalkedFileIsXPD041()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Uses Unix file modes.");
            return;
        }

        Write("out/a.lines", Lines);
        string locked = Write("out/b.lines", Lines);
        File.SetUnixFileMode(locked, UnixFileMode.None);
        _locked.Add(locked);
        Assert.SkipWhen(CanOpen(locked), "The test runs with rights that read any file.");

        ResultListing listing = await ListAsync("out");

        Assert.Equal([Path.Combine(_root, "out", "a.lines")], listing.Files.Select(f => f.Path));
        Diagnostic diagnostic = Assert.Single(listing.Diagnostics);
        Assert.Equal(DiagnosticCodes.ResultFileSkipped, diagnostic.Code);
        Assert.Equal(locked, diagnostic.File);
    }

    [Fact]
    public async Task AnUnreadableGlobbedFileIsXPD041()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Uses Unix file modes.");
            return;
        }

        Write("out/a.lines", Lines);
        string locked = Write("out/b.lines", Lines);
        File.SetUnixFileMode(locked, UnixFileMode.None);
        _locked.Add(locked);
        Assert.SkipWhen(CanOpen(locked), "The test runs with rights that read any file.");

        ResultListing listing = await ListAsync("out/*.lines");

        Assert.Equal([Path.Combine(_root, "out", "a.lines")], listing.Files.Select(f => f.Path));
        Diagnostic diagnostic = Assert.Single(listing.Diagnostics);
        Assert.Equal(DiagnosticCodes.ResultFileSkipped, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal(locked, diagnostic.File);
    }

    [Fact]
    public async Task AGlobMatchingNothingIsXPD036()
    {
        Directory.CreateDirectory(Path.Combine(_root, "out"));

        ResultListing listing = await ListAsync("out/*.trx");

        Diagnostic diagnostic = Assert.Single(listing.Diagnostics);
        Assert.Equal(DiagnosticCodes.ResultPatternMatchedNothing, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Contains("out/*.trx", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnrecognizedGlobMatchesAreSkippedWithXPD037()
    {
        Write("out/a.lines", Lines);
        for (int i = 0; i < 7; i++)
            Write($"out/coverage{i}.xml.lines.txt", "<coverage/>");

        ResultListing listing = await ListAsync("out/*");

        Assert.Single(listing.Files);
        Diagnostic diagnostic = Assert.Single(listing.Diagnostics);
        Assert.Equal(DiagnosticCodes.ResultFilesNotRecognized, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Info, diagnostic.Severity);
        Assert.Contains("7 files", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("and 2 more", diagnostic.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConfigPatternsAreAnchoredAtTheRepoRoot()
    {
        Write("repo/out/a.lines", Lines);
        Write("repo/src/out/b.lines", Lines);

        ResultListing listing = await Reader().ListAsync(
            new ResultPatterns(["out/*.lines"], Path.Combine(_root, "repo"), FromCommandLine: false),
            Path.Combine(_root, "repo", "src"),
            null,
            null,
            Ct);

        ListedFile file = Assert.Single(listing.Files);
        Assert.Equal(Path.Combine(_root, "repo", "out", "a.lines"), file.Path);
        Assert.False(file.FromLiteral);
        Assert.False(file.FromWalk);
    }

    [Fact]
    public async Task CommandLinePatternsAreRelativeToTheCurrentDirectory()
    {
        Write("repo/out/a.lines", Lines);
        Write("repo/src/out/b.lines", Lines);

        ResultListing listing = await Reader().ListAsync(
            new ResultPatterns(["out/*.lines", "../out/a.lines"], Path.Combine(_root, "repo", "src"), FromCommandLine: true),
            Path.Combine(_root, "repo", "src"),
            null,
            null,
            Ct);

        Assert.Equal(
            [Path.Combine(_root, "repo", "out", "a.lines"), Path.Combine(_root, "repo", "src", "out", "b.lines")],
            listing.Files.Select(f => f.Path));
    }

    [Fact]
    public async Task AnAbsolutePatternIsAllowedOnTheCommandLine()
    {
        Write("out/a.lines", Lines);
        string absolute = Path.Combine(_root, "out").Replace('\\', '/') + "/**/*.lines";
        Assert.Null(ResultPatternSyntax.Validate(absolute));

        ResultListing listing = await Reader().ListAsync(
            new ResultPatterns([absolute], Path.GetTempPath(), FromCommandLine: true), _root, null, null, Ct);

        Assert.Equal([Path.Combine(_root, "out", "a.lines")], listing.Files.Select(f => f.Path));
    }

    public static TheoryData<string> BadPatterns()
    {
        TheoryData<string> data = ["out/*.x?l", "out/*.{trx,xml}", "out/*/!a.xml", "out/*/../a.xml", "out/**/", string.Empty];
        if (!OperatingSystem.IsWindows())
            data.Add("out\\*.xml");
        return data;
    }

    [Theory]
    [MemberData(nameof(BadPatterns))]
    public void ABadCommandLinePatternIsXPD009(string pattern)
    {
        Diagnostic? diagnostic = ResultPatternSyntax.Validate(pattern);

        Assert.NotNull(diagnostic);
        Assert.Equal(DiagnosticCodes.ConfigInvalid, diagnostic.Code);
        Assert.Null(diagnostic.File);
    }

    [Theory]
    [InlineData("out/*.trx")]
    [InlineData("../out/**/*.xml")]
    [InlineData("./a?b/*.xml")]
    [InlineData("TestResults")]
    [InlineData("TestResults/[x].trx")]
    public void AGoodCommandLinePatternIsValid(string pattern) => Assert.Null(ResultPatternSyntax.Validate(pattern));

    [Fact]
    public async Task AFileMatchedTwiceIsReadOnce()
    {
        Write("out/a.lines", Lines);

        ResultRead read = await ReadAsync("out/*.lines", "out/a.lines", "out", "./out/**/a.lines");

        Assert.Single(read.Inputs);
        ListedFile listed = Assert.Single((await ListAsync("out/*.lines", "out")).Files);
        Assert.False(listed.FromWalk);
    }

    [Fact]
    public async Task FilesAreReadInPathOrder()
    {
        Write("out/b/z.lines", Lines);
        Write("out/a.lines", Lines);
        Write("out/B.lines", Lines);

        ResultRead read = await ReadAsync("out/b/*.lines", "out/*.lines");

        Assert.Equal(["out/B.lines", "out/a.lines", "out/b/z.lines"], read.Files.Select(f => f.Path));
        Assert.Equal(read.Files.Select(f => Path.GetFullPath(Path.Combine(_root, f.Path))), read.Inputs.Select(i => i.File));
    }

    [Fact]
    public async Task OneFilesErrorDoesNotStopTheOthers()
    {
        Write("out/a.lines", Lines);
        Write("out/b.lines", "not two words here\n");
        Write("out/c.lines", Lines);

        ResultRead read = await ReadAsync("out/*.lines");

        Assert.Equal(2, read.Inputs.Count);
        Assert.Equal(
            [ResultFileState.Imported, ResultFileState.Failed, ResultFileState.Imported],
            read.Files.Select(f => f.State));
        Assert.True(read.HasErrors);
    }

    [Fact]
    public async Task TheMostSpecificImporterWins()
    {
        Write("out/session.lines", Minimal);

        ResultListing listing = await ListAsync("out/session.lines");

        Assert.Equal(EvidenceFormat.XpingSession, Assert.Single(listing.Files).Importer.Format);
        Assert.False(listing.HasJUnitOrTrx);
    }

    [Fact]
    public async Task DirectoryLinksAreNotFollowed()
    {
        Write("out/a.lines", Lines);
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(_root, "out", "loop"), Path.Combine(_root, "out"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("Symbolic links can't be created here.");
        }

        ResultListing walk = await ListAsync("out");
        ResultListing glob = await ListAsync("out/**/*.lines");

        Assert.Equal([Path.Combine(_root, "out", "a.lines")], walk.Files.Select(f => f.Path));
        Assert.Equal([Path.Combine(_root, "out", "a.lines")], glob.Files.Select(f => f.Path));
    }

    [Fact]
    public async Task ABrokenWalkedFileIsXPD041()
    {
        Write("out/a.lines", Lines);
        Write("out/b.lines", "not two words here\n");
        Write("out/c.lines", string.Empty);

        ResultRead read = await ReadAsync("out");

        Assert.False(read.HasErrors);
        Assert.Equal([DiagnosticCodes.ResultFileSkipped, DiagnosticCodes.ResultFileSkipped], Codes(read.Diagnostics.Where(d => d.Severity != DiagnosticSeverity.Info)));
        Assert.Equal([ResultFileState.Imported, ResultFileState.Failed], read.Files.Select(f => f.State));
        Assert.Contains("line 1", read.Diagnostics.Single(d => d.File == Path.Combine(_root, "out", "b.lines")).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ABrokenGlobbedFileIsAnError()
    {
        Write("out/b.lines", "not two words here\n");

        ResultRead read = await ReadAsync("out/*.lines");

        Assert.True(read.HasErrors);
        Assert.Equal([DiagnosticCodes.InputUnreadable], Codes(read.Diagnostics));
        Assert.Equal(ResultFileState.Failed, Assert.Single(read.Files).State);
    }

    [Fact]
    public async Task WithoutPatternsTheStoreIsRead()
    {
        string store = Path.Combine(_root, "store");
        StoreCases.Write("sequential-projects", Path.Combine(store, "sessions"));
        Write("out/a.lines", Lines);
        ResultReader reader = Reader();

        ResultListing listing = await reader.ListAsync(new ResultPatterns([], _root, FromCommandLine: false), _root, store, null, Ct);
        ResultRead read = await reader.ImportAsync(listing, StoreCases.Context("sequential-projects"), Ct);

        Assert.Empty(listing.Files);
        Assert.Equal([Path.Combine(store, "sessions")], listing.Stores);
        Assert.NotEmpty(read.Inputs);
        Assert.All(read.Files, f => Assert.Equal(EvidenceFormat.XpingSession, f.Format));
    }

    [Fact]
    public async Task WithoutPatternsOrAStoreThereAreNoResults()
    {
        ResultReader reader = Reader();

        ResultListing listing = await reader.ListAsync(
            new ResultPatterns([], _root, FromCommandLine: false), _root, Path.Combine(_root, "absent"), null, Ct);
        ResultRead read = await reader.ImportAsync(listing, Context(), Ct);

        Assert.Empty(read.Inputs);
        Assert.Empty(read.Files);
        Assert.Empty(read.Diagnostics);
    }

    [Fact]
    public async Task ResultFilesListImportedAndFailedFilesOnly()
    {
        Write("out/a.lines", Lines);
        Write("out/b.lines", "not two words here\n");
        Write("out/c.txt", "hello");

        ResultRead read = await ReadAsync("out/*");

        Assert.Equal(
            [
                new ResultFile("out/a.lines", EvidenceFormat.JUnit, ResultFileState.Imported, 1, 1),
                new ResultFile("out/b.lines", EvidenceFormat.JUnit, ResultFileState.Failed, 0, 0),
            ],
            read.Files);
        Assert.Contains(read.Diagnostics, d => d.Code == DiagnosticCodes.ResultFilesNotRecognized);
    }

    [Fact]
    public async Task AFileOutsideTheRepositoryKeepsItsFullPath()
    {
        string file = Write("out/a.lines", Lines);
        ResultReader reader = Reader();

        ResultListing listing = await ListAsync(reader, "out/a.lines");
        ResultRead read = await reader.ImportAsync(listing, Context() with { RepositoryRoot = Path.Combine(_root, "repo") }, Ct);

        Assert.Equal(file, Assert.Single(read.Files).Path);
    }

    [Fact]
    public async Task EachRealImporterReadsItsSamplesThroughTheReader()
    {
        var reader = new ResultReader(
            [SessionSamples.Importer, new TrxImporter("0.0.0-test"), new JUnitImporter("0.0.0-test")],
            new SessionStoreReader(SessionSamples.Importer));
        string samples = RepositoryPaths.Combine("samples");

        ResultListing listing = await reader.ListAsync(
            new ResultPatterns(
                ["results/trx/mtp-xunit-v3/*.trx", "results/junit/xunit/*.xml", "sessions/v1/minimal.json"],
                samples,
                FromCommandLine: false),
            samples,
            null,
            null,
            Ct);
        ResultRead read = await reader.ImportAsync(listing, JUnitSamples.Context(repositoryRoot: samples), Ct);

        Assert.True(listing.HasJUnitOrTrx);
        Assert.Contains(read.Files, f => f.Format == EvidenceFormat.Trx);
        Assert.Contains(read.Files, f => f.Format == EvidenceFormat.JUnit);
        Assert.Contains(read.Files, f => f.Format == EvidenceFormat.XpingSession);
        Assert.All(read.Files, f =>
        {
            Assert.Equal(ResultFileState.Imported, f.State);
            Assert.Equal(f.Path.EndsWith(".trx", StringComparison.Ordinal) ? EvidenceFormat.Trx
                : f.Path.EndsWith(".xml", StringComparison.Ordinal) ? EvidenceFormat.JUnit
                : EvidenceFormat.XpingSession, f.Format);
            Assert.True(f.Sessions > 0);
        });
        Assert.False(read.HasErrors);
    }

    private static bool CanOpen(string path)
    {
        try
        {
            using FileStream stream = File.OpenRead(path);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
